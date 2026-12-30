using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace OfficeWifi {
public sealed class BillPoint {
    public long At,Used;
}
public sealed class Forecast {
    public double BytesPerSecond;
    public long Balance,Span;
    public bool Local;
    public double Seconds {get{return BytesPerSecond>0?Balance/BytesPerSecond:Double.PositiveInfinity;}}
    public int Risk {get{return Seconds<=1800?4:Seconds<=7200?3:Seconds<=21600?2:Seconds<=86400?1:0;}}
    public string Duration {
        get{
            double t=Seconds;
            if(Double.IsInfinity(t))return "待积累数据";
            if(t<=0)return "可能已用尽";
            if(t<60)return "不足 1 分钟";
            if(t<3600)return "约 "+Math.Ceiling(t/60)+" 分钟";
            if(t<172800)return "约 "+(t/3600).ToString("0.#")+" 小时";
            return t>=30*86400?"超过 30 天":"约 "+(t/86400).ToString("0.#")+" 天";
        }
    }
    public string Describe(){
        return (Local?"本机近 "+(Span<60?Span+" 秒":Math.Max(1,(int)Math.Round(Span/60.0))+" 分钟"):"账单近 "+(Span>=3600?(Span/3600.0).ToString("0.#")+" 小时":Math.Round(Span/60.0)+" 分钟"))+
            "  ·  "+UsageInfo.Amount((long)Math.Min(1e18,BytesPerSecond*3600))+"/小时  ·  "+(Balance>0?"预计可用 ":"")+Duration;
    }
}
// Only cumulative usage and timestamps from the same plan are persisted. Live counters stay in RAM.
public sealed partial class QuotaCache {
    public List<BillPoint> Trend=new List<BillPoint>();
    void Track(UsageInfo next){
        if(Trend==null)Trend=new List<BillPoint>();
        var prev=Usage;
        if(prev==null||!prev.Valid||next.Total!=prev.Total||next.Used<prev.Used||next.Expires!=prev.Expires){
            Trend.Clear();
        }else if(prev.Updated>0&&prev.Updated<next.Updated){
            Trend.Add(new BillPoint{At=prev.Updated,Used=prev.Used});
        }
        Trend=Trend.Where(x=>x!=null&&x.At>0&&x.At<next.Updated&&x.At>=next.Updated-43200&&x.Used>=0&&x.Used<=next.Used)
            .OrderByDescending(x=>x.At).Take(24).ToList();
    }
    public Forecast Estimate(long now,Forecast observed=null){
        var u=Usage;
        if(u==null||!u.Valid||u.Left==0||u.Updated>now||u.Stale(now)||u.ExpiryLevel(now)==4)return null;
        Forecast bill=null;
        if(Trend!=null&&now-u.Updated<=21600){
            // A short interval can reflect a delayed update. Use at least 15 minutes of comparable bills.
            var p=Trend.Where(x=>x!=null&&x.At>0&&x.At<=u.Updated-900&&x.At>=u.Updated-43200&&x.Used>=0&&x.Used<=u.Used)
                .OrderByDescending(x=>x.At).FirstOrDefault();
            if(p!=null&&u.Used>p.Used){
                long span=u.Updated-p.At;
                bill=new Forecast{Balance=u.Left,BytesPerSecond=(u.Used-p.Used)/(double)span,Span=span};
            }
        }
        return observed!=null&&(bill==null||observed.Seconds<bill.Seconds)?observed:bill;
    }
    // Smart scheduling is the only online policy. The clock for an exhausted
    // account starts at the first zero bill, not at every subsequent poll.
    public int Cadence(long now,int observedRisk=0){
        var u=Usage;
        if(Failed)return Failures==1?1800:Failures==2?3600:Failures==3?7200:MaxInterval;
        if(u==null||!u.Valid||u.Stale(now)||u.ExpiryLevel(now)==4)return MaxInterval;
        if(u.Left==0){
            long first=EmptySince>0&&EmptySince<=u.Updated?EmptySince:u.Updated;
            long age=u.Updated-first;
            return age<7200?1800:age<43200?3600:7200;
        }
        var bill=Estimate(now);
        int risk=Math.Max(observedRisk,bill==null?0:bill.Risk);
        if(u.UsageLevel()>=99||risk>=3)return 1800;
        if(u.UsageLevel()>=90||risk==2)return 3600;
        if(u.UsageLevel()>=70||risk==1)return 7200;
        return MaxInterval;
    }
    public long Next(long now,int risk=0){
        long anchor=Attempt;
        if(Usage!=null&&Usage.Valid)anchor=Math.Max(anchor,Usage.Updated);
        return Math.Max(RetryAfter,anchor<=0?0:anchor+Cadence(now,risk));
    }
    public long ManualWait(long now){
        long ready=Attempt<=0?0:Attempt+ManualInterval;
        return Math.Max(0,Math.Max(ready,RetryAfter)-now);
    }
    public bool Due(long now,int risk=0){return now>=Next(now,risk)&&now>=Attempt;}
    public bool ShouldFetch(PlanQuery query,long now,int risk=0){
        return query==PlanQuery.Manual?ManualWait(now)==0:query==PlanQuery.Automatic&&Due(now,risk);
    }
}
// Reuse FlClash connection snapshots. Count only byte deltas of known proxy chains in the matching profile.
public sealed class QuotaMeter {
    sealed class Counter {public long Rx,Tx;}
    sealed class Slice {public long Start,End;public double Bytes;}
    readonly Queue<Slice> samples=new Queue<Slice>();
    Dictionary<string,Counter> prior=new Dictionary<string,Counter>(StringComparer.Ordinal);
    DateTimeOffset lastUtc;
    string profile="";
    long stamp,previous;
    double total;
    public void Clear(){
        samples.Clear();prior.Clear();total=0;profile="";stamp=previous=0;
    }
    public void Read(J raw,DateTimeOffset utc,Snapshot snapshot,string billedProfile,UsageInfo u){
        long now=utc.UtcDateTime.Ticks/TimeSpan.TicksPerSecond-62135596800L;
        if(snapshot==null||u==null||!u.Valid||u.Left==0||u.Stale(now)||String.IsNullOrEmpty(billedProfile)||
            snapshot.Profile!=billedProfile||snapshot.Mode=="direct"||snapshot.Group==null||raw==null||!(Json.Val(raw,"connections") is object[])){
            Clear();return;
        }
        if(profile!=billedProfile||stamp!=u.Updated||now<previous||now-previous>15)Clear();
        if(previous==now)return;
        var nodes=new HashSet<string>(snapshot.Group.Nodes,StringComparer.Ordinal);
        var next=new Dictionary<string,Counter>(StringComparer.Ordinal);
        double bytes=0;
        foreach(var item in Json.Array(raw,"connections")){
            var row=Json.Obj(item);
            string id=Json.Text(row,"id");
            if(id==""||next.ContainsKey(id)||!Json.Array(row,"chains").OfType<string>().Any(nodes.Contains))continue;
            long rx,tx;
            if(!long.TryParse(Convert.ToString(Json.Val(row,"download"),CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out rx)||
               !long.TryParse(Convert.ToString(Json.Val(row,"upload"),CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out tx))continue;
            next[id]=new Counter{Rx=rx,Tx=tx};
            if(previous==0)continue;
            Counter old;
            if(prior.TryGetValue(id,out old)){
                if(rx>=old.Rx&&tx>=old.Tx)bytes+=(double)(rx-old.Rx)+(tx-old.Tx);
            }else{
                DateTimeOffset began;
                if(DateTimeOffset.TryParse(Json.Text(row,"start"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out began)
                    &&began>=lastUtc&&began<=utc)bytes+=(double)rx+tx;
            }
        }
        if(previous!=0){
            samples.Enqueue(new Slice{Start=previous,End=now,Bytes=bytes});total+=bytes;
            while(samples.Count>0&&samples.Peek().Start<now-300)samples.Dequeue();
        }
        prior=next;previous=now;lastUtc=utc;stamp=u.Updated;profile=billedProfile;
    }
    public Forecast Rate(long now,string billedProfile,UsageInfo u){
        if(u==null||profile!=billedProfile||stamp!=u.Updated||samples.Count<3||previous>now||now-previous>15)return null;
        long start=samples.Peek().Start,span=previous-start;
        if(span<15)return null;
        double bytes=samples.Sum(x=>x.Bytes);
        if(bytes<1024*1024||samples.Where(x=>x.End<=start+span/3).Sum(x=>x.Bytes)<bytes*.1||
            samples.Where(x=>x.Start>=previous-span/3).Sum(x=>x.Bytes)<bytes*.1)return null;
        var pace=new Forecast{Local=true,Span=span,BytesPerSecond=bytes/span,Balance=(long)Math.Max(0,u.Left-total)};
        // Early warning only for sustained large transfers with a very short runway.
        if(span<90&&(bytes<32*1024*1024||pace.Seconds>600))return null;
        return pace;
    }
}
}
