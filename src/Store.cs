using System;
using System.Web.Script.Serialization;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;

namespace OfficeWifi {
public static class Store {
    public static string Root=AppDomain.CurrentDomain.BaseDirectory;
    public static bool Persistent=true;
    public static bool Demo=false;
    public static bool Error;
    public const int MaxLogBytes=10*1024*1024,MaxNodeBytes=2*1024*1024;
    public static long LogBytes(){if(!Persistent||Demo)return 0;try{return Logs().Where(f=>!f.Attributes.HasFlag(FileAttributes.ReparsePoint)).Sum(f=>f.Length);}catch{return -1;}}
    public static long NodeBytes(){if(!Persistent||Demo)return 0;try{var f=new FileInfo(FileAt(@"data\nodes.json"));return f.Exists?f.Length:0;}catch{return -1;}}
    public static JavaScriptSerializer Codec(){return new JavaScriptSerializer{MaxJsonLength=16777216,RecursionLimit=64};}
    public static long Now {get{return DateTime.UtcNow.Ticks/TimeSpan.TicksPerSecond;}}
    public static string Id(string key){
        using(var h=SHA256.Create())return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(key))).Replace("-","").Substring(0,20);
    }
    public static string FileAt(string path){return Path.Combine(Root,path);}
    public static void Init(){
        if(Demo||!Persistent)return;
        foreach(string dir in new[]{"logs","data","config"})Directory.CreateDirectory(FileAt(dir));
        Trim();
    }
    public static T Load<T>(string path) where T:class,new(){
        if(!Demo&&Persistent&&File.Exists(FileAt(path))){
            try{return Codec().Deserialize<T>(File.ReadAllText(FileAt(path)))??new T();}
            catch{Error=true;try{File.Copy(FileAt(path),FileAt(path)+".bad",true);}catch{}}
        }
        return new T();
    }
    public static bool Save(string path,object v){
        if(Demo||!Persistent)return true;
        try{return WriteJson(path,Codec().Serialize(v));}catch{Error=true;return false;}
    }
    internal static bool WriteJson(string path,string data){
        if(Demo||!Persistent)return true;
        try{
            if(path==@"data\nodes.json"&&Encoding.UTF8.GetByteCount(data)>MaxNodeBytes){Error=true;return false;}
            string f=FileAt(path);string tmp=f+".tmp";
            File.WriteAllText(tmp,data,new UTF8Encoding(false));
            if(File.Exists(f))File.Replace(tmp,f,null);else File.Move(tmp,f);
            return true;
        }catch{Error=true;return false;}
    }
    static IEnumerable<FileInfo> Logs(){
        return new DirectoryInfo(FileAt("logs")).GetFiles("????-??-??.log").Where(a=>System.Text.RegularExpressions.Regex.IsMatch(a.Name,@"^\d{4}-\d{2}-\d{2}\.log$")).OrderByDescending(a=>a.Name);
    }
    public static void Trim(){Trim(MaxLogBytes);}
    internal static void Trim(long limit){
        if(Demo||!Persistent)return;
        try{
            long used=0;
            foreach(var file in Logs()){
                DateTime date;
                if(!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file.Name),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))continue;
                if(file.Attributes.HasFlag(FileAttributes.ReparsePoint))continue;
                if(date<DateTime.Today.AddDays(-6)||used+file.Length>limit)file.Delete();
                else used+=file.Length;
            }
        }catch{Error=true;}
    }
    public static string[] Events(){
        if(!Demo&&Persistent)try{return Logs().SelectMany(x=>File.ReadLines(x.FullName).Reverse()).Take(300).ToArray();}catch{Error=true;}
        return new string[0];
    }
    public static void Log(string line){
        if(Demo||!Persistent)return;
        try{
            string path=FileAt("logs\\"+DateTime.Now.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)+".log");
            if(File.Exists(path)&&new FileInfo(path).Length>=1400000)File.WriteAllLines(path,File.ReadLines(path).Reverse().Take(1500).Reverse().ToArray(),Encoding.UTF8);
            File.AppendAllText(path,line.Replace("\r"," ").Replace("\n"," ")+Environment.NewLine,Encoding.UTF8);
            Trim();
        }catch{Error=true;}
    }
}
public class Options {
    public int Limit=500,Low=30,Deep=15,Timeout=3000,Concurrent=3,NodeCooldown=180;
    public bool Guard=true,Auto=true,Locked=false,Enabled=true,QuotaAlerts=true,QuotaOnline=true;
    public string GroupId="";
    public void Fix(){
        if(Limit<100||Limit>5000)Limit=500;
        if(Low<10||Low>300)Low=30;
        if(Deep<10||Deep>Low)Deep=Math.Min(15,Low);
        if(Timeout<1500||Timeout>8000)Timeout=3000;
        if(Concurrent<1||Concurrent>3)Concurrent=3;
        if(NodeCooldown<60||NodeCooldown>1800)NodeCooldown=180;
        if(GroupId==null)GroupId="";
    }
}
public class Layout {
    public bool Mini=false,Pin=true,OpenAiView=false,PausedOnUpdate=false,HiddenOnUpdate=false;
    public string Main="",Small="";
}
public class RunState {
    public long WifiUntil,NodeUntil,ManualUntil;
    public List<long> WifiMoves=new List<long>(),NodeMoves=new List<long>();
    public string LastNode="";
}
public class NetSummary {
    public int Tests,Failed,Switches;public long At;
}
public class Reading { public long At;public int Ms;public bool Own; }
public partial class Score {
    public List<Reading> Data=new List<Reading>();
    public long Hold,LastPassive,LastProof;
    public double BestKbps;
    public const int HistorySeconds=86400,Window=3600,HalfLife=600;
    public void Purge(){
        if(Data==null)Data=new List<Reading>();
        long now=Store.Now;
        Data.RemoveAll(x=>x==null||x.At<now-HistorySeconds||x.At>now+60);
        // Stable ordering matters when a delayed passive reading arrives after a local test.
        if(Data.Count>1)Data=Data.OrderBy(x=>x.At).ToList();
        PurgeGpt(now);
        int excess=Data.Count+GptData.Count-40;
        if(excess>0)Data.RemoveRange(0,excess);
        if(LastProof<now-HalfLife||LastProof>now+60){LastProof=0;BestKbps=0;}
        if(LastPassive>now+60)LastPassive=0;
    }
    public void Add(int ms,bool own=true,long at=0){
        long now=Store.Now,t=at==0?now:at;
        if(t<now-HistorySeconds||t>now+60)return;
        if(!own){
            if(t<=LastPassive)return;
            LastPassive=t;
            if(Data.Any(x=>Math.Abs(x.At-t)<=4))return;
        }
        Data.Add(new Reading{At=t,Ms=ms>0&&ms<65535?ms:-1,Own=own});
        Purge();
    }
    public bool ObserveTransfer(double kb,long now){
        if(kb<=64||Double.IsNaN(kb)||Double.IsInfinity(kb))return false;
        if(LastProof>0&&now-LastProof<HalfLife&&kb<=BestKbps)return false;
        BestKbps=Math.Round(kb,1);LastProof=now;return true;
    }
    [ScriptIgnore] public int FreshCount {get{long from=Store.Now-Window;return Data.Count(x=>x.At>=from);}}
    [ScriptIgnore] public int Last {get{return Data.Count==0||Data.Last().At<Store.Now-Window?0:Data.Last().Ms;}}
    struct Measures {public double Success;public int Jitter,Value;}
    static double Weight(long age){return Math.Pow(.5,Math.Max(0,age)/(double)HalfLife);}
    Measures Measure(long now){
        double total=0,good=0,sum=0,diff=0,pairs=0,prevWeight=0;
        int prev=0,badTail=0;
        long latest=0;
        foreach(var r in Data){
            long age=now-r.At;
            if(age>Window||age< -60)continue;
            double w=Weight(age);
            latest=r.At;total+=w;
            badTail=(r.Ms<=0||r.Ms>=1500)?badTail+1:0;
            if(r.Ms<=0)continue;
            good+=w;sum+=r.Ms*w;
            if(prev>0){double weight=Math.Min(prevWeight,w);diff+=Math.Abs(prev-r.Ms)*weight;pairs+=weight;}
            prev=r.Ms;prevWeight=w;
        }
        var m=new Measures{Value=-1,Jitter=-1};
        if(total==0){m.Value=WithGpt(-1,now,0);return m;}
        if(good==0){m.Value=0;return m;}
        m.Success=100*good/total;
        if(pairs>0)m.Jitter=(int)Math.Round(diff/pairs);
        double quality=50*good/total+30*Math.Exp(-sum/good/650)+
            15*(pairs==0?.60:Math.Exp(-m.Jitter/220.0))+5;
        if(BestKbps>0&&now-LastProof<HalfLife&&LastProof<=now)
            quality+=Math.Min(5,BestKbps/1000)*Weight(now-LastProof);
        quality=Math.Min(100,quality);
        // An old batch of successes must not hide a current outage.
        if(badTail>=2)quality=Math.Min(20,quality);
        else if(badTail==1)quality=Math.Min(55,quality);
        double confidence=Math.Pow(.5,Math.Max(0,now-latest)/1200.0);
        m.Value=WithGpt((int)Math.Round(35+(quality-35)*confidence),now,badTail);
        return m;
    }
    [ScriptIgnore] public double Success {get{return Measure(Store.Now).Success;}}
    [ScriptIgnore] public int Jitter {get{return Measure(Store.Now).Jitter;}}
    [ScriptIgnore] public int Value {get{return Measure(Store.Now).Value;}}
    [ScriptIgnore] public bool Cooling {get{return Hold>Store.Now;}}
    [ScriptIgnore] public int Sort {get{if(Cooling)return -100;int value=Value;return value<0?35:value;}}
}
public class Book {
    public Dictionary<string,Score> Ratings=Store.Load<Dictionary<string,Score>>(@"data\nodes.json");
    public Dictionary<string,NetSummary> Networks=Store.Load<Dictionary<string,NetSummary>>(@"data\wifi.json");
    public RunState State=Store.Load<RunState>(@"data\state.json");
    public string Scope="";
    public bool Dirty;
    long lastSave,lastPurge;
    public Book(){
        if(State.WifiMoves==null)State.WifiMoves=new List<long>();
        if(State.NodeMoves==null)State.NodeMoves=new List<long>();
        Purge();
        if(!Store.Demo&&Store.NodeBytes()>Store.MaxNodeBytes)Dirty=true;
    }
    public void Purge(){
        foreach(var kv in Ratings.ToArray()){
            var s=kv.Value;
            if(s!=null){
                int n=s.Data==null?-1:s.Data.Count;long oldProof=s.LastProof;
                int count=s.GptData==null?-1:s.GptData.Count;long last=s.LastGptAttempt;
                s.Purge();
                if(s.Data.Count!=n||oldProof!=s.LastProof||s.GptData.Count!=count||last!=s.LastGptAttempt)Dirty=true;
            }
            if(s==null||s.Data.Count==0&&s.LastProof==0&&!s.Cooling&&!s.HasGpt){Ratings.Remove(kv.Key);Dirty=true;}
        }
        foreach(var kv in Networks.ToArray())if(kv.Value==null||kv.Value.At<Store.Now-604800){Networks.Remove(kv.Key);Dirty=true;}
        State.NodeMoves.RemoveAll(t=>t<=Store.Now-3600||t>Store.Now+60);
        State.WifiMoves.RemoveAll(t=>t<=Store.Now-3600||t>Store.Now+60);
        lastPurge=Store.Now;Store.Trim();
    }
    public Score Get(string name){
        string k=Store.Id(Scope+"\n"+name);Score s;
        if(!Ratings.TryGetValue(k,out s))Ratings[k]=s=new Score();
        return s;
    }
    public void Net(string ssid,Health h,bool switched){
        if(Policy.Other(ssid)=="")return;
        NetSummary n;if(!Networks.TryGetValue(ssid,out n))Networks[ssid]=n=new NetSummary();
        n.At=Store.Now;
        if(switched)n.Switches++;
        if(h!=null){n.Tests++;if(h.Failing)n.Failed++;}
        Dirty=true;
    }
    static long Freshness(Score score){
        return Math.Max(Math.Max(score.LastProof,score.LastGptAttempt),score.Data.Count==0?0:score.Data.Max(x=>x.At));
    }
    // Keep recent statistics first. Account for UTF-8, commas and braces before atomic replacement.
    internal bool SaveRatings(int limit){
        if(Store.Demo||!Store.Persistent)return true;
        try{
            var codec=Store.Codec();
            var text=new StringBuilder("{");
            int bytes=2;
            var drop=new List<string>();
            foreach(var item in Ratings.Where(x=>x.Value.Data.Count>0||x.Value.Cooling||x.Value.LastProof>0||x.Value.HasGpt)
                    .OrderByDescending(x=>x.Value.Cooling).ThenByDescending(x=>Freshness(x.Value)).ThenBy(x=>x.Key,StringComparer.Ordinal)){
                string record=codec.Serialize(item.Key)+":"+codec.Serialize(item.Value);
                int cost=Encoding.UTF8.GetByteCount(record)+(bytes==2?0:1);
                if(cost>limit-bytes){drop.Add(item.Key);continue;}
                if(bytes>2)text.Append(',');
                text.Append(record);bytes+=cost;
            }
            if(!Store.WriteJson(@"data\nodes.json",text.Append('}').ToString()))return false;
            foreach(string key in drop)Ratings.Remove(key);
            return true;
        }catch{Store.Error=true;return false;}
    }
    public void Flush(bool force=false){
        if(Store.Now-lastPurge>=3600)Purge();
        if(!Dirty||!force&&Store.Now-lastSave<60)return;
        lastSave=Store.Now;
        Dirty=!(SaveRatings(Store.MaxNodeBytes)
            &Store.Save(@"data\wifi.json",Networks)&Store.Save(@"data\state.json",State));
    }
}
}
