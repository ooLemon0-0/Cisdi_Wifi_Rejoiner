using System;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Net.NetworkInformation;

namespace OfficeWifi {
public partial class MonitorApp {
    const string ReminderPath=@"data\quota-alerts.json";
    const string Coral="#FF9D94";
    readonly Button[] planButtons=new Button[2];
    readonly TextBlock[] planLabels=new TextBlock[2];
    readonly Border[] planFills=new Border[2];
    QuotaReminder reminders;
    PlanRead plan=new PlanRead();
    long nextPlan,alertAt,paintPlan;
    bool planBusy;
    Window planDialog;
    TextBlock amountLeft,usedLabel,planDate,sourceLabel,readStatus,planAlertRules,logLabel,nodeSizeLabel;
    Border planProgress;
    Button syncToggle,alertToggle,localRefresh,onlineRefresh;
    PlanQuery planQuery;
    long refreshWait;
    TextBlock paceLabel,cadenceLabel;
    readonly QuotaMeter quotaMeter=new QuotaMeter();
    int previousRisk;
    Forecast Project(long now){return plan.Cache.Estimate(now,quotaMeter.Rate(now,plan.Profile,Usage));}
    static string IntervalLabel(int seconds){return seconds<3600?seconds/60+" 分钟":seconds/3600+" 小时";}
    UsageInfo Usage{get{return plan.Cache.Usage;}}
    bool SyncAllowed{get{return preview||opt.QuotaOnline&&DeviceConfig.Bound;}}
    void ToggleSubscription(){ChangeSubscription(!SyncAllowed);}
    void ChangeSubscription(bool enable){
        if(planBusy||preview||!Store.Persistent)return;
        var cfg=DeviceConfig.Current;
        if(!enable){
            opt.QuotaOnline=false;
            cfg.ApprovedHost=cfg.ApprovedProfile=cfg.ApprovedDevice="";
        }else{
            try{
                string key;
                string domain=QuotaSource.Binding(out key);
                if(MessageBox.Show(planDialog,"允许使用 FlClash 已保存的订阅地址刷新用量并开启智能同步吗？\n\n"+domain+
                    "\n\n根据余量和消耗速度，每 30 分钟到 6 小时自动查询一次。手动刷新可提前查询。只读取用量响应头，订阅或域名变更后需重新授权。","确认用量查询",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                cfg.ApprovedHost=Store.Id(domain);cfg.ApprovedProfile=key;cfg.ApprovedDevice=DeviceConfig.LocalId;
                opt.QuotaOnline=true;
            }catch(Exception e){MessageBox.Show(planDialog,e is Offline?e.Message:"无法读取当前订阅，请检查 FlClash。","用量查询");return;}
        }
        if(!DeviceConfig.Save()){opt.QuotaOnline=false;MessageBox.Show(planDialog,"授权状态保存失败，请检查数据目录。","用量查询");}
        SaveConfig();plan.Status="";ResetPlanRead();
    }
    void RefreshOnline(){
        if(planBusy||ended||preview||!opt.Enabled||!Store.Persistent||plan.Cache.ManualWait(UsageInfo.Now)>0)return;
        if(!SyncAllowed||plan.Status==QuotaSource.Reauthorize){
            ChangeSubscription(true);
            if(!SyncAllowed||plan.Status==QuotaSource.Reauthorize)return;
        }
        ReadPlan(PlanQuery.Manual);
    }
    void InitPlan(){
        reminders=Store.Load<QuotaReminder>(ReminderPath);
        plan.Cache=Store.Load<QuotaCache>(@"data\quota.json");
        if(plan.Cache.Usage!=null&&!plan.Cache.Usage.Valid)plan.Cache.Usage=null;
    }
    static string QuotaColor(UsageInfo u){
        long now=UsageInfo.Now;
        return u==null?Dim:u.UsageLevel()>=95||u.ExpiryLevel(now)>=3?Coral:
            u.UsageLevel()>0||u.ExpiryLevel(now)>0||u.Stale(now)?Amber:Mint;
    }
    static double Fraction(UsageInfo u){return u==null?0:Math.Min(1,Math.Max(0,u.Percent/100));}
    void BuildPlanBar(Canvas a,bool small){
        int i=small?1:0,w=small?292:250,h=small?30:34;
        var btn=ActionButton(a,small?16:212,small?188:19,w,h,"","",DeviceConfig.PlanName+" 套餐与存储",PlanPanel,small?"#202E42":"#233347");
        var row=new Canvas{Width=w-2,Height=h-2};
        Label(row,12,small?5:6,54,DeviceConfig.PlanName,13,Text,true);
        int bar=small?79:56;
        Box(row,61,h/2-4,bar,6,3,"#111D2B");
        planFills[i]=Box(row,61,h/2-4,0,6,3,Mint);
        planLabels[i]=Label(row,64+bar,small?5:6,w-89-bar,"读取中",13,Dim,true);
        planLabels[i].TextAlignment=TextAlignment.Right;
        At(row,Symbol("next",Grey,13),w-20,h/2-7);
        btn.Content=row;planButtons[i]=btn;
        if(small)RenderPlan();
    }
    void ResetPlanRead(){
        nextPlan=alertAt=paintPlan=0;
        RenderPlan();
    }
    void PlanTick(){
        if(ended||preview)return;
        long now=UsageInfo.Now;
        if(planDialog!=null&&refreshWait>0&&!planBusy)RenderRefresh(now);
        if(now>=paintPlan){
            paintPlan=now+15;
            var estimate=Project(now);
            int risk=estimate==null?0:estimate.Risk;
            if(risk>previousRisk){
                alertAt=0;
                if(SyncAllowed)nextPlan=Math.Min(nextPlan,plan.Cache.Next(now,risk));
            }
            previousRisk=risk;
            RenderPlan();
        }
        if(opt.Enabled&&now>=nextPlan&&!planBusy)ReadPlan(PlanQuery.Automatic);
        if(planBusy||!opt.Enabled||!opt.QuotaAlerts||Usage==null||now<alertAt||busy||locked||noticeWindow!=null)return;
        alertAt=now+15;
        if(!Native.Active())return;
        var old=Store.Codec().Serialize(reminders);
        var prediction=Project(now);
        var title=reminders.Advance(plan.Cache.Key,Usage,now,prediction);
        if(old!=Store.Codec().Serialize(reminders))Store.Save(ReminderPath,reminders);
        if(title!=""){
            Record(DeviceConfig.PlanName+" 套餐 · "+title);
            ShowPlanReminder(Usage,title,false,prediction);
        }
    }
    async void ReadPlan(PlanQuery query){
        if(planBusy||ended||preview||!opt.Enabled)return;
        bool online=query!=PlanQuery.Local&&SyncAllowed;
        var estimate=Project(UsageInfo.Now);
        int risk=estimate==null?0:estimate.Risk;
        string key=plan.Cache.Key;
        planQuery=query;planBusy=true;RenderPlan();
        try{
            var result=await Task.Run(()=>QuotaSource.Check(query,online&&NetworkInterface.GetIsNetworkAvailable(),risk,key));
            if(!ended&&opt.Enabled){
                if(result.Cache.Key!=key||result.Profile!=plan.Profile||result.Cache.Usage==null||Usage==null||
                    result.Cache.Usage.Updated!=Usage.Updated)quotaMeter.Clear();
                if(result.Status==""){
                    if(query==PlanQuery.Manual&&result.UpdatedOnline)
                        result.Status=result.Cache.Usage.Left==0?"已刷新，余量仍为 0 G":
                            Usage!=null&&Usage.Left==0&&result.Cache.Key==key?"流量已恢复":"已刷新服务商用量";
                    if(query==PlanQuery.Local)result.Status="已重读本地记录";
                }
                plan=result;
            }
        }catch{plan.Status="暂时无法读取套餐记录";}
        finally{
            planBusy=false;
            long now=UsageInfo.Now;
            var pace=Project(now);
            long due=plan.Cache.Next(now,pace==null?0:pace.Risk);
            nextPlan=now+300;
            if(SyncAllowed&&due>now)nextPlan=Math.Min(nextPlan,due);
            alertAt=0;
            if(!ended)RenderPlan();
        }
    }
    static string SizeLabel(long bytes){
        if(bytes<0)return "暂不可用";
        if(bytes<1024)return bytes+" B";
        return bytes<1048576?(bytes/1024.0).ToString("0.0")+" KB":(bytes/1048576.0).ToString("0.00")+" MB";
    }
    static string SourceText(UsageInfo u){
        if(u==null)return "暂无服务商用量数据";
        return (u.Remote?DeviceConfig.PlanName:"FlClash 缓存")+"  ·  "+UsageInfo.Date(u.Updated)+(u.Stale(UsageInfo.Now)?"  ·  待更新":"");
    }
    void RenderRefresh(long now){
        bool authorize=!SyncAllowed||plan.Status==QuotaSource.Reauthorize;
        refreshWait=plan.Cache.ManualWait(now);
        string text=planBusy?(planQuery==PlanQuery.Manual?"刷新中…":"读取中…"):
            refreshWait>3600?"稍后刷新":refreshWait>60?(long)Math.Ceiling(refreshWait/60.0)+" 分钟后刷新":
            refreshWait>0?"刷新 ("+refreshWait+"s)":authorize?"授权并刷新":"立即刷新";
        string hint=!opt.Enabled?"请先在节点管理中开启联动":!Store.Persistent?"临时模式下无法在线查询":
            refreshWait>0?(plan.Cache.RetryAfter>now?"服务商要求等待至 "+UsageInfo.Date(plan.Cache.RetryAfter):"两次在线查询至少间隔 60 秒"):
            authorize?"确认服务商域名后开启智能同步并刷新":"直接向已授权的服务商查询最新余量，不修改 FlClash 配置";
        Content(onlineRefresh,"refresh",text,Dark,13,15);
        onlineRefresh.IsEnabled=Store.Persistent&&opt.Enabled&&!planBusy&&refreshWait==0;
        onlineRefresh.ToolTip=hint;
        AutomationPropertiesSet(onlineRefresh,text+"，"+hint);
    }
    void RenderPlan(){
        if(planButtons[1]==null)return;
        long now=UsageInfo.Now;
        var u=Usage;
        bool stale=u!=null&&u.Stale(now);
        var prediction=Project(now);
        int risk=prediction==null?0:prediction.Risk;
        var color=risk>=3?Coral:risk>0&&QuotaColor(u)==Mint?Amber:QuotaColor(u);
        string shortText=u==null?(planBusy?"读取中":"暂无用量"):
            u.ExpiryLevel(now)==4?"套餐已到期":u.Left==0&&!stale?"流量已用尽":(stale?"上次余 ":"剩余 ")+UsageInfo.Amount(u.Left);
        if(!opt.Enabled)shortText="联动已关";
        string tip=DeviceConfig.PlanName+"  ·  套餐与存储\n"+(u==null?plan.Status:
            "已用 "+UsageInfo.Amount(u.Used)+" / "+UsageInfo.Amount(u.Total)+"    "+u.TimeLeft(now)+"\n"+SourceText(u));
        if(prediction!=null)tip+="\n"+prediction.Describe();
        if(opt.Enabled)tip+="\n点击查看套餐详情或立即刷新用量";
        for(int i=0;i<2;i++){
            planFills[i].Width=(i==0?56:79)*Fraction(u);
            planFills[i].Background=C(color);
            planLabels[i].Text=shortText;planLabels[i].Foreground=C(color);
            planButtons[i].ToolTip=tip;
            AutomationPropertiesSet(planButtons[i],DeviceConfig.PlanName+" 套餐与存储，"+shortText);
        }
        if(planDialog==null)return;
        amountLeft.Text=u==null?"暂无额度记录":(stale?"上次剩余  ":"剩余  ")+UsageInfo.Amount(u.Left);
        amountLeft.Foreground=C(color);
        usedLabel.Text=u==null?"—":"已用 "+UsageInfo.Amount(u.Used)+" / "+UsageInfo.Amount(u.Total)+"   ·   "+u.Percent.ToString("0.0")+"%";
        planProgress.Width=460*Fraction(u);planProgress.Background=C(color);
        planDate.Text=u==null||u.Expires==0?"订阅未提供到期时间":"到期  "+UsageInfo.Date(u.Expires)+"     ·     "+u.TimeLeft(now);
        sourceLabel.Text=SourceText(u);
        sourceLabel.Foreground=C(stale?Amber:Dim);
        int cadence=plan.Cache.Cadence(now,risk);
        long due=plan.Cache.Next(now,risk);
        string interval=IntervalLabel(cadence);
        paceLabel.Text=prediction!=null?prediction.Describe():u==null?"暂无可用的套餐记录":u.Left==0?"流量已用尽，续费或额度重置后可手动刷新":
            u.ExpiryLevel(now)==4?"套餐已到期，请确认续费情况":stale?"记录已过期，暂不估算可用时间":"等待两次可比的用量记录或持续的代理流量";
        paceLabel.Foreground=C(risk>=3||u!=null&&u.Left==0?Coral:risk>0?Amber:Dim);
        paceLabel.ToolTip="服务商余量以最近记录为准。预测依据近两次用量变化、匹配订阅的本机代理速度，取较早的耗尽时间。";
        paceLabel.IsHitTestVisible=true;
        cadenceLabel.Text=!opt.Enabled?"套餐同步已暂停":!SyncAllowed?"仅使用本地缓存":
            "智能同步  ·  "+(plan.Cache.Failed?"查询失败，已降低频率":"每 "+interval+" 复查一次");
        string next=due>now&&due<=253402214400L?"下次自动查询 "+UsageInfo.Date(due).Substring(5):"联网后自动查询";
        string status=plan.Status??"";
        bool issue=(plan.Cache.Failed||!plan.Connected||status==QuotaSource.Reauthorize||
            planQuery==PlanQuery.Manual&&!plan.UpdatedOnline)&&status!="";
        readStatus.Text=!opt.Enabled?"请在节点管理中开启联动":planBusy?
            (planQuery==PlanQuery.Manual?"正在向服务商查询最新用量…":"正在核对套餐记录…"):
            !SyncAllowed?(status==""?"可授权在线刷新，也可仅重读 FlClash 的缓存":status):
            status==QuotaSource.Reauthorize?status:status==""?next:status+"  ·  "+next;
        readStatus.Foreground=C(issue||stale?Amber:planQuery==PlanQuery.Manual&&!planBusy&&plan.UpdatedOnline?Mint:Dim);
        readStatus.ToolTip=readStatus.Text;
        Content(syncToggle,"",SyncAllowed?"在线同步已开":"仅本地",SyncAllowed?Mint:Dim,13);
        Content(alertToggle,"",opt.QuotaAlerts?"提醒已开":"提醒已关",opt.QuotaAlerts?Mint:Dim,13);
        RenderRefresh(now);
        syncToggle.IsEnabled=Store.Persistent&&!planBusy&&opt.Enabled;
        localRefresh.IsEnabled=!planBusy&&opt.Enabled;
        planAlertRules.Text="用量达 70%、80%、90%、95%、98% 和临近用完时提醒。预计可用不足 24 小时、6 小时、2 小时或 30 分钟时预警，另有到期提醒。";
        logLabel.Text=SizeLabel(Store.LogBytes())+" / 10 MB";
        nodeSizeLabel.Text=SizeLabel(Store.NodeBytes())+" / 2 MB";
    }
    void PlanPanel(){
        if(editing||ended||busy)return;
        if(planDialog!=null){planDialog.Activate();return;}
        var page=new Canvas();var dialog=PanelWindow("套餐与存储",page,550,625);
        planDialog=dialog;
        Label(page,149,29,110,DeviceConfig.PlanName,14,Lilac,true);
        syncToggle=ActionButton(page,266,19,114,34,"","","开启或关闭用量查询",ToggleSubscription);
        alertToggle=ActionButton(page,389,19,92,34,"","","开启或关闭套餐提醒",()=>{
            opt.QuotaAlerts=!opt.QuotaAlerts;SaveConfig();alertAt=0;RenderPlan();
        });
        var card=Box(page,25,72,500,181,15,"#202D43","#364861");
        card.Background=Fade("#24374B","#1B283D",38);
        amountLeft=Label(page,44,88,220,"",21,Mint,true);
        usedLabel=Label(page,254,95,251,"",13,Text,true);usedLabel.TextAlignment=TextAlignment.Right;
        Box(page,45,130,460,8,4,"#101B2C");planProgress=Box(page,45,130,0,8,4,Mint);
        planDate=Label(page,45,154,435,"",14,Text,true);
        sourceLabel=Label(page,45,184,450,"",13,Dim);
        paceLabel=Label(page,45,213,462,"",13,Dim,true);
        cadenceLabel=Label(page,27,273,365,"",14,Text,true);
        onlineRefresh=ActionButton(page,402,263,122,34,"refresh","立即刷新","向服务商查询最新用量",RefreshOnline,Mint,Dark,13,15);
        ToolTipService.SetShowOnDisabled(onlineRefresh,true);
        readStatus=Label(page,27,317,365,"",12,Dim);
        readStatus.IsHitTestVisible=true;
        localRefresh=ActionButton(page,402,308,122,33,"","重读本地记录","重新读取 FlClash 订阅和本机缓存，不额外联网",()=>ReadPlan(PlanQuery.Local),ButtonFill,Text,13);
        planAlertRules=Label(page,27,357,495,"",13,Dim);planAlertRules.TextWrapping=TextWrapping.Wrap;
        Box(page,26,419,498,1,0,Line);
        Label(page,26,439,230,"本地存储",15,Text,true);
        Label(page,253,441,270,preview?"程序目录下的 NetworkAssistantData":Store.Persistent?Store.Root:"临时模式 · 关闭后不保留",12,Grey).TextAlignment=TextAlignment.Right;
        Label(page,27,471,340,"运行日志   ·   最近 7 天",13,Dim);
        Label(page,27,500,348,"节点评分   ·   近 1 小时，记录保留 24 小时",13,Dim);
        logLabel=Label(page,363,470,159,"",13,Mint,true);logLabel.TextAlignment=TextAlignment.Right;
        nodeSizeLabel=Label(page,363,499,159,"",13,Mint,true);nodeSizeLabel.TextAlignment=TextAlignment.Right;
        Label(page,27,534,484,"超过上限会清理旧记录。设置、程序和备份单独存放。",12,Grey);
        ActionButton(page,26,565,121,35,"","测试套餐提醒","仅显示模拟提醒，不发起查询",()=>ShowPlanReminder(SampleUsage(true),"模拟余量提醒",true),"#342F50",Lilac,13);
        ActionButton(page,433,565,91,35,"","完成","完成",()=>dialog.Close(),Mint,Dark,13);
        try{
            RenderPlan();
            if(preview){
                if(!onlineRefresh.IsEnabled||!localRefresh.IsEnabled||!cadenceLabel.Text.Contains("智能同步"))
                    throw new InvalidOperationException("Missing online refresh or smart cadence");
                ImageOf(page,"quota");
                var original=plan.Cache;
                plan.Cache=new QuotaCache{Key="demo",Usage=SampleUsage(true),Attempt=UsageInfo.Now-180};
                Usage.Used=Usage.Total;
                RenderPlan();ImageOf(page,"quota-empty");
                if(!onlineRefresh.IsEnabled||!cadenceLabel.Text.Contains("30 分钟"))throw new InvalidOperationException("Empty bill refresh unavailable");
                plan.Cache.Attempt=UsageInfo.Now;RenderPlan();
                if(onlineRefresh.IsEnabled||!localRefresh.IsEnabled)throw new InvalidOperationException("Wrong cooldown state");
                ImageOf(page,"quota-cooldown");
                plan.Cache.Attempt=UsageInfo.Now-180;planBusy=true;planQuery=PlanQuery.Manual;RenderPlan();
                if(onlineRefresh.IsEnabled||localRefresh.IsEnabled||syncToggle.IsEnabled)throw new InvalidOperationException("Concurrent query allowed");
                planBusy=false;planQuery=PlanQuery.Automatic;plan.Cache=original;
            }else dialog.ShowDialog();
        }finally{planDialog=null;}
    }
static Canvas PlanCard(UsageInfo u,string title,bool demo,Action dismiss,Forecast forecast=null){
        var a=new Canvas{Width=394,Height=159,Background=Brushes.Transparent};
        long now=UsageInfo.Now;string accent=forecast!=null&&forecast.Risk>=3?Coral:QuotaColor(u);
        Box(a,18,16,32,32,10,"#493A32");
        At(a,Symbol("pulse",accent,19),24.5,22.5);
        Label(a,61,20,283,demo?DeviceConfig.PlanName+" · 提醒预览":DeviceConfig.PlanName+" · "+title,16,Text,true);
        ActionButton(a,347,13,34,34,"close","","关闭提醒",dismiss,"Transparent",Dim,12,16);
        Label(a,20,58,356,(u.Stale(now)?"上次剩余 ":"剩余 ")+UsageInfo.Amount(u.Left)+"  /  "+UsageInfo.Amount(u.Total)+"     ·     "+u.TimeLeft(now),14,accent,true);
        Box(a,20,87,354,7,3,"#37445A");Box(a,20,87,354*Fraction(u),7,3,accent);
        string action=demo?"示例数据，未更改套餐":u.Stale(now)?"记录已过期，请在 FlClash 更新订阅后核对":
            u.ExpiryLevel(now)>0?"请向服务商核对到期时间和续费安排":"请核对流量重置日，按需续费或补充流量";
        if(!demo&&forecast!=null&&forecast.Risk>0)
            action=(forecast.Balance>0?"按近期速度还能用"+forecast.Duration:"估算可能已用尽")+"，请核对并准备续费";
        Label(a,20,103,355,action,13,Text);
        Label(a,20,128,355,demo?"预览不会向服务商发起请求":SourceText(u),12,Dim);
        return a;
    }
    void ShowPlanReminder(UsageInfo u,string title,bool demo,Forecast forecast=null){
        ShowCard("套餐提醒",18,close=>PlanCard(u,title,demo,close,forecast),DeviceConfig.PlanName+" · "+title,
            demo?"仅预览，未更改套餐":"上次记录剩余 "+UsageInfo.Amount(u.Left)+"，请打开套餐与存储核对。");
    }
    static UsageInfo SampleUsage(bool warning){
        return new UsageInfo{Used=(long)((warning?144.2:89.5)*UsageInfo.G),Total=150*UsageInfo.G,Remote=true,
             Updated=UsageInfo.Now-180,Expires=UsageInfo.Now+(warning?2:18)*86400};
    }
    void PlanExamples(){
        plan.Cache=new QuotaCache{Key="fixture",Usage=SampleUsage(false),Attempt=UsageInfo.Now-180};
        plan.Cache.Trend.Add(new BillPoint{At=Usage.Updated-7200,Used=Usage.Used-3*UsageInfo.G});
        RenderPlan();
    }
    void PreviewPlan(){
        var original=plan.Cache;
        plan.Cache=new QuotaCache{Key="demo",Usage=SampleUsage(false),Attempt=UsageInfo.Now-180};
        Usage.Used=(long)(124.5*UsageInfo.G);
        plan.Cache.Trend.Add(new BillPoint{At=Usage.Updated-7200,Used=Usage.Used-4*UsageInfo.G});
        PlanPanel();
        plan.Cache=original;RenderPlan();
        var card=PlanCard(SampleUsage(true),"流量可能很快用尽",false,()=>{},new Forecast{Balance=5*UsageInfo.G,BytesPerSecond=UsageInfo.G/1100.0,Span=240,Local=true});
        var visual=Wrap(card);ImageOf(card,"quota-warning");GC.KeepAlive(visual);
    }
}
}
