using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace OfficeWifi {
public partial class MonitorApp {
    TextBlock nodeName,nodeLine,smallName,smallMs,panelTitle,panelDesc,panelStatus;
    Button mainManage,mainNext,miniManage,onOff,autoBtn,lockBtn,testBtn,allBtn,changeBtn,groupBtn,refreshBtn,stopBtn;
    StackPanel rows;
    ScrollViewer scroll;
    Window nodeDialog;
    int rendered=-1;
    bool lastUsable;
    static string Clean(string s){
        string v=Regex.Replace(s??"", @"(?:\uD83C[\uDDE6-\uDDFF]){2}|[\u0000-\u001f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufe0f]","").Trim();
        return v==""?"未命名":v;
    }
    static string DelayText(Score sc){return sc==null||sc.Last==0?"待测":sc.Last<0?"超时":sc.Last+" ms";}
    static string GptText(Score sc){
        if(sc.GptLast==0)return sc.LastGptAttempt>Store.Now-Score.Window?"无结果":"待测";
        return sc.GptLast<0?"未连通":sc.GptLast+" ms";
    }
    static string GptTip(Score sc){
        string last=sc.GptLast==0?"暂无有效样本":"最近一次计分  "+new DateTime(sc.GptData.Last().At*TimeSpan.TicksPerSecond,DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss");
        if(sc.GptLast!=0&&sc.LastGptAttempt>sc.GptData.Last().At)last+="（保留上次结果）";
        return "点击单测 chatgpt.com，不切换节点\n"+last+"  ·  同一节点 60 秒内复用结果";
    }
    void BuildNodeStrip(Canvas a,bool small){
        if(small){
            At(a,Symbol("pulse",Lilac,16),17,152);
            smallName=Label(a,40,150,136,"FlClash",13,Text,true);
            smallMs=Label(a,175,151,63,"",12,Lilac,true);smallMs.TextAlignment=TextAlignment.Right;
            miniManage=ActionButton(a,245,144,64,30,"","节点  ›","节点管理",NodesPanel,"#312F4D",Lilac,12);
            Box(a,16,182,292,1,0,Line);
        }else{
            var card=Box(a,26,515,700,76,14,"#1E293F","#35415C");
            card.Background=Fade("#242F48","#20293D",28);
            At(a,Symbol("pulse",Lilac,17),44,534);
            Label(a,68,531,77,"FlClash",15,Lilac,true);
            nodeName=Label(a,142,531,317,"",15,Text,true);
            nodeLine=Label(a,45,557,415,"",12,Dim);
            mainManage=ActionButton(a,475,534,105,38,"","节点管理","查看节点评分与设置",NodesPanel,"#303E56",Text,13);
            mainNext=ActionButton(a,590,534,116,38,"swap","换节点","测速后切换至可用的备用节点",()=>AskProxy(null),"#38365D","#D8CEFF",13,15);
        }
    }
    bool ProxyAvailable{get{return last.Ready&&opt.Enabled&&snap!=null&&snap.Group!=null;}}
    bool CanNode{get{return ProxyAvailable&&!busy&&!editing&&!working&&!testing&&!locked&&p.Deadline==0;}}
    string ModeText(){
        if(!opt.Enabled)return "联动已关闭";
        if(!last.Ready)return "等待指定 Wi-Fi";
        if(snap==null)return offline;
        if(snap.Mode=="direct")return "直连模式";
        if(snap.Group==null)return snap.Groups.Count==0?"无可用策略组":"请选择策略组";
        if(working)return progress;
        if(paused)return "已暂停";
        if(!opt.Auto)return "仅手动";
        if(opt.Locked)return "已锁定";
        if(!LeafReady)return "由 FlClash 管理";
        if(book.State.ManualUntil>Store.Now)return "手动保护 "+Dur(book.State.ManualUntil-Store.Now);
        if(book.State.NodeMoves.Count>=4&&book.State.NodeMoves.First()>Store.Now-3600)return "已达切换上限";
        if(book.State.NodeUntil>Store.Now)return "冷却 "+Dur(book.State.NodeUntil-Store.Now);
        return "按需优选";
    }
    void RenderProxy(){
        if(nodeName==null||smallName==null)return;
        var g=ProxyAvailable?snap.Group:null;
        string modeTitle=ModeText();
        string cur=g==null?modeTitle:Clean(g.Now);
        var rating=LeafReady?book.Get(g.Now):null;
        string delay=DelayText(rating);
        string line=working?progress:Clock.Now<infoUntil?info:g!=null?
            modeTitle+(rating!=null?"   ·   通用 "+delay+"   ·   GPT "+GptText(rating)+(rating.Value>=0?"   ·   "+rating.Value+" 分":""):"   ·   "+g.Nodes.Count+" 个节点"):
            !opt.Enabled?"在节点管理中开启联动":!last.Ready?"仅在两个指定的网络上启用":snap==null?"工具  ›  常规  ›  入站  ›  外部控制器":"在节点管理中检查策略组";
        nodeName.Text=cur;nodeLine.Text=line;
        smallName.Text=cur;smallMs.Text=working?"检测中":rating==null?"":delay;
        smallMs.Foreground=C(rating!=null&&rating.Last<0?Amber:Lilac);
        miniManage.ToolTip="FlClash · "+cur+"\n"+line;
        mainNext.IsEnabled=CanNode&&LeafReady&&g.Nodes.Count>1;
        mainManage.IsEnabled=miniManage.IsEnabled=!busy&&!editing;
        if(nodeDialog==null)return;
        panelTitle.Text=cur;
        panelDesc.Text=g==null?(snap==null?"仅连接本机 127.0.0.1 控制端口":"请选择手动策略组"):
            Clean(g.Name)+"  ·  "+g.Nodes.Count+" 个节点   /   "+last.Name+"   ·   "+modeTitle;
        panelStatus.Text=working?progress:Clock.Now<infoUntil?info:!ProxyAvailable?"开启后自动识别，无需填写密钥":"点击 GPT 耗时可单独测速，不会切换节点";
        bool free=!working&&!busy&&!editing&&!testing&&!locked&&p.Deadline==0;
        testBtn.IsEnabled=allBtn.IsEnabled=CanNode;
        changeBtn.IsEnabled=CanNode&&LeafReady&&g.Nodes.Count>1;
        stopBtn.Visibility=working?Visibility.Visible:Visibility.Collapsed;
        stopBtn.IsEnabled=working&&!smart.Committing;
        refreshBtn.Visibility=working?Visibility.Collapsed:Visibility.Visible;
        refreshBtn.IsEnabled=free&&!reading&&opt.Enabled&&last.Ready;
        onOff.IsEnabled=free;
        groupBtn.IsEnabled=free&&opt.Enabled&&snap!=null&&snap.Groups.Count>0&&snap.Mode!="direct";
        autoBtn.IsEnabled=lockBtn.IsEnabled=free&&opt.Enabled;
        if(rendered==revision&&lastUsable==CanNode)return;
        rendered=revision;lastUsable=CanNode;
        Content(onOff,"",opt.Enabled?"联动已开":"联动已关",opt.Enabled?Mint:Dim,13);
        Content(autoBtn,"",opt.Auto?"按需自动":"仅手动",opt.Auto?Mint:Dim,13);
        Content(lockBtn,"pin",opt.Locked?"解锁节点":book.State.ManualUntil>Store.Now?"解除保护":"锁定节点",opt.Locked?Amber:Text,13,14);
        ShowRanks(g);
    }
    void AskProxy(string choice){
        if(!CanNode)return;
        var before=snap;
        if(choice==null&&!LeafReady)return;
        var page=new Canvas();var d=PanelWindow("确认更换节点",page,442,215);
        if(nodeDialog!=null)d.Owner=nodeDialog;
        Label(page,25,65,392,choice==null?"按评分分批测试备用节点，选出可用节点后切换。":"切换到  "+Clean(choice),14,Text,true);
        Label(page,25,95,392,"保留现有连接。手动切换成功后，30 分钟内不会自动换节点。",13,Dim);
        ActionButton(page,199,150,94,40,"","取消","取消",()=>d.Close());
        ActionButton(page,302,150,114,40,"swap","确认切换","切换",()=>d.DialogResult=true,Mint,Dark,13);
        if(d.ShowDialog()!=true||!CanNode)return;
        if(snap.Key!=before.Key||snap.Current!=before.Current){Note("策略组已变化，请重新确认");return;}
        RunJob("switch",choice);
    }
    void ShowRanks(Group g){
        double at=scroll.VerticalOffset;rows.Children.Clear();
        if(g==null){
            var infoPage=new Canvas{Width=644,Height=262};
            At(infoPage,Symbol("pulse",Lilac,30),17,36);
            Label(infoPage,61,38,552,ModeText(),18,Text,true);
            string[] tips=!opt.Enabled?new[]{"点击上方「联动已关」即可开启。","关闭期间不会读取 FlClash，也不会自动换节点。"}:
                !last.Ready?new[]{"连接已指定的任一 Wi-Fi 后自动启用。","其他网络下不会测速或切换节点。"}:
                snap==null?new[]{"1    打开 FlClash → 工具，在「设置」分区进入「常规」，找到「入站」。","2    在「局域网代理」下方开启「外部控制器」，保留自动生成的密钥。","3    无需开启局域网代理。回到这里点「刷新」，或等待自动连接。"}:
                new[]{"在 FlClash 使用规则或全局模式，再点上方「策略组」选择一组。","只管理可手动选择且包含独立节点的组，保留自动组与直连选择。"};
            for(int i=0;i<tips.Length;i++)Label(infoPage,62,94+i*36,565,tips[i],14,Dim);
            rows.Children.Add(infoPage);return;
        }
        var names=smart.Rank(g).OrderByDescending(n=>n==g.Now);
        foreach(string n in names){
            string captured=n;var sc=book.Get(n);bool current=n==g.Now;
            var row=new Canvas{Width=645,Height=45};
            if(current)Box(row,0,1,642,42,8,"#193941");
            else Box(row,6,44,634,1,0,Line);
            var txt=Label(row,12,12,165,Clean(n),13,current?Mint:Text,current);
            txt.IsHitTestVisible=true;
            txt.ToolTip=Clean(n)+"\n"+sc.FreshCount+" 次通用测试参与评分，24 小时内 "+sc.Data.Count+" 次记录"+(sc.Data.Count==0?"":"   ·   "+new DateTime(sc.Data.Last().At*TimeSpan.TicksPerSecond,DateTimeKind.Utc).ToLocalTime().ToString("MM-dd HH:mm"));
            Label(row,185,12,46,sc.Value<0?"—":sc.Value.ToString(),13,sc.Value>=75?Mint:Dim,true);
            var site=ActionButton(row,233,7,88,30,"",GptText(sc),GptTip(sc),()=>RunJob("gpt",captured),
                current?"#244951":"#302F4B",sc.GptLast<0||sc.GptLast>=GptSpeed.Slow?Amber:current?Mint:Lilac,12);
            site.IsEnabled=CanNode;
            Label(row,338,12,76,DelayText(sc),13,sc.Last<0?Amber:Text);
            Label(row,417,12,60,sc.FreshCount==0?"—":sc.Success.ToString("0")+"%",13,Dim);
            Label(row,484,12,69,sc.Jitter<0?"—":sc.Jitter+" ms",13,Dim);
            if(current)Label(row,568,12,63,"使用中",13,Mint,true);
            else{
                var b=ActionButton(row,554,7,79,30,"",sc.Cooling?"冷却中":"切换","验证并切换到 "+Clean(n),()=>AskProxy(captured),ButtonFill,sc.Cooling?Amber:Lilac,12);
                b.IsEnabled=CanNode;
            }
            rows.Children.Add(row);
        }
        scroll.ScrollToVerticalOffset(at);
    }
void StoreModes(){
        SaveConfig();book.Dirty=true;book.Flush(true);revision++;infoUntil=0;RenderProxy();
    }
    void ChooseGroup(){
        if(snap==null||working)return;
        var menu=new ContextMenu{FontFamily=Font,FontSize=14,PlacementTarget=groupBtn};
        foreach(var candidate in snap.Groups){
            var x=candidate;
            var item=new MenuItem{Header=Clean(x.Name)+"   ("+x.Nodes.Count+")",IsChecked=x==snap.Group};
            item.Click+=(a,b)=>{
                if(snap==null||working||!snap.Groups.Contains(x))return;
                StopJobs();opt.GroupId=Store.Id(x.Name);snap.Group=x;
                Apply(snap,true);StoreModes();readAt=0;
            };
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void NodesPanel(){
        if(editing||busy||ended)return;
        if(nodeDialog!=null){nodeDialog.Activate();return;}
        var page=new Canvas();
        nodeDialog=PanelWindow("节点管理",page,720,602);
        Label(page,130,29,140,"FlClash",13,Lilac,true);
        onOff=ActionButton(page,270,19,88,34,"","","开启或关闭本机接口联动",()=>{
            StopJobs();ai.Clear();opt.Enabled=!opt.Enabled;snap=null;offline="正在连接本机接口";readAt=0;StoreModes();ResetPlanRead();
            if(opt.Enabled)ReadLocal();
        });
        autoBtn=ActionButton(page,367,19,93,34,"","","切换按需自动与仅手动",()=>{opt.Auto=!opt.Auto;StopJobs();StoreModes();});
        lockBtn=ActionButton(page,469,19,103,34,"","","锁定仅限制助手自动切换",()=>{
            if(opt.Locked||book.State.ManualUntil>Store.Now){opt.Locked=false;book.State.ManualUntil=0;}
            else opt.Locked=true;
            StopJobs();StoreModes();
        });
        groupBtn=ActionButton(page,581,19,78,34,"","策略组","选择由助手管理的组",ChooseGroup,ButtonFill,Text,13);
        Box(page,25,73,670,89,14,"#212C43","#36435E");
        At(page,Symbol("pulse",Lilac,22),44,92);
        panelTitle=Label(page,78,90,390,"",17,Text,true);
        panelDesc=Label(page,45,124,413,"",13,Dim);
        testBtn=ActionButton(page,471,99,98,37,"","快速测延迟","测当前和评分靠前的节点，最多四个",()=>RunJob("quick"),"#34425B",Text,13);
        changeBtn=ActionButton(page,578,99,99,37,"swap","换节点","验证备用节点并切换",()=>AskProxy(null),Mint,Dark,13,15);
        Label(page,37,183,161,"节点",12,Grey,true);
        Label(page,210,183,44,"评分",12,Grey,true);
        Label(page,258,183,88,"GPT 耗时",12,Lilac,true).TextAlignment=TextAlignment.Center;
        Label(page,363,183,76,"通用延迟",12,Grey,true);
        Label(page,442,183,60,"成功率",12,Grey,true);
        Label(page,509,183,62,"抖动",12,Grey,true);
        Label(page,593,183,70,"操作",12,Grey,true);
        Box(page,25,211,670,1,0,Line);
        rows=new StackPanel{HorizontalAlignment=HorizontalAlignment.Left};
        scroll=At(page,new ScrollViewer{Content=rows,Width=670,Height=278,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},25,218);
        Skin(scroll);
        Box(page,25,502,670,1,0,Line);
        panelStatus=Label(page,26,517,458,"",13,Lilac,true);
        Label(page,26,544,445,"ChatGPT 网站响应占 60%，通用表现占 40%。未测时沿用通用评分。",12,Dim);
        Label(page,26,565,440,"仅近 1 小时参与评分。批量测速最多选 4 个节点访问 ChatGPT。",12,Grey);
        refreshBtn=ActionButton(page,487,532,86,36,"","刷新","仅读取本机状态",()=>{infoUntil=0;ReadLocal();},ButtonFill,Text,13);
        stopBtn=ActionButton(page,487,532,86,36,"","停止","取消本次检测",StopJobs,ButtonFill,Amber,13);
        allBtn=ActionButton(page,582,532,112,36,"pulse","测全部","通用测速覆盖全组，ChatGPT 只测当前及靠前节点，最多四个",()=>RunJob("all"),"#363359",Lilac,13,15);
        rendered=-1;RenderProxy();
        try{
            if(preview)ImageOf(page,snap==null?"guide":"nodes");
            else{ReadLocal();nodeDialog.ShowDialog();}
        }finally{nodeDialog=null;rows=null;scroll=null;}
    }
    void DemoNodes(){
        var g=new Group{Name="默认策略",Now="香港 03 · 专线",Nodes=new List<string>{"香港 03 · 专线","新加坡 02","东京 01","香港 06","首尔 02","洛杉矶 03","新加坡 05","东京 06"}};
        snap=new Snapshot{Group=g,Groups=new List<Group>{g},Mode="rule"};
        int i=0;
        foreach(var n in g.Nodes){
            var rating=book.Get(n);int ms=68+26*i;
            foreach(int x in new[]{ms+8,ms-9,ms+i*5,ms+2,ms,ms-1})rating.Add(x);
            if(i>3)rating.Add(-1);
            if(i>3)rating.Add(ms+3);
            int website=new[]{316,259,418,761,523,0,2115,-1}[i];
            if(website!=0)rating.AddGpt(website);
            i++;
        }
    }
}
}
