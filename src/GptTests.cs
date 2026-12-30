using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OfficeWifi;
using J=System.Collections.Generic.Dictionary<string,object>;

class GptTransport:HttpMessageHandler {
    public bool matched=true,stale,bad,auth,timeout;
    public int calls;
    public J Node(){
        var at=DateTime.UtcNow.AddMinutes(stale?-1:0).ToString("o");
        var sample=new J{{"time",at},{"delay",345}};
        var site=new J{{"alive",matched},{"history",new object[]{new J{{"time",at},{"delay",matched?345:0}}}}};
        return new J{{"type","Trojan"},{"history",new object[]{sample}},{"extra",new J{{GptSpeed.Url,site}}}};
    }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        calls++;
        string route=req.RequestUri.PathAndQuery;
        bool test=route=="/proxies/B/delay?timeout=3000&url="+Uri.EscapeDataString(GptSpeed.Url)+"&expected=200";
        bad|=(!test&&route!="/proxies/B")||req.Method!=HttpMethod.Get||req.RequestUri.Host!="127.0.0.1"||
            req.Headers.Authorization.ToString()!="Bearer fixture-only";
        var status=auth?HttpStatusCode.Unauthorized:timeout?HttpStatusCode.GatewayTimeout:HttpStatusCode.OK;
        return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(test?"{\"delay\":345}":Store.Codec().Serialize(Node()))});
    }
}

