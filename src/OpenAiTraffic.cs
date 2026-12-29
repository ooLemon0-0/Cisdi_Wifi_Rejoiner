using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace OfficeWifi {
// No DNS lookups, URL parsing, payloads, persisted traffic or per-site logging.
// Only IDs and counters for the last matching live connections survive a sample.
public sealed class OpenAiTraffic {
    static readonly string[] domains={
        "chatgpt.com","openai.com","oaistatic.com","oaiusercontent.com","oaistatsig.com","cdn.openaimerge.com"
    };
    public static bool Matches(string name){
        if(String.IsNullOrWhiteSpace(name)||name.Length>270)return false;
        string host=name.Trim();
        int colon=host.IndexOf(':');
        if(colon!=-1){
            int port;
            if(!Int32.TryParse(host.Substring(colon+1),NumberStyles.None,CultureInfo.InvariantCulture,out port)||port<1||port>65535)return false;
            host=host.Substring(0,colon);
        }
        if(host.EndsWith(".",StringComparison.Ordinal))host=host.Substring(0,host.Length-1);
        if(host.Length==0||host.Length>253||host[0]=='.'||host.Contains(".."))return false;
        foreach(char c in host){
            if(!(c>='a'&&c<='z'||c>='A'&&c<='Z'||c>='0'&&c<='9'||c=='-'||c=='.'||c=='_'))return false;
        }
        foreach(string d in domains){
            int p=host.Length-d.Length;
            if((p==0||p>0&&host[p-1]=='.')&&host.EndsWith(d,StringComparison.OrdinalIgnoreCase))return true;
        }
        return false;
    }
    static bool HasDomain(string s){
        if(String.IsNullOrWhiteSpace(s))return false;
        int port=s.IndexOf(':');
        if(port>=0)s=s.Substring(0,port);
        return s.IndexOf('.')>0&&s.Any(c=>c>='a'&&c<='z'||c>='A'&&c<='Z');
    }
    struct Counter {
        public long Down,Up;
        public Counter(long down,long up){Down=down;Up=up;}
    }
    public sealed class Point {
        public readonly double Time,Down,Up,BytesDown,BytesUp;
        public Point(double time,double interval,double down,double up){
            Time=time;BytesDown=down;BytesUp=up;
            Down=down*.008/interval;Up=up*.008/interval;
        }
    }
    readonly List<Point> points=new List<Point>(62);
    Dictionary<string,Counter> previous=new Dictionary<string,Counter>(StringComparer.Ordinal);
    DateTimeOffset previousUtc;
    double last=-1;
    public IList<Point> Samples{get{return points.AsReadOnly();}}
    public int Count{get;private set;}
    public bool Started{get{return last>=0;}}
    public bool HaveRate{get{return points.Count>0;}}
    public double Rx{get{return HaveRate?points[points.Count-1].Down:0;}}
    public double Tx{get{return HaveRate?points[points.Count-1].Up:0;}}
    public double Downloaded{get{return points.Sum(x=>x.BytesDown);}}
    public double Uploaded{get{return points.Sum(x=>x.BytesUp);}}
    public bool NoHost{get;private set;}
    public void Clear(){
        previous.Clear();points.Clear();Count=0;last=-1;NoHost=false;
    }
    static bool Bytes(J j,string field,out long value){
        return long.TryParse(Convert.ToString(Json.Val(j,field),CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out value);
    }
    public void Read(J raw,double now,DateTimeOffset utc){
        if(raw==null||!raw.ContainsKey("connections")||(raw["connections"]!=null&&!(raw["connections"] is object[]))){
            Clear();throw new Offline("本机接口缺少连接统计");
        }
        double elapsed=now-last;
        if(Started&&(elapsed<=0||elapsed>3.2))Clear();
        var next=new Dictionary<string,Counter>(StringComparer.Ordinal);
        bool hasRows=false,hasHost=false;
        double down=0,up=0;
        foreach(object obj in Json.Array(raw,"connections")){
            var row=Json.Obj(obj);var meta=Json.Child(row,"metadata");
            var host=Json.Text(meta,"host");var sniff=Json.Text(meta,"sniffHost");
            hasRows=true;
            if(!hasHost&&(HasDomain(host)||HasDomain(sniff)))hasHost=true;
            if(!Matches(host)&&!Matches(sniff))continue;
            string id=Json.Text(row,"id");long d,u;
            if(id==""||next.ContainsKey(id)||!Bytes(row,"download",out d)||!Bytes(row,"upload",out u))continue;
            next.Add(id,new Counter(d,u));
            if(!Started)continue;
            Counter prior;
            if(previous.TryGetValue(id,out prior)){
                if(d<prior.Down||u<prior.Up)continue;
                down+=d-prior.Down;up+=u-prior.Up;
            }else{
                // Do not replay historical bytes from a newly identifiable old stream.
                DateTimeOffset start;
                if(DateTimeOffset.TryParse(Json.Text(row,"start"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out start)
                   &&start>=previousUtc&&start<=utc){
                    down+=d;up+=u;
                }
            }
        }
        if(hasRows&&!hasHost){Clear();NoHost=true;return;}
        NoHost=false;
        if(Started){
            points.Add(new Point(now,elapsed,down,up));
            points.RemoveAll(x=>now-x.Time>=60);
            if(points.Count>60)points.RemoveRange(0,points.Count-60);
        }
        previous=next;Count=next.Count;last=now;previousUtc=utc;
    }
}
}
