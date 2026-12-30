using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net;

namespace OfficeWifi {
public class Evidence {
    int stalled,flat,syn;
    long failed=-1;
    public void Clear(){stalled=flat=syn=0;failed=-1;}
    public bool Traffic(double rx,double tx){
        flat=tx>=12&&rx<=1?flat+1:0;
        return flat>=10;
    }
    public bool Tcp(int waiting,long failures){
        bool fault=failed>=0&&failures-failed>=4;failed=failures;
        syn=waiting>=5||fault?syn+1:0;
        return syn>=2;
    }
    public bool ObserveTcp(){
        try{
            var stats=IPGlobalProperties.GetIPGlobalProperties();
            var n=stats.GetActiveTcpConnections().Count(x=>x.State==TcpState.SynSent&&!IPAddress.IsLoopback(x.RemoteEndPoint.Address));
            return Tcp(n,stats.GetTcpIPv4Statistics().FailedConnectionAttempts);
        }catch{return false;}
    }
    public static bool SlowHistory(Score score,Flow flow){
        if(flow.Count==0||flow.Tx<600||score.Data.Count<2)return false;
        var last=score.Data.Last();var prev=score.Data[score.Data.Count-2];
        long now=Store.Now;
        return !last.Own&&!prev.Own&&last.At>=now-90&&prev.At>=now-660&&last.At-prev.At>=5
            &&(last.Ms<=0||last.Ms>=1500)&&(prev.Ms<=0||prev.Ms>=1500);
    }
    public bool Proxy(Flow f){stalled=f.Stalled?stalled+1:0;return stalled>=2;}
}
// Live node names are for the local popup only. Audit records use Tag() instead.
public enum ChangeResult { Verified, Restored, Unconfirmed }
public sealed class NodeNotice {
    public readonly ChangeResult Result;
    public readonly string Origin,Target;
    public readonly int Before,After;
    public NodeNotice(ChangeResult result,string origin,string target,int before,int after=0){
        Result=result;Origin=origin;Target=target;Before=before;After=after;
    }
    public string Title {get{
        switch(Result){
            case ChangeResult.Verified:return "已自动切换节点";
            case ChangeResult.Restored:return "已回退到原节点";
            default:return "节点状态待确认";
        }
    }}
    public string Detail {get{
        switch(Result){
            case ChangeResult.Verified:
                return (Before>0?"原节点延迟过高（"+Before+" ms）":"原节点连续两次检测失败")+"  ·  新节点 "+After+" ms";
            case ChangeResult.Restored:return "新节点未通过验证，已确认恢复原选择";
            default:return "未能确认最终选择，请打开 FlClash 核对";
        }
    }}
}
public partial class Optimizer {
    public const string First="https://www.gstatic.com/generate_204";
    public const string Second="https://cp.cloudflare.com/generate_204";
    readonly IControl api;readonly Book book;readonly Options opt;
    public Func<bool> Allowed=()=>true;
    public Action<string> Progress=s=>{};
    public Action<string> Audit=s=>{};
    public Action<NodeNotice> NotifyAuto=n=>{};
    void Publish(NodeNotice notice){
        // A failed display must never trigger a rollback or affect the controller.
        try{NotifyAuto(notice);}catch{}
    }
    public Action<Snapshot> Updated=s=>{};
    public bool Committing;
    void OtherSelection(Snapshot s){
        book.State.ManualUntil=Store.Now+1800;book.Dirty=true;Updated(s);
        Audit("选择已变化，停止接管并保护 30 分钟");
    }
    public Optimizer(IControl ctrl,Book stats,Options options){api=ctrl;book=stats;opt=options;}
    public static string Tag(string name){return "#"+Store.Id(name).Substring(0,6);}
    public IEnumerable<string> Rank(Group g){
        return g.Nodes.Select(n=>new {Name=n,S=book.Get(n)}).OrderByDescending(x=>x.S.Sort).ThenBy(x=>x.S.Last>0?x.S.Last:99999).Select(x=>x.Name);
    }
    public bool Ready(bool strict){
        var s=book.State;long now=Store.Now;
        s.NodeMoves.RemoveAll(t=>t<=now-3600||t>now+60);
        if(!opt.Enabled||!opt.Auto||opt.Locked||s.ManualUntil>now||s.NodeMoves.Count>=4)return false;
        return now>=s.NodeUntil||strict&&s.NodeMoves.Count>0&&now-s.NodeMoves.Last()>60;
    }
    async Task<int> Test(string name,string url,CancellationToken ct){
        ct.ThrowIfCancellationRequested();
        var ms=await api.Delay(name,url,opt.Timeout,ct);
        ct.ThrowIfCancellationRequested();
        book.Get(name).Add(ms);book.Dirty=true;return ms;
    }
    public async Task<int> Scan(Group g,IEnumerable<string> choices,CancellationToken ct){
        var a=choices.Where(x=>g.Nodes.Contains(x)).Distinct().ToArray();int ok=0;
        for(int i=0;i<a.Length;i+=opt.Concurrent){
            ct.ThrowIfCancellationRequested();
            Progress("测速 "+Math.Min(a.Length,i+opt.Concurrent)+" / "+a.Length);
            var batch=a.Skip(i).Take(opt.Concurrent).ToArray();
            var responses=await Task.WhenAll(batch.Select(x=>api.Delay(x,First,opt.Timeout,ct)));
            ct.ThrowIfCancellationRequested();
            // Callbacks can finish on different threads. Commit one complete batch on the caller's context.
            for(int j=0;j<batch.Length;j++)book.Get(batch[j]).Add(responses[j]);
            book.Dirty=true;
            ok+=responses.Count(x=>x>0);
            if(i+opt.Concurrent<a.Length)await Task.Delay(300,ct);
        }
        return ok;
    }
    static bool Same(Snapshot a,Snapshot b,string current){
        return a!=null&&b!=null&&a.Group!=null&&b.Group!=null&&a.Key==b.Key&&b.Current==current&&a.Group.Nodes.SequenceEqual(b.Group.Nodes);
    }
    public async Task<string> Optimize(Snapshot start,bool auto,string chosen,CancellationToken ct){
        if(start==null||start.Group==null)return "请先选择策略组";
        Group g=start.Group;string origin=g.Now;
        if(!g.DirectChoice&&chosen==null)return "当前为策略组或直连，保持原选择";
        if(auto&&(!Ready(true)||!Allowed()))return "自动优选已暂停或冷却";
        if(!Snapshot.ValidName(origin))return "当前选择无法安全回切";
        if(chosen!=null&&(chosen==origin||!g.Nodes.Contains(chosen)))return "已是当前节点或不可选";
        bool hard=false;int reference=0;
        if(auto){
            Progress("验证当前节点 1 / 2");
            int a=await Test(origin,First,ct);
            if(a>0&&a<1500)return "节点响应正常";
            await Task.Delay(550,ct);
            Progress("验证当前节点 2 / 2");
            int b=await Test(origin,Second,ct);
            if(b>0&&b<1500)return "另一站响应正常，保留当前";
            hard=a<=0&&b<=0;
            reference=a>0&&b>0?Math.Min(a,b):Math.Max(a,b);
            if(!Allowed()||!Ready(hard))return "自动切换处于冷却期";
        }
        string winner=chosen;
        if(chosen!=null){
            Progress("验证指定节点");
            if(await Test(chosen,First,ct)<0&&await Test(chosen,Second,ct)<0)return "指定节点未通过验证";
        }else{
            int siteBudget=auto&&!RecentGptUse?0:3;
            var pool=Candidates(g).Take(9).ToList();
            for(int offset=0;offset<pool.Count&&winner==null;offset+=3){
                var wave=pool.Skip(offset).Take(3).ToArray();
                await Scan(g,wave,ct);
                var good=wave.Where(n=>book.Get(n).Last>0&&(!auto||hard||book.Get(n).Last<=reference*.8)).ToArray();
                if(siteBudget>0&&good.Length>0){
                    Progress("比较 ChatGPT 响应时间");
                    siteBudget-=await MeasureGpt(g,good,siteBudget,!auto,ct);
                }
                foreach(var candidate in good.OrderByDescending(n=>book.Get(n).Sort).ThenBy(n=>book.Get(n).Last)){
                    Progress("复核备用节点");
                    int second=await Test(candidate,Second,ct);
                    if(second<=0||auto&&!hard&&second>reference*.8)continue;
                    if(auto&&!hard&&book.Get(candidate).Value<book.Get(origin).Value+5)continue;
                    winner=candidate;break;
                }
            }
        }
        if(winner==null)return "没有确认更好的节点，保持原选择";
        var fresh=await api.Read(opt.GroupId,ct);
        if(!Same(start,fresh,origin))return "选择已变化，取消切换";
        if(!Allowed()||auto&&!Ready(hard))return "切换条件已变化";
        ct.ThrowIfCancellationRequested();
        Progress("切换并验证");
        Committing=true;
        var no=CancellationToken.None;
        try{
            book.State.NodeUntil=Store.Now+opt.NodeCooldown;
            if(auto)book.State.NodeMoves.Add(Store.Now);
            book.Dirty=true;book.Flush(true);
            await api.Pick(g.Name,winner,no);
            var after=await api.Read(opt.GroupId,no);
            if(!Same(start,after,winner)){
                if(Same(start,after,origin)){Updated(after);return "切换未生效";}
                OtherSelection(after);return "选择有变化，停止接管";
            }
            int ms=await Test(winner,First,no);
            if(ms<0)ms=await Test(winner,Second,no);
            var end=await api.Read(opt.GroupId,no);
            if(!Same(start,end,winner)){OtherSelection(end);return "检测到其他选择，已停止接管";}
            if(ms>0){
                if(hard)book.Get(origin).Hold=Store.Now+900;
                if(!auto)book.State.ManualUntil=Store.Now+1800;
                book.State.LastNode=Store.Id(end.Key+"\n"+winner);
                book.Dirty=true;book.Flush(true);
                Updated(end);
                Audit((auto?(hard?"故障转移":"性能改善"):"手动切换")+" · "+Tag(origin)+" → "+Tag(winner)+" · "+ms+" ms");
                if(auto)Publish(new NodeNotice(ChangeResult.Verified,origin,winner,reference,ms));
                return auto?"切换成功，已验证":"已切换，手动保护 30 分钟";
            }
        }catch(Exception){ /* Read back even after a lost PUT response. */ }
        finally{Committing=false;}
        Committing=true;
        try{
            var now=await api.Read(opt.GroupId,no);
            if(!Same(start,now,winner)){if(Same(start,now,origin)){Updated(now);return "未改变原选择";}OtherSelection(now);return "选择已变化，停止回切";}
            await api.Pick(g.Name,origin,no);
            var back=await api.Read(opt.GroupId,no);
            Updated(back);
            if(Same(start,back,origin)){
                book.Get(winner).Hold=Store.Now+900;book.Dirty=true;
                Audit("切换验证失败，已还原 "+Tag(origin));
                if(auto)Publish(new NodeNotice(ChangeResult.Restored,origin,winner,reference));
                return "验证失败，已还原原选择";
            }
        }catch{}
        finally{Committing=false;}
        Audit("节点切换未确认，请检查 FlClash");
        if(auto)Publish(new NodeNotice(ChangeResult.Unconfirmed,origin,winner,reference));
        return "无法确认回切，请检查 FlClash";
    }
}
}
