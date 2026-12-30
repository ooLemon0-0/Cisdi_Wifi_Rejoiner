using System;
using System.Linq;
using System.Collections.Generic;
using OfficeWifi;
using J=System.Collections.Generic.Dictionary<string,object>;

class AdaptiveTests {
    const long G=UsageInfo.G;
    static UsageInfo Plan(long used,long at){
        return new UsageInfo{Total=150*G,Used=used*G,Updated=at,Remote=true};
    }
    static Forecast Speed(double seconds){
        return new Forecast{Balance=10*G,BytesPerSecond=10*G/seconds,Span=180};
    }
    public static void Run(Action<string,bool> ok){
        long t=Store.Now;
        var good=new Score();good.Add(85,true,t);
        var old=new Score();old.Add(20,true,t-2400);
        ok("older excellent delay ranks below fresh success",old.Value<good.Value);
        var mixed=new Score();mixed.Add(70,true,t-600);mixed.Add(-1,true,t);
        ok("half weight after ten minutes",Math.Abs(mixed.Success-100.0/3)<.15);
        mixed.Add(-1,true,t);
        ok("two consecutive failures suppress old good score",mixed.Value<=21&&mixed.Sort<new Score().Sort);
        mixed.Add(85,true,t);mixed.Add(75,true,t);
        ok("live recovery lifts outage penalty",mixed.Value>55&&mixed.Last==75);
        mixed.Hold=t+15;ok("existing cooldown outranks score",mixed.Sort<0);
        var recent=new Score();
        for(int i=0;i<35;i++)recent.Add(60,true,t-100-i);
        recent.Add(1900,true,t-1);recent.Add(1700,true,t);
        ok("repeated high latency beats a dense batch of old successes",recent.Value<=21);
        var expired=new Score();expired.Add(30,true,t-3601);expired.Add(75,true,t-86401);
        ok("older than one hour means unrated, keep at most a day",expired.Data.Count==1&&expired.FreshCount==0&&expired.Value==-1&&expired.Last==0&&expired.Sort==35);
        expired.Add(55,true,t);expired.Add(1900,false,t-20);
        ok("delayed passive test cannot replace the newest sample",expired.Last==55&&expired.FreshCount==2);
        ok("old bandwidth peak cannot block a new observation",expired.ObserveTransfer(9000,t-601)&&expired.ObserveTransfer(300,t)&&expired.BestKbps==300);
        ok("fresh bandwidth proof not replaced by a smaller transfer",!expired.ObserveTransfer(90,t+12));
        var never=new Score();never.Add(18,true,t+500);
        ok("future score ignored",never.Data.Count==0);
        long now=UsageInfo.Now;
        var q=new QuotaCache{Attempt=now,Usage=Plan(10,now)};
        ok("normal bill still checked at six hours",!q.Due(now+21599)&&q.Due(now+21600));
        q.Usage=Plan(105,now);
        ok("45 G gives two hour interval",q.Cadence(now)==7200&&!q.Due(now+7199)&&q.Due(now+7200));
        q.Usage=Plan(135,now);
        ok("15 G gives one hour interval",q.Cadence(now)==3600&&!q.Due(now+3599)&&q.Due(now+3600));
        var legacy=Store.Codec().Deserialize<DeviceConfig>("{\"AutoUpdates\":true,\"AdaptiveQuota\":false}");
        ok("old fixed flag cannot select a fixed schedule",legacy.AutoUpdates&&
            !Store.Codec().Serialize(legacy).Contains("AdaptiveQuota")&&q.Cadence(now,4)==1800);
        ok("severe burn cannot exceed two checks per hour",!q.Due(now+1799,4)&&q.Due(now+1800,4));
        q.Attempt=now-86400;
        ok("recent FlClash bill avoids redundant query",!q.Due(now+20,3));
        q.Attempt=now;q.Failed=true;
        ok("legacy failure keeps its old retry bound, no clock rollback retries",!q.Due(now-2,4)&&!q.Due(now+21599,4)&&q.Due(now+21600,4));
        q.Failed=false;q.Usage=Plan(150,now);
        ok("empty plan checks again in half an hour",q.Cadence(now,4)==1800&&!q.Due(now+1799)&&q.Due(now+1800));
        q.Usage=Plan(149,now);
        ok("last gigabyte checks at urgent cadence",q.Cadence(now)==1800);
        q.Usage=Plan(146,now);q.Usage.Expires=now-1;
        ok("expired plans do not accelerate",q.Cadence(now,4)==21600);
        q=new QuotaCache();
        q.Adopt(Plan(50,now-7200));
        ok("single bill has no estimate",q.Estimate(now)==null);
        q.Adopt(Plan(60,now));
        var f=q.Estimate(now);
        ok("two bills produce account-wide rate and 18h forecast",f!=null&&!f.Local&&f.Risk==1&&f.Seconds==64800&&q.Cadence(now)==7200);
        ok("discard obsolete predictions",q.Estimate(now+21601)==null);
        var q2=Store.Codec().Deserialize<QuotaCache>(Store.Codec().Serialize(q));
        ok("forecast survives restart",q2.Estimate(now).Seconds==64800);
        q2.Adopt(Plan(1,now+1));
        ok("counter reset clears history",q2.Trend.Count==0&&q2.Estimate(now+1)==null);
        q2.Adopt(Plan(5,now+2));
        ok("sub-minute bills do not generate rate spikes",q2.Estimate(now+2)==null);
        var changed=Plan(8,now+3);changed.Total=200*G;q2.Adopt(changed);
        ok("a different quota starts a new history",q2.Trend.Count==0);
        q2=new QuotaCache();
        for(int i=0;i<70;i++)q2.Adopt(Plan(i,now-7200+i*100));
        ok("bounded quota history",q2.Trend.Count==24);
        ok("forecast escalation boundaries",Speed(86401).Risk==0&&Speed(86400).Risk==1&&Speed(21600).Risk==2&&Speed(7200).Risk==3&&Speed(1800).Risk==4);
        var r=new QuotaReminder();var u=Plan(60,now);
        ok("fast flow warns before amount threshold",r.Advance("p",u,now,Speed(22000)).Contains("较快"));
        ok("no repeated forecast on adjacent reads",r.Advance("p",u,now+20,Speed(21900))=="");
        r=Store.Codec().Deserialize<QuotaReminder>(Store.Codec().Serialize(r));
        ok("suppress after restart, escalate when risk rises",r.Advance("p",u,now+50,Speed(23000))==""&&r.Advance("p",u,now+55,Speed(3000)).Contains("很快"));
        ok("fresh low bill renews alerts",r.Advance("p",Plan(1,now+1),now+60,Speed(80000))!="");
        ok("remaining 3 G and 1 G alert thresholds",Plan(147,now).UsageLevel()==98&&Plan(149,now).UsageLevel()==99);
        ok("one notification for concurrent risks",r.Advance("p",Plan(135,now+2),now+70,Speed(600))!=""&&r.Advance("p",Plan(135,now+2),now+80,Speed(600))=="");
        Meter(ok);
    }
    static J Connection(string id,string chain,long rx,long tx){
        return new J{{"id",id},{"chains",new object[]{chain}},{"download",rx},{"upload",tx}};
    }
    static void Meter(Action<string,bool> ok){
        long t=UsageInfo.Now;
        var u=Plan(140,t-300);
        var snap=new Snapshot{Profile="sample",Mode="rule",Group=new Group{Nodes=new List<string>{"Proxy"}}};
        var meter=new QuotaMeter();
        var utc=DateTimeOffset.UtcNow.AddSeconds(-120);
        long start=utc.UtcDateTime.Ticks/TimeSpan.TicksPerSecond-62135596800L;
        long mb=1024*1024;
        for(int i=0;i<=12;i++){
            var c=Connection("sample","Proxy",9*G+i*10*mb,i*10*mb);
            var v=new J{{"connections",new object[]{c,c,Connection("direct","DIRECT",i*5*G,0)}}};
            meter.Read(v,utc.AddSeconds(i*10),snap,"sample",u);
            if(i==8)ok("brief burst cannot trigger forecast",meter.Rate(start+80,"sample",u)==null);
        }
        var f=meter.Rate(start+120,"sample",u);
        ok("count matching bidirectional deltas only, exclude baseline, duplicate and direct",f!=null&&f.Local&&f.BytesPerSecond==2*mb&&f.Balance==10*G-240*mb);
        ok("estimate invalidated by profile change, fresh bill or 15s observation gap",
            meter.Rate(start+120,"other",u)==null&&meter.Rate(start+120,"sample",Plan(141,t))==null&&meter.Rate(start+136,"sample",u)==null);
        meter.Clear();
        var urgent=Plan(149,t-200);
        for(int i=0;i<=3;i++){
            meter.Read(new J{{"connections",new object[]{Connection("urgent","Proxy",i*50*mb,0)}}},
                utc.AddSeconds(5*i),snap,"sample",urgent);
            if(i==2)ok("no prediction before 15 seconds",meter.Rate(start+10,"sample",urgent)==null);
        }
        var early=meter.Rate(start+15,"sample",urgent);
        ok("sustained urgent 1 G download bypasses 90 second warm-up",early!=null&&early.Risk==4&&early.Seconds<90);
        meter.Clear();
        for(int i=0;i<=12;i++){
            meter.Read(new J{{"connections",new object[]{Connection("burst","Proxy",i<4?0:5*G,0)}}},
                utc.AddSeconds(10*i),snap,"sample",u);
        }
        ok("a single transfer spike is not sustained usage",meter.Rate(start+120,"sample",u)==null);
    }
}
