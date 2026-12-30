using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Collections.Generic;
using OfficeWifi;
class PlanTests {
    static UsageInfo Plan(long used,long at,long expire=0){
        return new UsageInfo{Total=150*UsageInfo.G,Used=used*UsageInfo.G,Updated=at,Expires=expire};
    }
    public static void Run(Action<string,bool> ok){
        long now=UsageInfo.Now;
        var q=UsageInfo.Header("upload=53687091200; Download=56371445760; total=161061273600; expire=1800077071",now);
        ok("quota header combines both directions in provider units",q!=null&&q.Used*2==205*UsageInfo.G&&q.Total==150*UsageInfo.G&&q.Left*2==95*UsageInfo.G&&q.Remote);
        ok("empty, malformed and unlimited reports are not treated as zero",UsageInfo.Header("total=1",now)==null&&UsageInfo.Header("upload=0;download=0;total=0",now)==null&&UsageInfo.Header("upload=5;download=-1;total=100",now)==null);
        ok("quota refuses duplicate and overflowing counters",UsageInfo.Header("upload=1;upload=2;download=1;total=10",now)==null&&UsageInfo.Header("upload=9223372036854775807;download=1;total=10",now)==null);
        ok("quota rejects insecure, changed and non-default endpoints",!QuotaSource.Approved(new Uri("http://example.org/"))&&!QuotaSource.Approved(new Uri("https://user:pass@example.org"))&&!QuotaSource.Approved(new Uri("https://example.org:5555"))&&!QuotaSource.Approved(new Uri("https://example.org")));
        var cache=new QuotaCache{Attempt=now,Failed=true};
        ok("legacy failed attempt and clock rollback are respected",!cache.Due(now+21599)&&!cache.Due(now-3600)&&cache.Due(now+21600));
        cache.Adopt(q);
        ok("old local bill cannot overwrite fresh provider report",!cache.Adopt(Plan(70,now-1000))&&cache.Usage==q);
        var reboot=Store.Codec().Deserialize<QuotaCache>(Store.Codec().Serialize(cache));
        ok("quota state survives restart",!reboot.Due(now+100)&&reboot.Usage.Used==q.Used);
        ok("newer reset beats old higher value",cache.Adopt(Plan(1,now+1))&&cache.Usage.Left==149*UsageInfo.G);
        var r=new QuotaReminder();
        ok("no early notification below 70 percent",r.Advance("p",Plan(104,now-90),now)=="");
        ok("warn at 45 G, then deduplicate",r.Advance("p",Plan(105,now-75),now).Contains("70%")&&r.Advance("p",Plan(119,now-60),now)=="");
        ok("80 percent once",r.Advance("p",Plan(120,now-50),now).Contains("80%")&&r.Advance("p",Plan(121,now-40),now)=="");
        r=Store.Codec().Deserialize<QuotaReminder>(Store.Codec().Serialize(r));
        ok("relaunch suppresses duplicate quota alarm",r.Advance("p",Plan(121,now-40),now)=="");
        ok("90 percent and 95 percent",r.Advance("p",Plan(135,now-30),now).Contains("90%")&&r.Advance("p",Plan(143,now-26),now).Contains("95%"));
        ok("exhausted plan never shows negative balance",r.Advance("p",Plan(170,now-25),now).Contains("用完")&&Plan(170,now).Left==0);
        ok("renewal resets quota thresholds",r.Advance("p",Plan(3,now-24),now)==""&&r.Advance("p",Plan(145,now-15),now).Contains("95%"));
        var e=new QuotaReminder();var p=Plan(10,now,now+8*86400);
        ok("no early expiry warning",e.Advance("p",p,now)=="");
        for(int i=0;i<4;i++){
            long at=p.Expires-new[]{7,3,1,0}[i]*86400L;
            string text=e.Advance("p",p,at);
            ok("expiry checkpoint "+(i+1),text!=""&&e.Expiry==i+1&&e.Advance("p",p,at+5)=="");
        }
        var stale=Plan(30,now-100000);e=new QuotaReminder();
        ok("stale cache reminder once",e.Advance("p",stale,now).Contains("待更新")&&e.Advance("p",stale,now+300)=="");
        var combined=new QuotaReminder();
        ok("consolidated alerts when multiple thresholds crossed",combined.Advance("b",Plan(149,now,now+300),now).Contains("余量及到期"));
        var previous=Store.Codec().Deserialize<Options>("{\"Enabled\":true,\"Locked\":true}");
        ok("upgrade keeps options and enables approved quota checks",previous.Locked&&previous.QuotaAlerts&&previous.QuotaOnline);
        CheckRefresh(ok);
        CheckHandoff(ok);
        Disk(ok);
    }
    static void CheckRefresh(Action<string,bool> ok){
        long now=UsageInfo.Now;
        var q=new QuotaCache{Attempt=now-120,Usage=Plan(151,now-120)};
        ok("over quota can refresh ahead of auto schedule",q.ShouldFetch(PlanQuery.Manual,now)&&!q.ShouldFetch(PlanQuery.Automatic,now));
        ok("local never queries even after deadline",!q.ShouldFetch(PlanQuery.Local,now+86400));
        ok("one minute manual cooldown includes automatic requests",q.ManualWait(now-61)==1&&q.ManualWait(now-60)==0);
        ok("no early manual query after a backwards clock change",!q.ShouldFetch(PlanQuery.Manual,now-121));
        q=new QuotaCache();
        q.Adopt(Plan(151,now-50000));q.Adopt(Plan(152,now-42800));
        ok("two hours of zero balance moves to hourly checks",q.Cadence(now)==3600&&q.EmptySince==now-50000);
        q=Store.Codec().Deserialize<QuotaCache>(Store.Codec().Serialize(q));q.Adopt(Plan(155,now-30));
        ok("persistent zero balance slows after 12 hours and survives restart",q.Cadence(now)==7200);
        q.Adopt(Plan(0,now));
        ok("reset ends exhausted schedule and forgets old rate",q.Cadence(now)==21600&&q.EmptySince==0&&q.Trend.Count==0);
        var alerts=new QuotaReminder();
        alerts.Advance("demo",Plan(150,now-120),now);
        ok("small top-up rearms depletion without duplicate prior warnings",
            alerts.Advance("demo",Plan(148,now-60),now)==""&&alerts.Advance("demo",Plan(150,now),now).Contains("用完"));
        q.Failed=true;
        for(int i=0;i<5;i++){q.Failures=i+1;ok("failure backoff level "+(i+1),q.Cadence(now)==new[]{1800,3600,7200,21600,21600}[i]);}
        using(var response=new System.Net.Http.HttpResponseMessage((System.Net.HttpStatusCode)429)){
            ok("limit without Retry-After still has a safety window",QuotaSource.ServerWait(response,now)==now+900);
            response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(2));
            ok("provider relative Retry-After",QuotaSource.ServerWait(response,now)==now+7200);
            response.Headers.RetryAfter=new System.Net.Http.Headers.RetryConditionHeaderValue(DateTimeOffset.FromUnixTimeSeconds(now+300));
            ok("provider absolute Retry-After",QuotaSource.ServerWait(response,now)==now+300);
        }
        string oldRoot=Store.Root;bool demo=Store.Demo;var cfg=DeviceConfig.Current;
        const string path=@"data\quota.json";
        try{
            Store.Root=Store.FileAt(@"work\refresh-test");Store.Demo=false;Store.Init();
            DeviceConfig.Current=new DeviceConfig{ApprovedHost=Store.Id("example.org"),ApprovedProfile="P",ApprovedDevice=DeviceConfig.LocalId};
            var baseline=new QuotaCache{Key="P",Usage=Plan(150,now-120),Attempt=now-120};
            ok("isolated quota fixture",Store.Save(path,baseline));
            int calls=0,urls=0;
            string address="https://example.org/private-fixture",selected="P";
            bool freshLocal=false;
            QuotaSource.ReadProfile local=delegate(bool include,out string key,out string url,out string profile){
                if(include)urls++;
                key=selected;url=include?address:"";profile="fixture";
                return Plan(149,freshLocal?UsageInfo.Now:now-900);
            };
            bool reserved=false,fail=false;
            QuotaSource.RequestUsage fetch=delegate(Uri uri,out string issue,out long after){
                calls++;
                var disk=Store.Load<QuotaCache>(path);
                reserved=disk.Attempt>=now&&disk.Failed&&disk.Usage!=null;
                if(fail){issue="服务商限流";after=now+3600;return null;}
                var live=Plan(3,UsageInfo.Now);live.Remote=true;
                issue="";after=0;return live;
            };
            var read=QuotaSource.CheckUsing(PlanQuery.Local,true,4,"P",local,fetch);
            ok("local reload cannot read subscription URL or replace a fresher bill",calls==0&&urls==0&&read.Cache.Usage.Left==0);
            read=QuotaSource.CheckUsing(PlanQuery.Automatic,true,4,"P",local,fetch);
            ok("automatic query does not bypass cadence",calls==0&&urls==0);
            read=QuotaSource.CheckUsing(PlanQuery.Manual,false,0,"P",local,fetch);
            ok("offline refresh keeps cached data and shows an error",calls==0&&urls==0&&read.Status!=""&&read.Cache.Usage.Left==0);
            DeviceConfig.Current.ApprovedDevice="another-device";
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("manual cannot bypass device permission",calls==0&&urls==0&&read.Status!="");
            DeviceConfig.Current.ApprovedDevice=DeviceConfig.LocalId;
            address="https://example.net/changed";
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("manual cannot bypass host permission",calls==0&&read.Status==QuotaSource.Reauthorize);
            address="https://example.org/private-fixture";selected="Q";
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("manual cannot bypass profile binding",calls==0&&read.Status==QuotaSource.Reauthorize);
            selected="P";freshLocal=true;Store.Save(path,baseline);
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("manual refresh reserves first, obtains new provider balance once",reserved&&calls==1&&read.UpdatedOnline&&
                read.Cache.Usage.Remote&&read.Cache.Usage.Left==147*UsageInfo.G&&read.Cache.Failures==0&&read.Cache.Trend.Count==0);
            freshLocal=false;
            var saved=Store.Load<QuotaCache>(path);
            ok("manual provider report wins over a fresh local cache",saved.Usage.Remote&&saved.Usage.Used==3*UsageInfo.G);
            ok("provider result persisted without subscription address",saved.Usage.Left==147*UsageInfo.G&&
                !File.ReadAllText(Store.FileAt(path)).Contains("private-fixture"));
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("double click cannot send again",calls==1&&!read.UpdatedOnline&&read.Cache.ManualWait(UsageInfo.Now)>0);
            read=QuotaSource.CheckUsing(PlanQuery.Automatic,true,4,"P",local,fetch);
            ok("no automatic request immediately after manual success",calls==1&&read.Cache.Next(now)==saved.Usage.Updated+21600);
            saved.Attempt=now-180;Store.Save(path,saved);fail=true;
            read=QuotaSource.CheckUsing(PlanQuery.Manual,true,0,"P",local,fetch);
            ok("provider error leaves latest good balance intact",calls==2&&read.Cache.Failed&&read.Status=="服务商限流"&&
                read.Cache.Usage.Left==147*UsageInfo.G&&read.Cache.Failures==1);
            saved=Store.Load<QuotaCache>(path);
            ok("rate limit blocks both modes across restarts",!saved.ShouldFetch(PlanQuery.Manual,now+3599)&&
                !saved.ShouldFetch(PlanQuery.Automatic,now+3599)&&saved.ShouldFetch(PlanQuery.Manual,now+3600));
        }finally{Store.Root=oldRoot;Store.Demo=demo;DeviceConfig.Current=cfg;}
    }
    static void CheckHandoff(Action<string,bool> ok){
        string name=Handoff.Channel+"_test_"+Guid.NewGuid().ToString("N");
        using(var single=new Mutex(true))
        using(var server=new Handoff(name)){
            bool received=false;
            var thread=new Thread(()=>{
                received=Handoff.TakeOver(single,name,4500);
                if(received)single.ReleaseMutex();
            });
            thread.IsBackground=true;thread.Start();
            for(int i=0;i<150&&!server.Pending;i++){Thread.Sleep(10);server.Check(false);}
            ok("reload waits while busy",server.Pending&&!server.Check(false)&&!received);
            ok("ready owner accepts a waiting process",server.Check(true));
            single.ReleaseMutex();thread.Join(5500);
            ok("exclusive reload transfers with no overlap",received&&!server.Check(true)&&!server.Pending);
            single.WaitOne();
            bool cancelled=false;
            var gone=new Thread(()=>{cancelled=!Handoff.TakeOver(single,name,100);});
            gone.IsBackground=true;gone.Start();gone.Join(1000);
            ok("a timed out updater cannot shut down the app",cancelled&&!server.Check(true));
            single.ReleaseMutex();
        }
        ok("missing update listener fails safely",!Handoff.TakeOver(new Mutex(false),name,100));
    }
    static void Disk(Action<string,bool> ok){
        string previous=Store.Root;
        try{
            Store.Root=Store.FileAt(@"work\quota-test");Store.Demo=false;
            Store.Init();
            string newest=Store.FileAt("logs\\"+DateTime.Today.ToString("yyyy-MM-dd")+".log");
            string old=Store.FileAt("logs\\"+DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")+".log");
            string stale=Store.FileAt("logs\\"+DateTime.Today.AddDays(-7).ToString("yyyy-MM-dd")+".log");
            string foreign=Store.FileAt(@"logs\other.txt");
            File.WriteAllText(newest,new string('X',800));File.WriteAllText(old,new string('Y',800));
            File.WriteAllText(stale,"expired");File.WriteAllText(foreign,"fixture");
            Store.Trim(1024);
            ok("log byte cap, 7 days and unrelated file protection",Store.MaxLogBytes==10485760L&&Store.LogBytes()==800&&File.Exists(newest)&&!File.Exists(old)&&!File.Exists(stale)&&File.Exists(foreign));
            var b=new Book();b.Ratings.Clear();
            for(int i=0;i<100;i++){
                var sc=b.Get("sample"+i);
                for(int j=0;j<42;j++)sc.Add(123,true,Store.Now-i*100-42+j);
            }
            b.Get("sample99").Hold=Store.Now+300;
            bool stored=b.SaveRatings(16384);
            var fromDisk=new Book();
            ok("node budget preserves fresh and cooling rows",stored&&Store.MaxNodeBytes==2097152L&&Store.NodeBytes()<=16384&&fromDisk.Ratings.Count<100&&fromDisk.Get("sample99").Cooling&&fromDisk.Get("sample0").Data.Count==40);
            ok("trimmed node JSON remains readable and aligned",fromDisk.Ratings.Count==b.Ratings.Count&&!Store.Error);
            var key=fromDisk.Get("sample0");
            key.Data.Insert(0,new Reading{At=Store.Now-700000,Ms=1});fromDisk.Purge();
            ok("age pruning marks a partially expired row for saving",fromDisk.Dirty&&key.Data.Count==40);
        }finally{Store.Root=previous;Store.Demo=true;}
    }
}
