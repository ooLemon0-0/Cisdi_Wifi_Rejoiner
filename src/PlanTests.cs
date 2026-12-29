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
        ok("standard mode keeps 6h cooldown on failure and clock rollback",!cache.Due(now+21599)&&!cache.Due(now-3600)&&cache.Due(now+21600));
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
        CheckHandoff(ok);
        Disk(ok);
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
