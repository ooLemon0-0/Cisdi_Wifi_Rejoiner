using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using OfficeWifi;
using J=System.Collections.Generic.Dictionary<string,object>;

class TestTransport:HttpMessageHandler {
    public bool ok=true;
    public string called="",picked="";
    public int code=200;
    public static string Proxies(){
        var ts=DateTime.UtcNow.ToString("o");
        return Store.Codec().Serialize(new {proxies=new J{
            {"GLOBAL",new {type="Selector",now="手选",all=new[]{"手选","香港 1"}}},
            {"手选",new {type="Selector",now="香港 1",all=new[]{"香港 1","B","x/y","DIRECT","REJECT","自动","故障","手选","未知","B"}}},
            {"香港 1",new {type="Vless",history=new[]{new {time=ts,delay=145}}}},
            {"B",new {type="Trojan"}},{"x/y",new {type="Vless"}},
            {"DIRECT",new {type="Direct"}},{"REJECT",new {type="Reject"}},
            {"自动",new {type="URLTest",all=new[]{"B"}}},{"故障",new {type="Fallback",all=new[]{"B"}}}
        }});
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken ct){
        ok&=req.RequestUri.Host=="127.0.0.1"&&req.RequestUri.Port==9090&&req.Headers.Authorization.ToString()=="Bearer fixture-only";
        called=req.RequestUri.AbsoluteUri;
        string path=req.RequestUri.AbsolutePath;
        string dest=path=="/configs"?"{\"mode\":\"rule\"}":path=="/proxies"?Proxies():"{\"delay\":89}";
        if(req.Method==HttpMethod.Put){picked=Json.Text(Json.Parse(await req.Content.ReadAsStringAsync()),"name");dest="";}
        return new HttpResponseMessage((HttpStatusCode)code){Content=new StringContent(dest,Encoding.UTF8,"application/json")};
    }
}
class Fake:IControl {
    public string Current="N0",Next="",Profile="p",Mode="rule";
    public bool Ignore,FailPut,RollbackRace,FailRollback;
    public int Calls,Reads,Max,Pending,GptCalls;
    public List<string> Picks=new List<string>();
    public Func<string,string,int> Answer=(name,url)=>name=="N0"?-1:120;
    public Snapshot Get(){
        return new Snapshot{Mode=Mode,Profile=Profile,Group=new Group{Name="Selector",Now=Current,Nodes=Enumerable.Range(0,13).Select(i=>"N"+i).ToList()}};
    }
    public Task<Snapshot> Read(string id,CancellationToken ct){
        ct.ThrowIfCancellationRequested();Reads++;
        if(Next!="")Current=Next;
        if(RollbackRace&&Reads>=3)Current="N12";
        return Task.FromResult(Get());
    }
    public Task<J> Connections(CancellationToken ct){return Task.FromResult(new J());}
    public async Task<int> Delay(string name,string url,int timeout,CancellationToken ct){
        Calls++;if(url==GptSpeed.Url)GptCalls++;
        int live=Interlocked.Increment(ref Pending);Max=Math.Max(Max,live);
        try{if(Slow)await Task.Delay(30,ct);ct.ThrowIfCancellationRequested();return Answer(name,url);}
        finally{Interlocked.Decrement(ref Pending);}
    }
    public bool Slow;
    public Task Pick(string group,string name,CancellationToken ct){
        if(group!="Selector")throw new Exception("wrong group");
        Picks.Add(name);if(FailRollback&&Picks.Count>1)throw new HttpRequestException();if(!Ignore)Current=name;
        if(FailPut&&Picks.Count==1)throw new HttpRequestException();
        return Task.FromResult(0);
    }
}
class Case {
    public Fake api=new Fake();
    public Book stats=new Book();
    public Options options=new Options();
    public Optimizer opt;
    public List<NodeNotice> notices=new List<NodeNotice>();
    public List<string> logs=new List<string>();
    public int readsAtNotice;
    public Case(){
        opt=new Optimizer(api,stats,options);
        opt.Audit=logs.Add;
        opt.NotifyAuto=n=>{readsAtNotice=api.Reads;notices.Add(n);};
    }
    public Task<string> Run(bool auto=true,string node=null){return opt.Optimize(api.Get(),auto,node,CancellationToken.None);}
}
public class Scenarios {
    static J Traffic(long down,long up){
        return new J{{"connections",new object[]{new J{{"id","1"},{"chains",new object[]{"N0","Select"}},{"download",down},{"upload",up}},
            new J{{"id","2"},{"chains",new object[]{"N8","Select"}},{"download",down*5},{"upload",up*3}}}}};
    }
    public static async Task Run(Action<string,bool> ok){
        var ct=CancellationToken.None;
        var e=new Evidence();
        ok("no evidence on idle or burst",!e.Traffic(12,55)&&!Enumerable.Range(0,99).Any(i=>e.Traffic(0,0)));
        ok("ten seconds stalled uploads",!Enumerable.Range(0,9).Any(i=>e.Traffic(0,15))&&e.Traffic(0,19));
        e.Clear();
        ok("repeated connection failures",!e.Tcp(0,900)&&!e.Tcp(0,910)&&e.Tcp(0,915)&&!e.Tcp(0,915));
        var st=new Streams();var a=st.Read(Traffic(54,9),"N0");
        var b=st.Read(Traffic(55,881),"N0");var c=st.Read(Traffic(56,1881),"N0");
        ok("ignore other chains and require two stalled intervals",a.Count==1&&a.Rx==0&&b.Tx==872&&b.Rx==1&&!e.Proxy(b)&&e.Proxy(c));
        ok("flows reset on recovery",!e.Proxy(st.Read(Traffic(4285,2600),"N0")));
        var hints=new Score();hints.Add(-1,false,Store.Now-300);hints.Add(1900,false,Store.Now-7);
        ok("passive failures need active proxy traffic",Evidence.SlowHistory(hints,b)&&!Evidence.SlowHistory(hints,a));
        hints.Add(81,false,Store.Now);
        ok("fresh success clears history signal",!Evidence.SlowHistory(hints,b));
        var handler=new TestTransport();var client=new Control(handler);
        var s=await client.Read("",ct);
        ok("safe selector and leaf filtering",s.Group.Name=="手选"&&s.Group.DirectChoice&&s.Group.Nodes.SequenceEqual(new[]{"香港 1","B"})&&s.Recent[s.Current].Ms==145);
        ok("global and direct modes",Snapshot.FromJson(Json.Parse(TestTransport.Proxies()),"global","p","").Group.Name=="GLOBAL"&&Snapshot.FromJson(Json.Parse(TestTransport.Proxies()),"direct","p","").Group==null);
        ok("missing pin does not pick another selector",(await client.Read("other",ct)).Group==null);
        int ms=await client.Delay("香港 1",Optimizer.First,3000,ct);
        ok("controller delay requests use encoded paths and HTTP 204",ms==89&&handler.called.Contains("%20")&&handler.called.Contains("expected=204")&&handler.called.Contains("timeout=3000"));
        await client.Pick("手选","香港 1",ct);
        ok("loopback bearer and JSON selection",handler.ok&&handler.picked=="香港 1"&&!handler.called.Contains("fixture-only"));
        handler.code=504;ok("504 becomes failed measurement",await client.Delay("B",Optimizer.First,3000,ct)<0);
        handler.code=503;ok("503 becomes failed measurement",await client.Delay("B",Optimizer.First,3000,ct)<0);
        handler.code=401;bool rejected=false;try{await client.Delay("B",Optimizer.First,3000,ct);}catch(Offline){rejected=true;}
        ok("auth failure treated separately",rejected);
        var sc=new Score();sc.Add(40,false,Store.Now-1);sc.Add(50,false,Store.Now-1);sc.Add(-1,false,Store.Now-700000);
        ok("deduplicate and prune",sc.Data.Count==1&&sc.Last==40);
        sc.Add(90);sc.Add(-1);ok("success rate and jitter",sc.Success>66&&sc.Success<67&&sc.Jitter==50);
        for(int i=0;i<49;i++)sc.Add(91);
        ok("bounded history",sc.Data.Count==40);
        var z=new Case();
        z.stats.Scope=Policy.A;z.stats.Get("A").Add(90);z.stats.Scope=Policy.B;
        ok("separate Wi-Fi history",z.stats.Get("A").Last==0);
        z.api.Answer=(n,u)=>90;await z.Run();ok("healthy node one test only",z.api.Calls==1&&z.api.Picks.Count==0);
        z=new Case();z.api.Answer=(n,u)=>u==Optimizer.First?-1:180;await z.Run();ok("single blocked test site keeps selection",z.api.Calls==2&&z.api.Picks.Count==0);
        z=new Case();await z.Run();ok("hard failure tests one batch and verifies change",z.api.Picks.Count==1&&z.api.Calls==7&&z.api.Current!="N0"&&z.stats.Get("N0").Cooling);
        ok("one popup after verified switch and final read",z.notices.Count==1&&z.readsAtNotice==3&&z.notices[0].Result==ChangeResult.Verified);
        var notice=z.notices.Single();
        ok("popup has names, failure reason and final delay",notice.Origin=="N0"&&notice.Target==z.api.Current&&notice.Before<=0&&notice.After==120&&notice.Detail.Contains("两次")&&notice.Detail.Contains("120 ms"));
        ok("no live node names in audit",z.logs.Count==1&&!z.logs[0].Contains("N0")&&!z.logs[0].Contains(z.api.Current));
        ok("three minute cooldown",!z.opt.Ready(false)&&!z.opt.Ready(true));
        z.stats.State.NodeMoves[0]=Store.Now-90;ok("shortened cooldown for complete failure only",z.opt.Ready(true)&&!z.opt.Ready(false));
        z.stats.State.NodeMoves.AddRange(new long[]{Store.Now-1500,Store.Now-1000,Store.Now-90});
        ok("hourly node limit",!z.opt.Ready(true));
        z=new Case();z.api.Answer=(n,u)=>-1;await z.Run();
        ok("no candidate passes, tests at most nine",z.api.Calls==11&&z.api.Picks.Count==0);
        z=new Case();z.api.Answer=(n,u)=>n=="N0"?1600:1420;await z.Run();
        ok("no alert when only testing",z.notices.Count==0);
        ok("less than twenty percent improvement blocked",z.api.Picks.Count==0);
        z=new Case();z.api.Answer=(n,u)=>n=="N0"?1900:127;await z.Run();
        ok("sustained high latency and better node",z.api.Picks.Count==1);
        ok("degradation notice compares measured delays",z.notices.Count==1&&z.notices[0].Before==1900&&z.notices[0].After==127&&z.notices[0].Detail.Contains("1900 ms"));
        z=new Case();z.api.Answer=(n,u)=>n=="N0"||z.api.Picks.Count>0?-1:88;await z.Run();
        ok("failed verification only gives recovery notice",z.api.Current=="N0"&&z.notices.Count==1&&z.notices[0].Result==ChangeResult.Restored);
        z=new Case();z.api.FailRollback=true;z.api.Answer=(n,u)=>n=="N0"||z.api.Picks.Count>0?-1:88;await z.Run();
        ok("unconfirmed rollback gives separate warning",z.notices.Count==1&&z.notices[0].Result==ChangeResult.Unconfirmed);
        z=new Case();z.api.RollbackRace=true;await z.Run();ok("outside choice suppresses auto-success",z.notices.Count==0&&z.api.Current=="N12");
        z=new Case();z.opt.NotifyAuto=m=>{throw new Exception("mocked display failure");};
        string final=await z.Run();
        ok("presentation failure cannot undo a good switch",z.api.Current!="N0"&&z.api.Picks.Count==1&&final.Contains("成功"));
        z=new Case();z.options.Locked=true;await z.Run();z.options.Locked=false;z.options.Auto=false;await z.Run();
        z.options.Auto=true;z.api.Current="DIRECT";await z.Run();
        ok("locked, manual or direct mode never triggers tests",z.api.Calls==0);
        z=new Case();z.api.Next="N11";await z.Run(false,"N2");
        ok("external choice wins",z.api.Picks.Count==0&&z.api.Current=="N11");
        z=new Case();z.api.Answer=(n,u)=>z.api.Picks.Count==0?95:-1;await z.Run(false,"N2");
        ok("failed verification rolls back",z.api.Picks.SequenceEqual(new[]{"N2","N0"})&&z.stats.Get("N2").Cooling);
        z=new Case();z.api.RollbackRace=true;z.api.Answer=(n,u)=>z.api.Picks.Count==0?95:-1;await z.Run(false,"N3");
        ok("rollback respects user override",z.api.Picks.Count==1&&z.api.Current=="N12"&&z.stats.State.ManualUntil>Store.Now);
        z=new Case();z.api.Ignore=true;await z.Run(false,"N3");ok("no false success on ignored put",z.api.Current=="N0"&&z.stats.State.ManualUntil==0);
        z=new Case();z.api.FailPut=true;await z.Run(false,"N3");ok("lost PUT response safe rollback",z.api.Current=="N0"&&z.api.Picks.Count==2);
        z=new Case();await z.Run(false,"N4");int before=z.api.Calls;await z.Run();ok("manual protection",z.api.Calls==before&&z.stats.State.ManualUntil>Store.Now+1700);
        ok("no automatic alert on manual selection",z.notices.Count==0);
        z=new Case();z.api.Slow=true;var g=z.api.Get().Group;
        int good=await z.opt.Scan(g,g.Nodes.Take(6),ct);
        ok("parallel cap and scan never switches",good==5&&z.api.Max==3&&z.api.Picks.Count==0);
        using(var stop=new CancellationTokenSource()){
            stop.Cancel();bool cancelled=false;
            try{await z.opt.Scan(g,g.Nodes,stop.Token);}catch(OperationCanceledException){cancelled=true;}
            ok("pending scan cancellable",cancelled&&z.api.Calls==6);
        }
        Persistence(ok);
    }
    static void Persistence(Action<string,bool> ok){
        Store.Root=Store.FileAt(@"work\persistence-test");Store.Demo=false;
        Store.Init();
        var b=new Book{Scope="sample-network"};
        b.Ratings.Clear();b.Get("test-secret-node").Add(89);b.Get("test-secret-node").Add(-1);
        b.Get("timing-only").AddGpt(392);b.Get("unavailable").AddGpt(0);
        b.State.ManualUntil=Store.Now+45;
        b.Net(Policy.A,new Health{X=0},false);b.Flush(true);
        b.Get("test-secret-node").Add(99);b.Dirty=true;b.Flush(true);
        var copy=new Book{Scope=b.Scope};
        ok("GPT site-only timing and cooldown survive disk reload",copy.Get("timing-only").GptLast==392&&!copy.Get("unavailable").GptDue(false));
        ok("atomic statistics round trip",copy.Get("test-secret-node").Last==99&&copy.State.ManualUntil==b.State.ManualUntil&&!Store.Error);
        ok("isolated storage, no plaintext names",Store.Root.EndsWith(@"work\persistence-test",StringComparison.OrdinalIgnoreCase)&&!File.ReadAllText(Store.FileAt(@"data\nodes.json")).Contains("test-secret-node"));
        Store.Demo=true;
    }
}
