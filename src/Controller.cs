using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Globalization;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace OfficeWifi {
public sealed class Offline:Exception {public Offline(string text):base(text){}}
public static class Json {
    public static J Obj(object o){return (o as J)??new J();}
    public static J Parse(string v){return Obj(Store.Codec().DeserializeObject(v));}
    public static object Val(J o,string key){object x;return o!=null&&o.TryGetValue(key,out x)?x:null;}
    public static string Text(J o,string key){return Val(o,key) as string??"";}
    public static J Child(J o,string key){return Obj(Val(o,key));}
    public static object[] Array(J o,string key){return Val(o,key) as object[]??new object[0];}
    public static long Number(J o,string key){long v;return long.TryParse(Convert.ToString(Val(o,key)),out v)?v:0;}
}
public class Group {
    public string Name="",Now="";
    public List<string> Nodes=new List<string>();
    public bool DirectChoice {get{return Nodes.Contains(Now);}}
}
public class Snapshot {
    public List<Group> Groups=new List<Group>();
    public Group Group;
    public string Mode="",Profile="";
    public Dictionary<string,Reading> Recent=new Dictionary<string,Reading>();
    public string Current{get{return Group==null?"":Group.Now;}}
    public string Key{get{return Profile+":"+Mode+":"+(Group==null?"":Group.Name);}}
    public static bool ValidName(string s){
        return !String.IsNullOrWhiteSpace(s)&&s.Length<320&&s!="."&&s!=".."&&s.IndexOfAny(new[]{'/','\\','\r','\n','\0'})<0;
    }
    static bool Leaf(string type){
        switch(type.ToLowerInvariant()){
            case "":case "direct":case "reject":case "rejectdrop":case "reject-drop":case "pass":case "dns":case "compatible":case "selector":case "fallback":case "urltest":case "relay":case "loadbalance":case "select":case "url-test":case "load-balance":case "smart":return false;
            default:return true;
        }
    }
    public static Snapshot FromJson(J all,string mode,string profile,string groupId){
        var snap=new Snapshot{Mode=mode.ToLowerInvariant(),Profile=profile};
        var proxies=Json.Child(all,"proxies");
        foreach(var kv in proxies){
            if(!ValidName(kv.Key))continue;
            J item=Json.Obj(kv.Value);
            if(Json.Text(item,"type").ToLowerInvariant()!="selector")continue;
            if(snap.Mode=="global"?kv.Key!="GLOBAL":kv.Key=="GLOBAL")continue;
            var g=new Group{Name=kv.Key,Now=Json.Text(item,"now")};
            foreach(var n in Json.Array(item,"all").OfType<string>().Distinct()){
                var node=Json.Child(proxies,n);
                if(!ValidName(n)||!Leaf(Json.Text(node,"type"))||Json.Val(node,"all")!=null)continue;
                g.Nodes.Add(n);
                var last=Json.Array(node,"history").LastOrDefault() as J;
                if(last==null||GptSpeed.IsSiteTest(node,last))continue;
                DateTimeOffset t;
                if(DateTimeOffset.TryParse(Json.Text(last,"time"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out t)){
                    long stamp=t.UtcDateTime.Ticks/TimeSpan.TicksPerSecond;
                    snap.Recent[n]=new Reading{At=stamp,Ms=(int)Json.Number(last,"delay")};
                }
            }
            if(g.Nodes.Count>0)snap.Groups.Add(g);
        }
        if(snap.Mode=="rule"||snap.Mode=="global"){
            if(!String.IsNullOrEmpty(groupId))snap.Group=snap.Groups.FirstOrDefault(x=>Store.Id(x.Name)==groupId);
            else if(snap.Groups.Count==1)snap.Group=snap.Groups[0];
        }
        return snap;
    }
}
public class Flow {
    public int Count;
    public long Rx,Tx;
    public bool Stalled,GptActive;
}
public class Streams {
    Dictionary<string,long[]> prior=new Dictionary<string,long[]>();
    bool observed;
    public void Clear(){prior.Clear();observed=false;}
    public Flow Read(J raw,string node){
        var f=new Flow();var next=new Dictionary<string,long[]>();
        foreach(var obj in Json.Array(raw,"connections")){
            J x=Json.Obj(obj);
            if(node==""||!Json.Array(x,"chains").OfType<string>().Contains(node))continue;
            string k=Json.Text(x,"id");if(k=="")continue;
            long v=Json.Number(x,"download"),u=Json.Number(x,"upload");
            next[k]=new[]{v,u};long[] old;
            long rx=0,tx=0;
            bool known=prior.TryGetValue(k,out old);
            if(known){rx=Math.Max(0,v-old[0]);tx=Math.Max(0,u-old[1]);}
            else if(prior.Count>0){rx=Math.Max(0,v);tx=Math.Max(0,u);}
            f.Rx+=rx;f.Tx+=tx;
            // Activity only schedules a site timing. Bytes are not a measure of site speed.
            if(observed&&!f.GptActive&&(known?rx>0||tx>0:v>0||u>0)){
                var meta=Json.Child(x,"metadata");
                f.GptActive=OpenAiTraffic.Matches(Json.Text(meta,"host"))||OpenAiTraffic.Matches(Json.Text(meta,"sniffHost"));
            }
            f.Count++;
        }
        prior=next;observed=true;f.Stalled=f.Count>0&&f.Tx>=600&&f.Rx<64;
        return f;
    }
}
// Never send the controller credential to a system proxy, a redirect, a wildcard listener or an unrelated local process.
public static class Endpoint {
    [DllImport("iphlpapi.dll")] static extern int GetExtendedTcpTable(IntPtr p,ref int size,bool sort,int family,int kind,int reserved);
    public static bool Owned(int port=9090){
        int size=0;GetExtendedTcpTable(IntPtr.Zero,ref size,false,2,3,0);
        if(size<4||size>16000000)return false;
        var buf=Marshal.AllocHGlobal(size);
        try{
            if(GetExtendedTcpTable(buf,ref size,false,2,3,0)!=0)return false;
            int count=Marshal.ReadInt32(buf);
            for(int i=0;i<count&&4+24*(i+1)<=size;i++){
                int k=4+24*i;
                if(Marshal.ReadByte(buf,k+8)*256+Marshal.ReadByte(buf,k+9)!=port || Marshal.ReadInt32(buf,k+4)!=0x0100007F)continue;
                using(var process=Process.GetProcessById(Marshal.ReadInt32(buf,k+20))){
                    string file=process.MainModule.FileName;
                    if(!String.Equals(Path.GetFileName(file),"FlClashCore.exe",StringComparison.OrdinalIgnoreCase))return false;
                    string app=Path.Combine(Path.GetDirectoryName(file),"FlClash.exe");
                    using(var self=Process.GetCurrentProcess())if(process.SessionId!=self.SessionId)return false;
                    bool found=false;
                    foreach(var item in Process.GetProcessesByName("FlClash")){
                        using(item)try{
                            if(item.SessionId==process.SessionId&&String.Equals(item.MainModule.FileName,app,StringComparison.OrdinalIgnoreCase))found=true;
                        }catch{}
                    }
                    return found;
                }
            }
            return false;
        }catch{return false;}finally{Marshal.FreeHGlobal(buf);}
    }
    public static string Pref {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),@"com.follow\clash\shared_preferences.json");}}
    public static J Prefs(){
        string json;
        using(var f=new FileStream(Pref,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var sr=new StreamReader(f))json=sr.ReadToEnd();
        var raw=Json.Val(Json.Parse(json),"flutter.config");
        return raw is string?Json.Parse((string)raw):Json.Obj(raw);
    }
    public static int LocalPort(string value){
        const string prefix="127.0.0.1:";
        int port;
        if(value==null||!value.StartsWith(prefix,StringComparison.Ordinal)||
            !Int32.TryParse(value.Substring(prefix.Length),NumberStyles.None,CultureInfo.InvariantCulture,out port)||port<1||port>65535)return 0;
        return port;
    }
    public static string Credential(out string profile,out int port){
        var pref=Prefs();var p=Json.Child(pref,"patchClashConfig");
        profile=Store.Id(Convert.ToString(Json.Val(pref,"currentProfileId")));
        port=LocalPort(Json.Text(p,"external-controller"));
        if(port==0)throw new Offline("等待本机外部控制器");
        string token=Json.Text(p,"secret");
        if(string.IsNullOrWhiteSpace(token)||token.Any(char.IsControl))throw new Offline("等待控制器密钥");
        if(!Owned(port))throw new Offline("等待 FlClash 核心就绪");
        return token;
    }
}
public interface IControl {
    Task<Snapshot> Read(string groupId,CancellationToken ct);
    Task<J> Connections(CancellationToken ct);
    Task<int> Delay(string name,string url,int timeout,CancellationToken ct);
    Task Pick(string group,string name,CancellationToken ct);
}
public class Control:IControl {
#if TESTS
    readonly HttpClient http;
    public Control(HttpMessageHandler fake){http=new HttpClient(fake);}
    static string Credential(out string profile,out int port){port=9090;profile="TEST";return "fixture-only";}
#else
    static string Credential(out string profile,out int port){return Endpoint.Credential(out profile,out port);}
    static readonly HttpClient http=new HttpClient(new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false,UseCookies=false,UseDefaultCredentials=false}){Timeout=TimeSpan.FromSeconds(14),MaxResponseContentBufferSize=16777216};
