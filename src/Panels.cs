using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace OfficeWifi {
public partial class MonitorApp {
    Window PanelWindow(string title,Canvas page,int w,int h){
        Window d=Blank(title);if(!preview)d.Owner=window;d.ShowInTaskbar=false;d.Topmost=window.Topmost;
        var a=WorkArea(new Point(window.Left+window.Width/2,window.Top+window.Height/2));
        double z=Math.Min(1,Math.Min(a.Width/(w+26),a.Height/(h+26)));
        d.Width=(w+26)*z;d.Height=(h+26)*z;
        Point pt=SafePoint(new Point(window.Left+(window.Width-d.Width)/2,window.Top+(window.Height-d.Height)/2),a,d.Width,d.Height);
        d.Left=pt.X;d.Top=pt.Y;
        page.Width=w;page.Height=h;page.Background=Brushes.Transparent;
        d.Content=Wrap(page);Drag(d,page,null);
        Label(page,25,22,w-90,title,19,Text,true);
        ActionButton(page,w-55,16,36,36,"close","","关闭",()=>d.Close(),"Transparent",Dim);
        d.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)d.Close();};
        return d;
    }
    void History(){
        if(editing)return;
        var page=new Canvas();
        var d=PanelWindow("最近记录",page,624,408);
        var rows=new StackPanel();
        var lines=Store.Events();if(lines.Length==0)lines=new[]{eventText};
        foreach(string s in lines){
            var item=new TextBlock{Text=s,Foreground=C(Text),FontFamily=Font,FontSize=13,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,11,8,11)};
            rows.Children.Add(new Border{Child=item,BorderBrush=C(Line),BorderThickness=new Thickness(0,0,0,1)});
        }
        Skin(At(page,new ScrollViewer{Content=rows,Width=578,Height=320,VerticalScrollBarVisibility=ScrollBarVisibility.Auto},23,62));
        d.ShowDialog();
    }
    bool Confirm(string target){
        var page=new Canvas();var d=PanelWindow("切换到 "+target+"？",page,405,190);
        Label(page,25,72,362,"切换期间，会议、下载或远程连接可能短暂中断。",14,Dim);
        ActionButton(page,174,124,88,38,"","取消","取消",()=>d.Close());
        ActionButton(page,271,124,109,38,"swap","切换","确认切换",()=>d.DialogResult=true,Mint,Dark);
        return d.ShowDialog()==true;
    }
    void Settings(){
        if(editing||busy||working)return;
        editing=true;Reset();
        var page=new Canvas();
        var d=PanelWindow("切换设置",page,488,460);
        var inputs=new TextBox[3];
        int[] values={p.Limit,p.SlowSeconds,p.SevereSeconds};
        string[] labels={"低流量阈值   ·   收发合计","低于该阈值的持续时间","低于 100 Kbps 的持续时间"};
        for(int i=0;i<3;i++){
            int y=72+i*52;Label(page,26,y+7,262,labels[i],14,Text);
            var tb=new TextBox{Text=values[i].ToString(),FontFamily=Font,FontSize=15,FontWeight=FontWeights.SemiBold,CaretBrush=C(Mint),Foreground=C(Text),Background=Brushes.Transparent,BorderThickness=new Thickness(0),VerticalContentAlignment=VerticalAlignment.Center,HorizontalContentAlignment=HorizontalAlignment.Center,MaxLength=4};
            Box(page,305,y,90,35,7,"#101B2A",Line).Child=tb;inputs[i]=tb;
            Label(page,407,y+8,58,i==0?"Kbps":"秒",13,Dim);
        }
        Box(page,26,229,436,1,0,Line);
        var cb=At(page,new CheckBox{Content="  连续两轮双站异常后才切换",IsChecked=p.RequireFault,Foreground=C(Mint),FontFamily=Font,FontSize=14,VerticalContentAlignment=VerticalAlignment.Center},26,250);
        var help=Label(page,26,285,436,"",13,Dim);help.TextWrapping=TextWrapping.Wrap;
        help.Text="仅在检测到断流迹象和低流量时验证两站 TCP 连接。两站均失败或各耗时至少 1.5 秒算一轮异常。取消勾选后，仅按流量判断。\n\n锁屏或 5 分钟无操作时暂停。每小时最多自动切换两次。";
        var hint=Label(page,26,375,430,"",13,Amber);
        ActionButton(page,265,401,90,38,"","取消","取消",()=>d.Close());
        ActionButton(page,365,401,98,38,"check","保存","保存设置",()=>{
            int a,b,l;
            if(!int.TryParse(inputs[0].Text,out l)||l<100||l>5000){hint.Text="阈值范围为 100–5000 Kbps";return;}
            if(!int.TryParse(inputs[1].Text,out a)||a<10||a>300){hint.Text="持续时间范围为 10–300 秒";return;}
            if(!int.TryParse(inputs[2].Text,out b)||b<10||b>a){hint.Text="100 Kbps 的持续时间应在 10 至 "+a+" 秒之间";return;}
            p.Limit=l;p.SlowSeconds=a;p.SevereSeconds=b;p.RequireFault=cb.IsChecked==true;
            if(!preview)SaveConfig();
            Record("更新条件 · "+l+" Kbps / "+a+" 秒，100 Kbps / "+b+" 秒"+(p.RequireFault?"，双站检测":"，仅按流量"));d.Close();
        },Mint,Dark);
        try{d.ShowDialog();}finally{editing=false;Reset();Render();}
    }
    static void ImageOf(Canvas panel,string file){
        var frame=(FrameworkElement)panel.Parent;
        var size=new Size(panel.Width+26,panel.Height+26);
        frame.Measure(size);frame.Arrange(new Rect(size));
        frame.UpdateLayout();
        var bmp=new RenderTargetBitmap((int)panel.Width+26,(int)panel.Height+26,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var context=visual.RenderOpen()){
            context.DrawRectangle(C("#E1E8F1"),null,new Rect(0,0,panel.Width+26,panel.Height+26));
            var target=(FrameworkElement)panel.Parent;
            var brush=new VisualBrush(target){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,panel.Width+26,panel.Height+26),Stretch=Stretch.Fill};
            context.DrawRectangle(brush,null,new Rect(0,0,panel.Width+26,panel.Height+26));
        }
        bmp.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var s=File.Create(Store.FileAt(@"work\"+file+".png")))png.Save(s);
    }
    void Preview(){
        DemoNodes();PlanExamples();
        last=new Sample{Name=Policy.A,Adapter="demo",Gateway="demo",Signal=87};
        valid=true;state="监控中";detail="流量正常，保持当前连接";eventText="已连接 Office-WiFi，联网检测通过";
        health=new Health{GW=6,X=82,Y=205};lastProbe=Clock.Now-18;
        var rand=new Random(46);
        long bytesIn=0,bytesOut=0;
        var baseline=DateTimeOffset.UtcNow.AddMinutes(-1);
        Action<int> sample=second=>{
            var records=Enumerable.Range(0,12).Select(n=>(object)new System.Collections.Generic.Dictionary<string,object>{
                {"metadata",new System.Collections.Generic.Dictionary<string,object>{{"host",n==0?"api.openai.com":"chatgpt.com"}}},
                {"upload",n==0?bytesOut:0L},{"download",n==0?bytesIn:0L},{"id","fixture"+n}
            }).ToArray();
            ai.Read(new System.Collections.Generic.Dictionary<string,object>{{"connections",records}},second,baseline.AddSeconds(second));
        };
        sample(0);
        for(int i=0;i<60;i++){
            Func<int,double,double> peak=(ctr,width)=>Math.Exp(-(i-ctr)*(i-ctr)/width);
            rx=(1050+peak(7,5)*2200+peak(14,14)*5200+peak(22,8)*2600+peak(34,18)*6900+peak(38,6)*2100+peak(45,11)*3400+peak(54,12)*4300+peak(59,5)*2500)*(.79+rand.NextDouble()*.38);
            tx=(370+peak(11,13)*1100+peak(21,6)*1950+peak(26,4)*800+peak(35,9)*850+peak(49,6)*1900+peak(57,5)*690)*(.8+rand.NextDouble()*.37);
            AddRate(rx,tx);
            bytesIn+=(long)((2+peak(9,14)*54+peak(21,20)*21+peak(29,5)*75+peak(43,22)*54+peak(51,5)*30+peak(60,11)*38)*125*(.90+.18*Math.Sin(i*1.7)));
            bytesOut+=(long)((.37+peak(3,4)*17+peak(17,12)*13+peak(26,4)*9+peak(37,7)*22+peak(47,5)*8+peak(56,6)*4)*125);
            sample(i+1);
        }
        widget=false;Render();ImageOf(main,"full");
        widget=true;Render();ImageOf(mini,"mini");
        double oldRx=rx,oldTx=tx;double oldLow=p.Low;
        SelectTraffic(true);ImageOf(mini,"mini-openai");
        widget=false;Render();ImageOf(main,"full-openai");
        if(rx!=oldRx||tx!=oldTx||p.Low!=oldLow||ai.Samples.Count!=60||down.Count!=60||rxText.Text!=PlotRate(ai.Rx))throw new Exception("View leaked into network control");
        SelectTraffic(false);
        if(rxText.Text!=Rate(rx)||ai.Samples.Count!=60)throw new Exception("Lost Wi-Fi chart");
        widget=true;Render();
        window.Left=100;window.Top=100;window.Width=350;window.Height=258;
        PreviewPlan();DevicePanel();NodesPanel();
        snap=null;offline="等待开启外部控制器";revision++;NodesPanel();
        ai.Clear();SelectTraffic(true);ImageOf(mini,"mini-no-core");
        widget=false;Render();ImageOf(main,"full-no-core");
        widget=true;SelectTraffic(false);
        paused=true;rx=99540;tx=999800;Render();ImageOf(mini,"long");
        Policy.Configure("A","B");last.Name="A";paused=false;Render();
        ImageOf(mini,"short-name");
        Policy.Configure("研发中心访客无线网络","研发中心办公无线网络");
        last.Name=Policy.A;widget=false;Render();ImageOf(main,"long-name");
        Policy.Configure("","");valid=false;last=new Sample();state="待设置";detail="选择两个已保存的 Wi-Fi 开始监控";
        Render();
        if(!change.IsEnabled||!mChange.IsEnabled)throw new Exception("Setup button not available");
        ImageOf(main,"first-start");
        PreviewNotifications();
        window.Close();
    }
}
}
