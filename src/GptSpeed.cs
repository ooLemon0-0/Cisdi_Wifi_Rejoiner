using System;
using System.Collections.Generic;
using System.Linq;
using System.Web.Script.Serialization;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace OfficeWifi {
public static class GptSpeed {
    public const string Url="https://chatgpt.com/";
    public const int Reuse=600,ManualReuse=60,Midpoint=800,Slow=2000;
    public const double Share=.60;
    public static J Details(J node){return Json.Child(Json.Child(node,"extra"),Url);}
    // Mihomo also appends a URL test to the unqualified history. Never count it twice.
    public static bool IsSiteTest(J node,J last){
        string stamp=Json.Text(last,"time");
        return stamp!=""&&Json.Array(Details(node),"history").OfType<J>().Any(x=>Json.Text(x,"time")==stamp);
    }
    // The top-level delay alone does not indicate whether the expected status matched.
    // 0 means no validated timing. -1 is reserved for an unsuccessful delay test.
    public static int Verified(J node,int delay,DateTimeOffset started){
        var site=Details(node);
        var sample=Json.Array(site,"history").LastOrDefault() as J;
        DateTimeOffset at;
        if(!Object.Equals(Json.Val(site,"alive"),true)||sample==null||delay<=0||delay>=65535||
            Json.Number(sample,"delay")!=delay||
            !DateTimeOffset.TryParse(Json.Text(sample,"time"),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out at)||
            at<started.AddSeconds(-1)||at>DateTimeOffset.UtcNow.AddSeconds(1))return 0;
        return delay;
    }
}

public partial class Score {
    public List<Reading> GptData=new List<Reading>();
    public long LastGptAttempt;
    void PurgeGpt(long now){
        if(GptData==null)GptData=new List<Reading>();
        GptData.RemoveAll(r=>r==null||r.At<now-Window||r.At>now+60||r.Ms==0||r.Ms< -1||r.Ms>=65535);
        if(GptData.Count>1)GptData=GptData.OrderBy(r=>r.At).ToList();
        if(GptData.Count>8)GptData.RemoveRange(0,GptData.Count-8);
        if(LastGptAttempt<now-Window||LastGptAttempt>now+60)LastGptAttempt=0;
        if(GptData.Count>0)LastGptAttempt=Math.Max(LastGptAttempt,GptData.Last().At);
    }
    public bool GptDue(bool manual){
        return Store.Now-LastGptAttempt>=(manual?GptSpeed.ManualReuse:GptSpeed.Reuse);
    }
    public void AddGpt(int ms){
        LastGptAttempt=Store.Now;
        if(ms==-1||ms>0&&ms<65535)GptData.Add(new Reading{At=LastGptAttempt,Ms=ms,Own=true});
        Purge();
    }
    [ScriptIgnore] public int GptLast {get{
        return GptData.Count==0||GptData.Last().At<=Store.Now-Window?0:GptData.Last().Ms;
    }}
    [ScriptIgnore] public bool HasGpt {get{return LastGptAttempt>0||GptData.Count>0;}}
    // Fade back to the unmodified network score when a site measurement grows stale.
    int WithGpt(int generic,long now,int badTail){
        double total=0,points=0;
        long latest=0;
        int slowTail=0;
        foreach(var r in GptData){
            long age=now-r.At;
            if(age>=Window||age< -60)continue;
            double w=Weight(age),ratio=r.Ms/(double)GptSpeed.Midpoint;
            if(r.Ms>0)points+=w*100/(1+ratio*ratio);
            total+=w;latest=r.At;
            slowTail=r.Ms<0||r.Ms>=GptSpeed.Slow?slowTail+1:0;
        }
        if(total==0)return generic;
        int baseline=generic<0?35:generic;
        double combined=baseline*(1-GptSpeed.Share)+GptSpeed.Share*points/total;
        if(slowTail>0)combined=Math.Min(slowTail>1?20:45,combined);
        // A fast site response cannot override a general connectivity failure.
        if(badTail>0)combined=Math.Min(baseline,combined);
        double fresh=Math.Min(1,(Window-(now-latest))/(double)(Window-GptSpeed.Reuse));
        return (int)Math.Round(baseline+fresh*(combined-baseline));
    }
}

public partial class Optimizer {
    string usageScope;
    long gptActiveUntil;
    public void ObserveGptUse(){usageScope=book.Scope;gptActiveUntil=Store.Now+GptSpeed.Reuse;}
    public bool RecentGptUse{get{return usageScope==book.Scope&&gptActiveUntil>Store.Now;}}
    // Keep a recently verified fast node in the first batch, even in a large group
    // where many untested nodes have excellent generic scores. Final order uses Value.
    internal List<string> Candidates(Group g){
        var pool=Rank(g).Where(n=>n!=g.Now&&!book.Get(n).Cooling).ToList();
        long since=Store.Now-GptSpeed.Reuse;
        int index=pool.FindIndex(n=>{
            var s=book.Get(n);
            return s.GptLast>0&&s.GptLast<=GptSpeed.Midpoint&&s.GptData.Last().At>=since&&s.Sort>=60;
        });
        if(index>=3){string name=pool[index];pool.RemoveAt(index);pool.Insert(2,name);}
        return pool;
    }
    // Use the same limiter for background sampling, manual tests and candidate selection.
    // No endpoint failure here may move a node, report a Wi-Fi fault or add to the general history.
    async Task<int> ReadGpt(string name,CancellationToken ct){
        try{return await api.Delay(name,GptSpeed.Url,Math.Max(3000,opt.Timeout),ct);}
        catch(Exception){ct.ThrowIfCancellationRequested();return 0;}
    }
    public async Task<int> MeasureGpt(Group g,IEnumerable<string> choices,int limit,bool manual,CancellationToken ct,Func<bool> valid=null){
        string scope=book.Scope;
        var names=choices.Where(n=>g.Nodes.Contains(n)).Distinct().Take(limit).Where(n=>book.Get(n).GptDue(manual)).ToArray();
        int attempts=0;
        for(int i=0;i<names.Length;i+=opt.Concurrent){
            ct.ThrowIfCancellationRequested();
            if(scope!=book.Scope||valid!=null&&!valid())break;
            var batch=names.Skip(i).Take(opt.Concurrent).ToArray();
            foreach(string n in batch)book.Get(n).LastGptAttempt=Store.Now;
            book.Dirty=true;attempts+=batch.Length;
            var ms=await Task.WhenAll(batch.Select(n=>ReadGpt(n,ct)));
            ct.ThrowIfCancellationRequested();
            if(scope!=book.Scope||valid!=null&&!valid())break;
            for(int j=0;j<batch.Length;j++)book.Get(batch[j]).AddGpt(ms[j]);
            book.Dirty=true;
        }
        return attempts;
    }
}
}