#endif

    static string Safe(string name){
        if(!Snapshot.ValidName(name))throw new Offline("节点名不可用");
        return Uri.EscapeDataString(name);
    }
    async Task<J> Call(string path,string json,int ms,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        string profile;int port;string key=Credential(out profile,out port);
        using(var req=new HttpRequestMessage(json==null?HttpMethod.Get:HttpMethod.Put,"http://127.0.0.1:"+port+"/"+path))
        using(var cut=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            cut.CancelAfter(ms);
            req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
            if(json!=null)req.Content=new StringContent(json,Encoding.UTF8,"application/json");
            using(var response=await http.SendAsync(req,cut.Token).ConfigureAwait(false)){
                if(response.StatusCode==HttpStatusCode.Unauthorized||response.StatusCode==HttpStatusCode.Forbidden)throw new Offline("本机接口认证未通过");
                if(!response.IsSuccessStatusCode){
                    if(path.Contains("/delay?")&&((int)response.StatusCode==504||(int)response.StatusCode==503))return new J{{"delay",-1}};
                    throw new Offline("接口返回 "+(int)response.StatusCode);
                }
                if(json!=null)return new J();
                var body=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return Json.Parse(body);
            }
        }
    }
    public async Task<Snapshot> Read(string groupId,CancellationToken ct){
        string profile;int port;Credential(out profile,out port);
        var conf=await Call("configs",null,2500,ct).ConfigureAwait(false);
        var all=await Call("proxies",null,3500,ct).ConfigureAwait(false);
        string after;int otherPort;Credential(out after,out otherPort);if(profile!=after||port!=otherPort)throw new Offline("订阅切换中");
        return Snapshot.FromJson(all,Json.Text(conf,"mode"),profile,groupId);
    }
    public Task<J> Connections(CancellationToken ct){return Call("connections",null,2500,ct);}
    public async Task<int> Delay(string name,string url,int timeout,CancellationToken ct){
        bool site=url==GptSpeed.Url;
        string path="proxies/"+Safe(name);
        var started=DateTimeOffset.UtcNow;
        var result=await Call(path+"/delay?timeout="+timeout+"&url="+Uri.EscapeDataString(url)+"&expected="+(site?"200":"204"),null,timeout+2500,ct).ConfigureAwait(false);
        if(!result.ContainsKey("delay"))throw new Offline("接口未返回延迟");
        int ms=(int)Json.Number(result,"delay");
        if(!site)return ms>0&&ms<65535?ms:-1;
        if(ms==-1)return -1;
        if(ms<=0||ms>=65535)return 0;
        var node=await Call(path,null,2500,ct).ConfigureAwait(false);
        return GptSpeed.Verified(node,ms,started);
    }
    public Task Pick(string group,string name,CancellationToken ct){
        Safe(name);return Call("proxies/"+Safe(group),Store.Codec().Serialize(new {name=name}),3500,ct);
    }
}
}
