using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;

namespace OfficeWifi {
public partial class MonitorApp {
    readonly Control api=new Control();
    readonly Evidence clues=new Evidence();
    readonly Streams flows=new Streams();
    Optimizer smart;
    Snapshot snap;
    CancellationTokenSource job,siteSample;
    readonly OpenAiTraffic ai=new OpenAiTraffic();
    bool working,reading,autoJob,readingTraffic,trafficIdle;
    int generation,revision;
    long networkSince;
    double quietUntil,readAt,flowAt,tcpAt,flowTime,proxyAlarm,infoUntil;
    string offline="正在连接本机接口",progress="",info="";
    static int StatusTest(bool testCurrent){
        var lines=new List<string>();
        int code=0;
        string controllerProfile="";
        try{
            var n=Native.Read();
            lines.Add("Company network = "+n.Ready+" | Saved profiles = "+(n.Ready&&Native.HasProfiles(n.Adapter)));
        }catch{lines.Add("WLAN status unavailable");}
        try{
            var c=new Control();var ct=CancellationToken.None;
            var s=c.Read("",ct).GetAwaiter().GetResult();
            controllerProfile=s.Profile;
            lines.Add("Controller OK | mode = "+s.Mode+" | selectors = "+s.Groups.Count+
              " | candidates = "+(s.Group==null?0:s.Group.Nodes.Count)+" | leaf selected = "+(s.Group!=null&&s.Group.DirectChoice));
            var raw=c.Connections(ct).GetAwaiter().GetResult();
            var sample=new Streams().Read(raw,s.Current);
            lines.Add("Session API OK = "+raw.ContainsKey("connections")+" | current node in use = "+(sample.Count>0));
            if(testCurrent&&s.Group!=null&&s.Group.DirectChoice){
                int ms=c.Delay(s.Current,Optimizer.First,3000,ct).GetAwaiter().GetResult();
                var after=c.Read("",ct).GetAwaiter().GetResult();
                lines.Add("Single node probe (ms) = "+ms+" | selection unchanged = "+(s.Current==after.Current&&s.Key==after.Key));
                if(ms<=0)code=4;
            }
        }catch(Offline o){lines.Add(o.Message);code=2;}
        catch(Exception e){lines.Add("Controller unavailable ("+e.GetType().Name+")");code=3;}
        try{
            string key,unused,billed;
            var local=LocalProfile.Read(false,out key,out unused,out billed);
            var cached=Store.Load<QuotaCache>(@"data\quota.json");
            lines.Add("Local subscription = "+(local!=null)+" | Preserved cache = "+(cached.Key==key&&cached.Usage!=null)
                +" | Authorized profile = "+(DeviceConfig.Bound&&key==DeviceConfig.Current.ApprovedProfile));
            bool online=DeviceConfig.Bound&&Store.Load<Options>(@"config\settings.json").QuotaOnline;
            lines.Add("Meter profile matches = "+(controllerProfile==billed)+" | Smart online sync = "+online+
                " | Bill-based interval (min) = "+cached.Cadence(UsageInfo.Now)/60);
        }catch{lines.Add("Local subscription unavailable");}
        Directory.CreateDirectory(Store.FileAt("work"));
        File.WriteAllLines(Store.FileAt(@"work\status.txt"),lines,System.Text.Encoding.UTF8);
        return code;
    }
    void InitBrain(){
        smart=new Optimizer(api,book,opt);
        smart.Progress=x=>{progress=x;RenderProxy();};
        smart.Audit=Record;
        smart.NotifyAuto=OnNodeNotice;
        smart.Updated=s=>Apply(s,true);
        smart.Allowed=()=>!ended&&!busy&&!locked&&!editing&&last.Ready&&opt.Enabled&&Native.Active()&&
            sameLink()&&(!autoJob||(!paused&&opt.Auto&&!opt.Locked));
    }
    bool sameLink(){
        try{var s=Native.Read(last.Adapter);return s.Ready&&s.Name==last.Name&&s.Gateway==last.Gateway;}catch{return false;}
    }
    void StopJobs(){
        generation++;
        if(siteSample!=null)siteSample.Cancel();
        if(job!=null&&!smart.Committing)job.Cancel();
        clues.Clear();flows.Clear();proxyAlarm=0;flowTime=0;
        quietUntil=Math.Max(quietUntil,Clock.Now+15);
    }
    void NetworkChanged(string name){
        StopJobs();
        quotaMeter.Clear();ai.Clear();snap=null;networkSince=Store.Now;readAt=flowAt=0;infoUntil=0;
        offline="正在读取本机状态";revision++;
    }
    void Note(string text,int seconds=24){info=text;infoUntil=Clock.Now+seconds;}
    void Apply(Snapshot s,bool ours){
        bool different=snap==null||snap.Key!=s.Key||snap.Current!=s.Current;
        if(different){flows.Clear();clues.Clear();proxyAlarm=0;flowTime=0;}
        string next=s.Group==null?"":Store.Id(s.Key+"\n"+s.Current);
        if(next!=""&&book.State.LastNode!=next){
            if(!ours&&book.State.LastNode!=""){
                book.State.ManualUntil=Store.Now+1800;Record("检测到外部选择变化，节点保护 30 分钟");
                Note("FlClash 选择已变化，暂停自动换节点 30 分钟");
            }
            book.State.LastNode=next;book.Dirty=true;
        }
        snap=s;offline="";revision++;
        book.Scope=last.Name+"\n"+s.Key;
        if(s.Group==null)return;
        foreach(var n in s.Group.Nodes){
            Reading r;if(!s.Recent.TryGetValue(n,out r)||r.At<networkSince)continue;
            var rating=book.Get(n);
            if(r.At>rating.LastPassive){
                rating.Add(r.Ms,false,r.At);book.Dirty=true;
            }
        }
    }
    void Lost(Exception e){
        quotaMeter.Clear();ai.Clear();snap=null;offline=e is Offline?e.Message:"本机接口暂不可用";
        flows.Clear();clues.Clear();proxyAlarm=0;flowTime=0;
        readAt=Clock.Now+15;revision++;
    }
    async void ReadLocal(){
        if(working||reading||!opt.Enabled||!last.Ready||busy||ended||preview)return;
        reading=true;int token=generation;string id=opt.GroupId;
        try{
            var s=await Task.Run(()=>api.Read(id,CancellationToken.None));
            if(token!=generation||ended)return;
            Apply(s,false);readAt=Clock.Now+20;
        }catch(Exception e){if(token==generation&&!ended)Lost(e);}
        finally{reading=false;if(!ended)RenderProxy();}
    }
    // One loopback snapshot serves both the 1 s graph and the slower node checks.
    // The graph never supplies values to Wi-Fi or proxy decisions.
    // A background measurement never enters the switch/diagnostic job or resets the Wi-Fi timers.
    async void SampleGpt(string key,string node,int token){
        if(siteSample!=null||testing||p.Deadline>0||p.ArmedUntil>Clock.Now||!book.Get(node).GptDue(false))return;
        siteSample=new CancellationTokenSource();
        try{
            Func<bool> valid=()=>generation==token&&!ended&&LeafReady&&snap.Key==key&&snap.Current==node&&
                !trafficIdle&&!paused&&!locked&&!working&&!busy&&!editing&&opt.Auto&&!opt.Locked;
            await smart.MeasureGpt(snap.Group,new[]{node},1,false,siteSample.Token,valid);
            if(valid()){revision++;RenderProxy();}
        }catch(OperationCanceledException){}
        catch(Exception){ /* Optional timing must not invalidate controller or network health. */ }
        finally{siteSample.Dispose();siteSample=null;}
    }
    async void ReadConnections(bool display,bool inspectNode){
        if(readingTraffic||preview||ended||!opt.Enabled||snap==null)return;
        readingTraffic=true;int token=generation;string key=snap.Key,node=snap.Current;
        try{
            var raw=await Task.Run(()=>api.Connections(CancellationToken.None));
            if(token!=generation||ended||!opt.Enabled||!last.Ready||snap==null||locked||busy||trafficIdle)return;
            double now=Clock.Now;
            if((opt.QuotaAlerts||SyncAllowed)&&!planBusy&&snap.Key==key){
                try{quotaMeter.Read(raw,DateTimeOffset.UtcNow,snap,plan.Profile,Usage);}
                catch{quotaMeter.Clear();}
            }
            if(display&&window.IsVisible){
                try{ai.Read(raw,now,DateTimeOffset.UtcNow);}
                catch(Offline){ai.Clear();}
                if(aiView)RenderTraffic();
            }
            if(!inspectNode||working||paused||editing||!LeafReady||!opt.Auto||opt.Locked||snap.Key!=key||snap.Current!=node)return;
            var f=flows.Read(raw,node);
            if(flowTime>0&&now-flowTime<12&&now>flowTime){
                var sc=book.Get(node);double kb=f.Rx*.008/(now-flowTime);
                if(sc.ObserveTransfer(kb,Store.Now))book.Dirty=true;
                if(clues.Proxy(f)||Evidence.SlowHistory(sc,f))proxyAlarm=now+7;
                if(f.GptActive){
                    smart.ObserveGptUse();
                    if(now>=proxyAlarm&&now>=quietUntil)SampleGpt(key,node,token);
                }
            }
            flowTime=now;flowAt=now+5;
        }catch(Exception e){
            if(token==generation&&!ended){
                ai.Clear();
                if(!working)Lost(e);
            }
        }finally{readingTraffic=false;}
    }
    bool LeafReady{get{return opt.Enabled&&snap!=null&&snap.Group!=null&&snap.Group.DirectChoice;}}
    void Pulse(double now,bool active,bool ready){
        if(!ready||!active||paused||editing||locked){
            if(working&&autoJob&&!smart.Committing&&job!=null&&!job.IsCancellationRequested)StopJobs();
            clues.Clear();flows.Clear();flowTime=0;proxyAlarm=0;
        }
        trafficIdle=!active||locked;
        bool display=window.IsVisible&&ready&&!trafficIdle&&!busy&&opt.Enabled;
        if(!display||snap==null)ai.Clear();
        if(!ready||trafficIdle||busy)return;
        bool refresh=opt.Enabled&&!working&&!editing&&now>=readAt;
        if(refresh)ReadLocal();
        bool inspect=!working&&!paused&&!editing&&LeafReady&&opt.Auto&&!opt.Locked&&now>=flowAt;
        if(snap!=null&&(display||inspect))ReadConnections(display,inspect);
        if(working||editing)return;
        if(!paused&&LeafReady&&book.State.ManualUntil>0&&book.State.ManualUntil<=Store.Now){book.State.ManualUntil=0;book.Dirty=true;revision++;}
        if(paused||testing||p.Deadline>0||p.ArmedUntil>now||now<quietUntil)return;
        bool mayWifi=p.RequireFault&&valid&&p.Remaining(now)<=0;
        bool mayNode=LeafReady&&smart.Ready(true);
        if(!mayWifi&&!mayNode)return;
        bool symptom=clues.Traffic(rx,tx);
        if(now>=tcpAt){
            tcpAt=now+5;
            symptom=clues.ObserveTcp()||symptom;
        }
        bool proxy=now<proxyAlarm;
        if((proxy&&mayNode)||((symptom||proxy)&&p.Low>=5&&rx+tx<p.Limit)){
            RunJob("auto",null,proxy);
        }
    }
    async void RunJob(string kind,string choice=null,bool proxy=false){
        bool automatic=kind=="auto",all=kind=="all",scan=all||kind=="quick";
        if(ended||preview||busy||working||editing||locked||!last.Ready||smart.Committing)return;
        if(!automatic&&(testing||p.Deadline>0||snap==null||snap.Group==null||!opt.Enabled))return;
        if(automatic&&paused)return;
        if(siteSample!=null)siteSample.Cancel();
        var start=snap;var link=last;
        int token=++generation;
        working=true;autoJob=automatic;job=new CancellationTokenSource();var ct=job.Token;
        progress=automatic?"检查外网连接":"读取策略组";infoUntil=0;
        Reset();Render();
        bool wifiIssue=false,switchedNode=false;
        try{
            if(automatic){
                var h=await Task.Run(()=>Health.Test(link.Gateway));
                ct.ThrowIfCancellationRequested();
                if(locked||paused||!Native.Active()||!sameLink())return;
                health=h;lastProbe=Clock.Now;book.Net(link.Name,h,false);
                if(h.Failing){
                    wifiIssue=p.RequireFault&&valid&&p.Remaining(Clock.Now)<=0;
                    Record("双站 TCP 均异常，保留节点，观察 Wi-Fi");return;
                }
                if(!LeafReady||!smart.Ready(true)){Note("外网握手正常，保留当前连接");return;}
                if(!proxy&&rx+tx>=p.Limit){Note("流量已恢复");return;}
            }
            var fresh=await Task.Run(()=>api.Read(opt.GroupId,ct));
            ct.ThrowIfCancellationRequested();
            Apply(fresh,false);
            if(start==null||fresh.Group==null||fresh.Key!=start.Key||fresh.Current!=start.Current||
                !fresh.Group.Nodes.SequenceEqual(start.Group.Nodes)){
                Note("策略组或选择已变化，操作取消");return;
            }
            if(kind=="gpt"){
                if(!fresh.Group.Nodes.Contains(choice)){Note("该节点已不在当前策略组");return;}
                progress="测量 ChatGPT 响应时间";RenderProxy();
                int tried=await smart.MeasureGpt(fresh.Group,new[]{choice},1,true,ct);
                var result=book.Get(choice);
                Note(tried==0?"一分钟内已测试，保留上次结果":
                    result.GptData.Count==0||result.LastGptAttempt>result.GptData.Last().At?"未获得有效的 ChatGPT 响应时间，评分不变":
                    "ChatGPT · "+Clean(choice)+"  "+GptText(result),35);
            }else if(scan){
                var g=fresh.Group;
                var nodes=all?g.Nodes.ToArray():new[]{g.Now}.Concat(smart.Rank(g)).Where(x=>g.Nodes.Contains(x)).Distinct().Take(4).ToArray();
                int ok=await smart.Scan(g,nodes,ct);
                progress="测量 ChatGPT 响应时间";RenderProxy();
                var top=new[]{g.Now}.Concat(smart.Rank(g)).Where(n=>nodes.Contains(n)&&book.Get(n).Last>0).Distinct().Take(4);
                int count=await smart.MeasureGpt(g,top,4,true,ct);
                Note("通用测速 "+ok+" / "+nodes.Length+" 可用，ChatGPT 新测 "+count+" 个，未切换",45);
                Record("手动测速 · 可用 "+ok+" / "+nodes.Length);
            }else{
                string result=await smart.Optimize(fresh,automatic,choice,ct);
                switchedNode=automatic&&result=="切换成功，已验证";
                Note(result,35);
                if(automatic&&!result.Contains("切换成功")&&!result.Contains("还原"))Record("双站 TCP 可达 · "+result);
            }
        }catch(OperationCanceledException){if(ct.IsCancellationRequested)Note("操作已取消");else Note("本机接口超时，稍后重试");}
        catch(Exception e){if(token==generation&&!ended){Lost(e);Note(offline);}}
        finally{
            working=false;autoJob=false;progress="";
            job.Dispose();job=null;flows.Clear();clues.Clear();flowTime=0;proxyAlarm=0;
            quietUntil=Clock.Now+(automatic?(switchedNode?61:180):45);readAt=Clock.Now+3;flowAt=Clock.Now+5;
            if(!ended){
                if(wifiIssue&&token==generation&&!paused&&sameLink()&&rx+tx<p.Limit){
                    p.Arm(Clock.Now);p.LastTest=Clock.Now;p.Probe(Clock.Now,health);
                }
                book.Flush(true);revision++;Render();
            }
        }
    }
}
}
