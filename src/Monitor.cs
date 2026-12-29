using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace OfficeWifi {
public partial class MonitorApp {
    static EventWaitHandle showEvent;
    Handoff update;
    bool arrivedByUpdate,leavingForUpdate,startHidden;
    Options opt;
    Book book;
    [STAThread]public static int Main(string[] args){
        bool preview=args.Contains("--preview");
        Store.Demo=preview;
        try {
            Portable.Init(args);
            if(preview||args.Contains("--status")||args.Contains("--check-node")){
                if(!Store.Persistent)return 5;
                Directory.CreateDirectory(Store.FileAt("work"));
                if(preview){
                    Policy.Configure("Office-WiFi","Office-VIP");
                    var test=new MonitorApp();test.Init(true,false);return 0;
                }
                DeviceConfig.Load();
                return StatusTest(args.Contains("--check-node"));
            }
            bool reload=args.Contains("--reload");
            bool first;
            using(var mutex=new Mutex(true,@"Local\CisdiWifiMonitor_61D27",out first))
            using(showEvent=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CisdiWifiShow_61D27")){
                if(reload){
                    if(first)return 4;
                    if(!Handoff.TakeOver(mutex,Handoff.Channel,120000))return 2;
                }else if(!first){
                    bool same=false;
                    try{
                        using(var me=System.Diagnostics.Process.GetCurrentProcess()){
                            foreach(var item in System.Diagnostics.Process.GetProcessesByName(me.ProcessName)){
                                using(item)if(item.Id!=me.Id&&String.Equals(item.MainModule.FileName,me.MainModule.FileName,StringComparison.OrdinalIgnoreCase)
                                    &&item.StartTime.ToUniversalTime()>=File.GetLastWriteTimeUtc(me.MainModule.FileName))same=true;
                            }
                        }
                    }catch{}
                    if(same){showEvent.Set();return 0;}
                    while(true){
                        if(MessageBox.Show("另一版本的双网助手正在运行。请右键旧版小组件或托盘图标，选择退出，再点确定启动新版。","双网助手 · 版本切换",MessageBoxButton.OKCancel,MessageBoxImage.Information)!=MessageBoxResult.OK)return 0;
                        try{if(mutex.WaitOne(700))break;}catch(AbandonedMutexException){break;}
                    }
                }
                try{
                    using(var channel=new Handoff(Handoff.Channel)){
                        Store.Init();DeviceConfig.Load();
                        var app=new Application();
                        var main=new MonitorApp{update=channel,arrivedByUpdate=reload};
                        main.Init(false,args.Contains("--widget"));app.Run();
                    }
                }finally{mutex.ReleaseMutex();}
            }
            return 0;
        }catch(Exception e){
            try{if(Store.Persistent&&Portable.Allowed(Store.Root))Store.Log(DateTime.Now+"  启动失败 "+e.GetType().Name);}catch{}
            if(!preview&&!args.Contains("--status")&&!args.Contains("--check-node"))MessageBox.Show("启动失败，请检查数据目录和 logs。\n"+e.Message,"双网助手");
            else if(Store.Persistent&&Portable.Allowed(Store.Root))try{File.WriteAllText(Store.FileAt(@"work\selfcheck-error.txt"),e.GetBaseException().GetType().Name+(preview?" "+e.GetBaseException().Message:""));}catch{}
            return 1;
        }
    }
    readonly Policy p=new Policy();
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly List<double> down=new List<double>(),up=new List<double>();
    readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
    readonly Forms.ToolStripMenuItem trayPause=new Forms.ToolStripMenuItem();
    readonly Forms.ToolStripMenuItem trayView=new Forms.ToolStripMenuItem();
    bool paused,locked,busy,testing,editing,valid,notified,preview,ended,widget,pin=true;
    int epoch;
    double previous,rx,tx,checkedAt=-500,lastProbe=-500;
    Sample last=new Sample();
    Health health;
    string state="正在读取",detail="正在同步无线网卡",eventText="本次监控已启动";
    static string Dur(double s){var t=TimeSpan.FromSeconds(Math.Ceiling(Math.Max(0,s)));return t.TotalMinutes>=1?t.ToString(@"mm\:ss"):t.Seconds+" 秒";}
    void Init(bool demo,bool startMini){
        preview=demo;opt=Store.Load<Options>(@"config\settings.json");opt.Fix();book=new Book();InitBrain();InitPlan();
        if(!demo){LoadConfig();LoadView();ReadLast();if(startMini)widget=true;}
        CreateWindow();
        if(demo){Preview();return;}
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Forms.Application.ExecutablePath);
        tray.Text="双网助手";tray.Visible=true;tray.DoubleClick+=(s,e)=>Restore();
        var menu=new Forms.ContextMenuStrip();
        menu.Items.Add("显示双网助手",null,(s,e)=>Restore());
        trayView.Click+=(s,e)=>{Restore();SwitchView();};menu.Items.Add(trayView);
        trayPause.Click+=(s,e)=>Toggle();menu.Items.Add(trayPause);
        menu.Items.Add("设备与更新",null,(s,e)=>{Restore();DevicePanel();});
        menu.Items.Add("套餐与存储",null,(s,e)=>{Restore();PlanPanel();});
        menu.Items.Add("节点管理",null,(s,e)=>{Restore();NodesPanel();});menu.Items.Add("测试节点通知",null,(s,e)=>ShowNodeNotice(ExampleNotice(),true));
        menu.Items.Add("退出",null,(s,e)=>window.Close());tray.ContextMenuStrip=menu;
        SystemEvents.SessionSwitch+=Session;
        SystemEvents.DisplaySettingsChanged+=Displays;
        window.Closing+=(s,e)=>{
            if(busy||smart.Committing){e.Cancel=true;Restore();return;}
            Remember();SaveView();ended=true;epoch++;timer.Stop();DismissNotice();StopJobs();book.Flush(true);
            SystemEvents.SessionSwitch-=Session;SystemEvents.DisplaySettingsChanged-=Displays;
            tray.Visible=false;tray.Dispose();menu.Dispose();
        };
        timer.Tick+=(s,e)=>{Poll();if(!ended&&!update.Pending){PlanTick();ReleaseTick();}};
        ArrangeView();if(!startHidden)window.Show();window.Dispatcher.BeginInvoke(new Action(Poll));timer.Start();
    }
    void Restore(){
        if(ended)return;
        window.Show();window.WindowState=WindowState.Normal;window.Activate();
    }
    void Displays(object a,EventArgs e){
        window.Dispatcher.BeginInvoke(new Action(()=>{if(!ended){Remember();ArrangeView();}}));
    }
    void Session(object sender,SessionSwitchEventArgs e){
        if(e.Reason==SessionSwitchReason.SessionLock||e.Reason==SessionSwitchReason.SessionUnlock)
            window.Dispatcher.BeginInvoke(new Action(()=>{locked=e.Reason==SessionSwitchReason.SessionLock;ai.Clear();NoticeSessionChanged();Reset();StopJobs();p.Wait(Clock.Now,30);}));
    }
    void LoadConfig(){
        p.Limit=opt.Limit;p.SlowSeconds=opt.Low;p.SevereSeconds=opt.Deep;p.RequireFault=opt.Guard;
        p.Until=Clock.Now+Math.Max(0,Math.Min(1800,book.State.WifiUntil-Store.Now));
        foreach(long t in book.State.WifiMoves)p.Moves.Add(Clock.Now-(Store.Now-t));
        if(Store.Persistent&&!File.Exists(Store.FileAt(@"config\settings.json")))SaveConfig();
    }
    void SaveConfig(){
        opt.Limit=p.Limit;opt.Low=p.SlowSeconds;opt.Deep=p.SevereSeconds;opt.Guard=p.RequireFault;
        Store.Save(@"config\settings.json",opt);
    }
    void ReadLast(){eventText=Store.Events().FirstOrDefault()??eventText;}
    void Record(string msg){
        eventText=DateTime.Now.ToString("MM-dd HH:mm:ss")+"   "+msg;
        Store.Log(eventText);
    }
    void AddRate(double a,double b){
        down.Add(a);up.Add(b);if(down.Count>60){down.RemoveAt(0);up.RemoveAt(0);}
    }
    void Reset(){p.Reset();epoch++;notified=false;}
    void Toggle(){
        if(busy||editing||smart.Committing)return;
        StopJobs();paused=!paused;Reset();Record(paused?"已暂停自动切换":"已恢复自动切换");
        state=paused?"已暂停":"监控中";detail=paused?"仍显示实时流量，可手动切换":"正在重新计时";Render();
    }
    void Notify(string title,string body){if(!preview)tray.ShowBalloonTip(8000,title,body,Forms.ToolTipIcon.Info);}
    async void Check(Sample s){
        testing=true;int version=epoch;p.LastTest=Clock.Now;
        try{
            Health h=await Task.Run(()=>Health.Test(s.Gateway));
            if(version!=epoch||ended||busy)return;
            lastProbe=Clock.Now;health=h;book.Net(s.Name,h,false);p.Probe(lastProbe,h);if(!h.Failing)quietUntil=Clock.Now+120;
            if(!h.Failing)p.LastTest=lastProbe+10;
        }catch{p.Reset();}finally{testing=false;}
    }
    void Poll(){
        if(ended)return;
        if(update!=null){
            bool safe=!busy&&!working&&!editing&&!testing&&!planBusy&&!checking&&!smart.Committing&&noticeWindow==null&&window.OwnedWindows.Count==0;
            if(update.Check(safe)){leavingForUpdate=true;window.Close();return;}
            if(update.Pending)return;
        }
        if(showEvent!=null&&showEvent.WaitOne(0))Restore();
        if(busy||preview)return;
        try{
            var s=Policy.Configured?Native.Read():new Sample();double now=Clock.Now,dt=now-previous;previous=now;
            bool same=last.Name==s.Name&&s.Adapter==last.Adapter&&s.Gateway==last.Gateway;
            if(!same||dt>3.2||dt<=0||last.Rx>s.Rx||last.Tx>s.Tx){
                if(last.Ready||s.Ready){NetworkChanged(s.Name);Reset();p.Wait(now,15);down.Clear();up.Clear();health=null;checkedAt=-500;}
                rx=tx=0;dt=0;
            }else if(s.Ready){
                rx=(s.Rx-last.Rx)*0.008/dt;tx=(s.Tx-last.Tx)*0.008/dt;AddRate(rx,tx);
            }
            last=s;
            if(s.Ready&&now-checkedAt>30){valid=Native.HasProfiles(s.Adapter);checkedAt=now;}
            bool active=!locked&&Native.Active();
            bool enabled=s.Ready&&valid&&!paused&&!editing&&active;
            Pulse(now,active,s.Ready);
            book.Flush();
            if(!enabled||dt==0||working)Reset();
            double oldLow=p.Low;
            bool go=p.Tick(now,dt,rx+tx,enabled&&!working);
            if(p.Low==0&&oldLow>0)epoch++;
            if(p.Deadline==0)notified=false;
            if(!Policy.Configured){state="待设置";detail="选择两个已保存的 Wi-Fi 开始监控";}
            else if(working){state="检测中";detail="节点操作期间暂停 Wi-Fi 切换";}
            else if(!enabled){
                state=paused?"已暂停":!s.Ready?"等待连接":!valid?"缺少配置":editing?"设置中":"空闲保护";
                detail=paused?"实时流量仍在记录，可手动切网":!s.Ready?"仅在指定的两个 Wi-Fi 下工作":!valid?"请确认两个网络配置都已保存":editing?"退出设置后重新计时":"锁屏或长时间无操作，已暂停判断";
            }else if(p.Remaining(now)>0){state="保护期";detail=Dur(p.Remaining(now))+" 后恢复自动判断";}
            else if(p.Deadline>0){
                state="准备切换";detail=Dur(p.Deadline-now)+" 后切到 "+Policy.Other(s.Name)+"，点暂停可取消";
                if(!notified){notified=true;Notify("10 秒后切换 Wi-Fi","点击暂停可取消本次切换。");}
                if(go&&!testing){StartMove(true);return;}
            }else if(p.Low>0){
                state="低流量";detail="已持续 "+(int)p.Low+" 秒   ·   "+(p.RequireFault?(testing?"正在检测联网":p.Bad>0?"连续异常 "+p.Bad+" 轮":health!=null&&now-lastProbe<22?"联网正常，保持连接":"被动观察中"):"仅按流量判断");
            }else{state="监控中";detail="流量正常，保持当前连接";}
            if(p.ShouldProbe(now)&&!testing&&enabled)Check(s);
        }catch(Exception e){if(last.Ready)NetworkChanged("");Reset();valid=false;checkedAt=-500;last=new Sample();rx=tx=0;down.Clear();up.Clear();health=null;state="暂不可用";detail=e.Message;}
        Render();
    }
    void BeginManual(){
        if(!Policy.Configured){DevicePanel();return;}
        if(busy||working||!last.Ready||!valid||preview||editing)return;
        string from=last.Name;editing=true;Reset();
        bool yes=Confirm(Policy.Other(from));
        editing=false;
        if(yes&&last.Name==from&&last.Ready)StartMove(false);
    }
    async Task<bool> Verify(string id,string name,int seconds,bool check){
        double end=Clock.Now+seconds;
        while(Clock.Now<end){
            await Task.Delay(1100);
            var s=Native.Read(id);
            if(s.Name=="其他网络")return false;
            if(s.Ready&&s.Name==name){
                if(!check)return true;
                var quality=await Task.Run(()=>Health.Test(s.Gateway));
                if(quality.Usable&&Native.Read(id).Name==name)return true;
            }
        }
        return false;
    }
    async void StartMove(bool auto){
        Sample origin=last;string target=Policy.Other(origin.Name);
        if(preview||busy||working||target==""||!origin.Ready)return;
        if(auto&&(!Native.Active()||locked||paused||editing))return;
        busy=true;ai.Clear();
        string why=auto?"自动 · 低流量 "+(int)p.Low+" 秒"+(p.RequireFault?"，连续异常 "+p.Bad+" 轮":""):"手动";
        StopJobs();Reset();p.Attempt(Clock.Now,auto);book.State.WifiUntil=Store.Now+600;
        if(auto)book.State.WifiMoves.Add(Store.Now);book.Net(origin.Name,null,true);book.Flush(true);state="切换中";detail="正在连接 "+target;
        Record(why+" · "+origin.Name+" → "+target);Render();
        string message="";bool success=false,issued=false;
        try{
            Native.Connect(origin.Adapter,target,origin.Name,false);issued=true;
            success=await Verify(origin.Adapter,target,25,true);
            if(success)message="已连接 "+target+"，联网检测通过";
        }catch(Exception e){message=e.Message;}
        if(!success){
            p.Wait(Clock.Now,1800);book.State.WifiUntil=Store.Now+1800;book.Dirty=true;book.Flush(true);
            if(issued){
                try{
                    var current=Native.Read(origin.Adapter);
                    if(current.Name=="其他网络")message="检测到其他网络，已停止接管";
                    else{
                        detail="目标未通过检测，尝试返回 "+origin.Name;Render();
                        Native.Connect(origin.Adapter,origin.Name,target,true);
                        bool back=await Verify(origin.Adapter,origin.Name,20,false);
                        message=back?"目标未通过检测，已回到 "+origin.Name+"（已获取网关）":"回切未确认，请检查 Wi-Fi";
                    }
                }catch(Exception e){message="回切未确认 · "+e.Message;}
            }
        }
        quietUntil=Clock.Now+45;p.Wait(Clock.Now,600);Record(message);Notify(success?"切换完成":"切换未成功",message);
        busy=false;previous=0;checkedAt=-500;Poll();
    }
}
}