class GptTests {
    static J Flow(string host,int down,string node="N0"){
        return new J{{"connections",new object[]{new J{{"id","same"},{"metadata",new J{{"host",host}}},
            {"chains",new object[]{node}},{"download",down},{"upload",10}}}}};
    }
    public static async Task Run(Action<string,bool> ok){
        var none=CancellationToken.None;
        var legacy=Store.Codec().Deserialize<Score>("{\"Data\":[]}");
        legacy.Purge();legacy.Add(100);int normal=legacy.Value;
        legacy.AddGpt(0);
        ok("GPT unavailable leaves the old score intact",legacy.Value==normal&&legacy.GptLast==0&&!legacy.GptDue(false));
        legacy.AddGpt(800);
        ok("GPT 800 ms yields 50 site points at 60 percent",Math.Abs(legacy.Value-(.4*normal+.6*50))<=1&&legacy.Last==100&&legacy.Success==100&&legacy.Data.Count==1);
        var fast=new Score();fast.Add(240);fast.AddGpt(220);
        var slow=new Score();slow.Add(35);slow.AddGpt(2500);
        ok("GPT fast site beats a much lower generic latency",fast.Value>85&&slow.Value<=45&&fast.Sort>slow.Sort+35);
        slow.AddGpt(-1);ok("GPT repeated slow or unreachable is heavily downranked",slow.Value<=20&&slow.Success==100);
        slow.AddGpt(130);ok("GPT recovery removes the consecutive penalty",slow.Value>45);
        var broken=new Score();broken.Add(70);broken.Add(-1);broken.Add(-1);broken.AddGpt(35);
        ok("GPT fast response cannot hide a general outage",broken.Value<=21);
        var never=new Score();never.Add(-1);never.AddGpt(40);
        ok("GPT never makes a failed node healthy",never.Value==0);
        var old=new Score();old.Add(100);old.AddGpt(2400);old.GptData.Last().At-=3500;old.LastGptAttempt-=3500;
        ok("GPT aging approaches original score",Math.Abs(old.Value-normal)<4);
        old.GptData.Last().At-=200;old.LastGptAttempt-=200;old.Purge();
        ok("GPT sample expires at one hour",old.GptLast==0&&old.Value==normal&&old.GptDue(false));
        for(int i=0;i<50;i++){legacy.Add(55);legacy.AddGpt(423);}
        string serialized=Store.Codec().Serialize(legacy);
        var back=Store.Codec().Deserialize<Score>(serialized);
        ok("GPT restart preserves limit and cooldown without URLs",back.GptLast==423&&!back.GptDue(true)&&back.Data.Count+back.GptData.Count==40&&back.GptData.Count==8&&!serialized.Contains("chatgpt")&&!serialized.Contains("HasGpt"));
        var h=new GptTransport();var ctrl=new Control(h);
        int timing=await ctrl.Delay("B",GptSpeed.Url,3000,none);
        ok("GPT expected 200 and fresh per-site timing verified on loopback",timing==345&&!h.bad&&h.calls==2);
        h.matched=false;
        ok("GPT quick error page earns no timing",await ctrl.Delay("B",GptSpeed.Url,3000,none)==0);
        var root=Json.Parse(TestTransport.Proxies());Json.Child(root,"proxies")["B"]=h.Node();
        var snap=Snapshot.FromJson(root,"rule","p","");
        ok("GPT does not reappear as a generic passive result",!snap.Recent.ContainsKey("B")&&snap.Recent.ContainsKey("香港 1"));
        h.matched=true;h.stale=true;
        ok("GPT stale or absent confirmation is discarded",await ctrl.Delay("B",GptSpeed.Url,3000,none)==0&&GptSpeed.Verified(new J(),345,DateTimeOffset.UtcNow)==0);
        h.stale=false;h.timeout=true;
        ok("GPT timeout contributes a failed timing",await ctrl.Delay("B",GptSpeed.Url,3000,none)==-1);
        h.timeout=false;h.auth=true;bool denied=false;
        try{await ctrl.Delay("B",GptSpeed.Url,3000,none);}catch(Offline){denied=true;}
        ok("GPT controller failure is not a site timeout",denied);
        var f=new Streams();
        ok("GPT only active matching proxy traffic schedules measurement",
            !f.Read(Flow("chatgpt.com",500),"N0").GptActive&&!f.Read(Flow("chatgpt.com",500),"N0").GptActive&&
            !f.Read(Flow("chatgpt.com.example.org",501),"N0").GptActive&&f.Read(Flow("chatgpt.com",502),"N0").GptActive&&
            f.Read(Flow("api.openai.com",503),"N0").GptActive&&!f.Read(Flow("chatgpt.com",510,"DIRECT"),"N0").GptActive);
        f.Clear();f.Read(new J(),"N0");
        ok("GPT new activity after an empty interval is recognized",f.Read(Flow("chatgpt.com",510),"N0").GptActive);
        var z=new Case();var g=z.api.Get().Group;
        z.api.Answer=(n,u)=>u==GptSpeed.Url?210:99;
        int first=await z.opt.MeasureGpt(g,g.Nodes,4,true,none);
        int reuse=await z.opt.MeasureGpt(g,g.Nodes,4,true,none);
        ok("GPT batch never expands to all nodes or rotates on repeated clicks",first==4&&reuse==0&&z.api.Calls==4&&z.api.GptCalls==4&&z.api.Picks.Count==0);
        var rating=z.stats.Get("N0");rating.LastGptAttempt-=65;
        ok("GPT manual 60 s and automatic 10 min reuse",rating.GptDue(true)&&!rating.GptDue(false));
        z.stats.Scope="different";ok("GPT separate network history",z.stats.Get("N0").GptLast==0);
        z=new Case();g=z.api.Get().Group;
        z.api.Answer=(n,u)=>{throw new Offline("fixture");};
        await z.opt.MeasureGpt(g,new[]{"N0"},1,false,none);
        ok("GPT unavailable control neither poisons score nor causes rapid retries",z.stats.Get("N0").Value==-1&&!z.stats.Get("N0").GptDue(false)&&z.api.Picks.Count==0);
        z=new Case();z.api.Slow=true;
        using(var cts=new CancellationTokenSource()){
            var task=z.opt.MeasureGpt(g,new[]{"N1"},1,true,cts.Token);cts.Cancel();
            bool stopped=false;try{await task;}catch(OperationCanceledException){stopped=true;}
            ok("GPT cancelled sample never changes rating",stopped&&z.stats.Get("N1").GptLast==0);
        }
        z=new Case();z.api.Answer=(n,u)=>{z.stats.Scope="later";return 210;};
        await z.opt.MeasureGpt(g,new[]{"N1"},1,true,none);
        ok("GPT late result ignored on scope change",z.stats.Get("N1").GptLast==0);
        z=new Case();z.opt.ObserveGptUse();
        z.api.Answer=(n,u)=>n=="N0"?-1:u==GptSpeed.Url?(n=="N2"?200:2500):(n=="N1"?60:185);
        await z.Run();
        ok("GPT preferred candidate wins during actual automatic failover",z.api.Current=="N2"&&z.api.GptCalls==3&&z.api.Picks.Count==1);
        z=new Case();z.opt.ObserveGptUse();
        foreach(string node in g.Nodes.Skip(1))z.stats.Get(node).Add(40);
        z.stats.Get("N12").AddGpt(490);
        z.api.Answer=(n,u)=>n=="N0"?-1:u==GptSpeed.Url?2020:62;
        bool outsideFirstNine=!z.opt.Rank(g).Take(9).Contains("N12");
        await z.Run();
        ok("GPT known fast node survives unmeasured generic leaders",outsideFirstNine&&z.api.Current=="N12"&&z.api.GptCalls==2);
        z=new Case();z.api.Answer=(n,u)=>n=="N0"?-1:77;
        await z.Run();
        ok("GPT no automatic candidate probes without activity",z.api.GptCalls==0&&z.api.Current!="N0");
        z=new Case();z.opt.ObserveGptUse();z.api.Answer=(n,u)=>u==Optimizer.Second?-1:130;
        await z.Run(false);
        ok("GPT budget holds across three candidate batches",z.api.GptCalls==3&&z.api.Picks.Count==0);
        z=new Case();z.opt.ObserveGptUse();z.api.Answer=(n,u)=>u==GptSpeed.Url?-1:75;
        z.stats.Get("N0").AddGpt(-1);z.stats.Get("N0").AddGpt(-1);await z.Run();
        ok("GPT timing alone does not switch a healthy connection",z.api.GptCalls==0&&z.api.Picks.Count==0);
    }
}
