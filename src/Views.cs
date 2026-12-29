using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;
using System.Collections.Generic;
using Forms=System.Windows.Forms;

namespace OfficeWifi {
public partial class MonitorApp {
    TextBlock net,signal,mode,description,total,units,rxText,txText,rule,ruleExtra,diagnosis,latest;
    TextBlock mNet,mSignal,mRx,mTx,mRxUnit,mTxUnit,mMode,scaleText;
    Button pause,change,gear,mPause,mChange,pinButton;
    Border badge,mDot;
    Canvas chart,spark;
    static void Emblem(Canvas page,int x,int y,int size){
        var tile=Box(page,x,y,size,size,size*.30,Mint);tile.Background=Fade("#92F9DF","#40D1C2",42);
        At(page,Symbol("wifi","#10323A",size*.74),x+size*.13,y+size*.13);
    }
    void BuildMain(){
        var a=main;
        Emblem(a,26,20,32);Label(a,70,22,83,"双网助手",18,Text,true);
        versionButton=ActionButton(a,152,20,50,31,"","","设备与更新",DevicePanel,"#243449",Dim,12);ReleaseBadge();
        BuildPlanBar(a,false);
        ActionButton(a,478,19,112,34,"widget","桌面组件","切换到桌面组件  Ctrl+M",SwitchView,"#28374C",Text,13,16);
        gear=ActionButton(a,600,18,36,36,"gear","","切换设置",Settings,"Transparent",Dim,14,20);
        Box(a,646,27,1,18,0,Line);
        ActionButton(a,655,18,36,36,"minus","","最小化到托盘  Esc",HideToTray,"Transparent",Dim,14,20);
        ActionButton(a,696,18,36,36,"close","","退出双网助手",()=>window.Close(),"Transparent",Dim,14,18);
        Box(a,26,71,700,1,0,Line);
        net=Label(a,28,90,246,"",29,Text,true);net.MaxWidth=246;
        signalIcon=At(a,Symbol("signal",Mint,18),280,103);
        signal=Label(a,304,102,62,"",14,Mint,true);
        badge=Box(a,28,140,75,25,12,"#153B3C");
        mode=Label(a,28,143,75,"",13,Mint,true);mode.TextAlignment=TextAlignment.Center;
        description=Label(a,114,143,370,"",13,Dim);
        pause=ActionButton(a,451,101,96,41,"pause","暂停","暂停自动切换",Toggle);
        change=ActionButton(a,559,101,167,41,"swap","切换网络","手动切换网络",BeginManual,Mint,Dark);
        var bg=Box(a,26,186,700,266,16,"#182233","#2D394F");
        bg.Background=Fade("#1B293D","#151F30",50);
        BuildTrafficBar(a,false);
        a=At(a,new Canvas{Width=752,Height=648},0,48);
        trafficHeading=Label(a,48,205,210,"Wi-Fi 总速率",13,Dim);
        total=Label(a,46,222,185,"0",33,Text,true);
        units=Label(a,97,240,74,"Kbps",15,Dim,true);
        At(a,Symbol("down",Mint,15),307,210);Label(a,329,208,66,"下载",13,Dim);
        rxText=Label(a,306,232,160,"",19,Mint,true);
        At(a,Symbol("up",Lilac,15),470,210);Label(a,492,208,65,"上传",13,Dim);
        txText=Label(a,469,232,160,"",19,Lilac,true);
        Label(a,619,207,85,"最近 60 秒",12,Dim).TextAlignment=TextAlignment.Right;
        scaleText=Label(a,591,243,114,"",11,Grey);scaleText.TextAlignment=TextAlignment.Right;
        chart=At(a,new Canvas{Width=654,Height=98,ClipToBounds=false},49,270);
        string[] ticks={"−60 秒","−45 秒","−30 秒","−15 秒","现在"};
        for(int i=0;i<5;i++){
            var tick=Label(a,49+i*163.5-(i==0?0:i==4?56:28),375,56,ticks[i],11,Grey);
            tick.TextAlignment=i==0?TextAlignment.Left:i==4?TextAlignment.Right:TextAlignment.Center;
        }
        At(a,Symbol("swap",Dim,17),29,426);Label(a,54,424,180,"Wi-Fi 自动切换条件",13,Dim,true);
        rule=Label(a,29,452,345,"",15,Text,true);
        ruleExtra=Label(a,29,477,340,"",12,Grey);
        Box(a,379,429,1,66,0,Line);
        At(a,Symbol("pulse",Dim,17),404,426);Label(a,429,424,132,"联网检测",13,Dim,true);
        diagnosis=Label(a,404,453,320,"",13,Text,true);
        diagnosticTime=Label(a,404,477,320,"",12,Grey);
        BuildNodeStrip(a,false);
        Box(a,28,605,696,1,0,Line);
        At(a,Symbol("history",Grey,15),29,620);latest=Label(a,52,618,557,"",12,Dim);
        ActionButton(a,621,608,108,37,"","查看记录  ›","查看切换记录",History,"Transparent",Mint,13);
    }
    TextBlock diagnosticTime;
    void BuildMini(){
        var a=mini;
        Emblem(a,16,15,25);
        mNet=Label(a,50,15,113,"",16,Text,true);
        mSignal=Label(a,166,18,44,"",12,Mint,true);
        pinButton=ActionButton(a,210,10,32,32,"pin","","取消置顶",()=>{
            pin=!pin;window.Topmost=pin;SaveView();Render();
        },"Transparent",Mint,12,16);
        ActionButton(a,246,11,65,30,"window","窗口","展开主窗口  Ctrl+M",SwitchView,"#29374B",Text,12,13);
        BuildTrafficBar(a,true);
        a=At(a,new Canvas{Width=324,Height=268},0,38);
        At(a,Symbol("down",Mint,15),16,60);mRx=Label(a,36,50,103,"",23,Mint,true);
        mRxUnit=Label(a,90,61,50,"",11,Dim);
        At(a,Symbol("up",Lilac,15),171,60);mTx=Label(a,191,50,103,"",23,Lilac,true);
        mTxUnit=Label(a,249,61,50,"",11,Dim);
        spark=At(a,new Canvas{Width=290,Height=43},17,88);
        Box(a,16,136,292,1,0,Line);
        BuildNodeStrip(a,true);
        BuildPlanBar(a,true);
        mDot=Box(a,18,240,7,7,4,Mint);mMode=Label(a,32,234,108,"",13,Text,true);
        mPause=ActionButton(a,145,228,66,31,"pause","暂停","暂停自动切换",Toggle,ButtonFill,Text,12,12);
        mChange=ActionButton(a,218,228,91,31,"swap","切到 VIP","手动切网",BeginManual,Mint,Dark,12,14);
    }
    static void Trace(Canvas g,List<double> samples,string color,double peak,bool small,IList<OpenAiTraffic.Point> timeline){
        if(samples.Count<1)return;
        var z=new List<Point>();
        for(int i=0;i<samples.Count;i++){
            double fraction=timeline==null?(60-samples.Count+i)/59.0:1-(timeline[timeline.Count-1].Time-timeline[i].Time)/60;
            z.Add(new Point(g.Width*Math.Max(0,fraction),g.Height-2-(g.Height-5)*samples[i]/peak));
        }
        var start=z.First();var end=z.Last();
        if(z.Count>1){
            var line=new PathFigure{StartPoint=start};
            for(int i=1;i<z.Count;i++){
                Point v=z[i-1],u=z[i];double dx=(u.X-v.X)*.36;
                line.Segments.Add(new BezierSegment(new Point(v.X+dx,v.Y),new Point(u.X-dx,u.Y),u,true));
            }
            var area=line.Clone();
            area.Segments.Add(new LineSegment(new Point(end.X,g.Height),true));
            area.Segments.Add(new LineSegment(new Point(start.X,g.Height),true));area.IsClosed=true;
            g.Children.Add(new Path{Fill=Fade("#37"+color.Substring(1),"#00"+color.Substring(1)),Data=new PathGeometry(new[]{area})});
            g.Children.Add(new Path{Data=new PathGeometry(new[]{line}),Stroke=C(color),StrokeThickness=small?1.55:2.15,StrokeLineJoin=PenLineJoin.Round});
        }
        double r=small?2.2:3.2;
        At(g,new Ellipse{Height=2*r,Width=2*r,Fill=C(color)},end.X-r,end.Y-r);
    }
    void DrawPlot(Canvas graph,bool small,string message){
        graph.Children.Clear();
        var time=aiView?ai.Samples:null;
        var incoming=aiView?time.Select(x=>x.Down).ToList():down;
        var outgoing=aiView?time.Select(x=>x.Up).ToList():up;
        double max=Math.Max(incoming.DefaultIfEmpty(0).Max(),outgoing.DefaultIfEmpty(0).Max())*1.05;
        double floor=aiView?(max>0?.01:1):100;
        double exp=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(floor,max))));
        double peak=Math.Max(floor,Math.Ceiling(max/exp*2)*exp/2);
        if(!small){
            scaleText.Text=message!=""?"":"量程  "+PlotRate(peak);
            for(int i=0;i<=3;i++){
                var gridline=new Line{X1=0,X2=graph.Width,Y1=i*graph.Height/3,Y2=i*graph.Height/3,Stroke=C("#344157"),StrokeThickness=.8};
                if(i!=3)gridline.StrokeDashArray=new DoubleCollection{3,5};
                graph.Children.Add(gridline);
            }
        }
        if(message==""){
            Trace(graph,outgoing,Lilac,peak,small,time);Trace(graph,incoming,Mint,peak,small,time);
        }else{
            Label(graph,0,small?11:36,graph.Width,message,small?12:13,Dim).TextAlignment=TextAlignment.Center;
        }
    }
    string previousActions="";
    void Render(){
        bool alert=busy||paused||!last.Ready||!valid||p.Deadline>0;
        string accent=alert?Amber:Mint;
        string name=!Policy.Configured?"选择 Wi-Fi":last.Name==""?"未连接":last.Name;
        string target=Policy.Other(last.Name);
        string act=paused?"恢复":"暂停",ic=paused?"play":"pause";
        bool can=!busy&&!working&&!editing&&(!Policy.Configured||last.Ready&&valid);
        trayPause.Text=act+"自动切换";trayPause.Enabled=!busy&&!editing&&!smart.Committing;
        trayView.Text=widget?"展开主窗口":"切换到桌面组件";
        tray.Text="双网助手 · "+state+" · Wi-Fi "+Rate(rx+tx);
        if(!preview&&!window.IsVisible&&nodeDialog==null)return;
        RenderProxy();
        string key=Policy.Configured+target+act+pin+can+busy+widget;
        if(key!=previousActions){
            previousActions=key;
            Content(pause,ic,act);Content(mPause,ic,act,Text,12,12);
            pause.ToolTip=mPause.ToolTip=act+"自动切换";
            AutomationPropertiesSet(pause,act+"自动切换");AutomationPropertiesSet(mPause,act+"自动切换");
            Content(change,"swap",!Policy.Configured?"选择网络":target!=""?"切到 "+(System.Text.Encoding.UTF8.GetByteCount(target)>13?DeviceConfig.Compact(target):target):"切换网络",Dark,14,17);
            string compact=DeviceConfig.Compact(target);
            Content(mChange,"swap",!Policy.Configured?"选网络":target!=""?(compact.Length<=3?"切到 ":"")+compact:"切网",Dark,12,14);
            change.ToolTip=mChange.ToolTip=!Policy.Configured?"选择两个 Wi-Fi":target!=""?"切换至 "+target:"等待已保存的网络";
            AutomationPropertiesSet(change,(string)change.ToolTip);AutomationPropertiesSet(mChange,(string)mChange.ToolTip);
            Content(pinButton,"pin","",pin?Mint:Dim,12,16);
            pinButton.ToolTip=pin?"取消置顶":"置于其他窗口上方";
            AutomationPropertiesSet(pinButton,(string)pinButton.ToolTip);
            pinButton.Background=C(pin?"#183E41":"Transparent");
        }
        change.IsEnabled=mChange.IsEnabled=can;
        pause.IsEnabled=mPause.IsEnabled=!busy&&!editing&&!smart.Committing;gear.IsEnabled=!busy&&!editing&&!working;
        net.Text=mNet.Text=name;
        signal.Text=mSignal.Text=last.Ready?last.Signal+"%":"—";
        Fit(net);net.TextTrimming=TextTrimming.CharacterEllipsis;
        net.IsHitTestVisible=mNet.IsHitTestVisible=true;net.ToolTip=mNet.ToolTip=name;
        double sx=Canvas.GetLeft(net)+net.DesiredSize.Width+14;
        Canvas.SetLeft(signalIcon,sx);Canvas.SetLeft(signal,sx+23);
        badge.Background=C(alert?"#403632":"#163C3C");mode.Foreground=mDot.Background=C(accent);
        mode.Text=state;description.Text=detail;
        mMode.Text=p.Deadline>0?"切换 "+Dur(p.Deadline-Clock.Now):state=="保护期"?"保护 "+Dur(p.Remaining(Clock.Now)):state;
        mMode.IsHitTestVisible=true;
        if(!Object.Equals(mMode.ToolTip,detail))mMode.ToolTip=detail;
        RenderTraffic();
        rule.Text=String.Format("< {0} Kbps · {1} 秒    或    < 100 Kbps · {2} 秒",p.Limit,p.SlowSeconds,p.SevereSeconds);
        rule.FontSize=p.Limit>999||p.SlowSeconds>99?13:15;
        ruleExtra.Text=p.RequireFault?"断流迹象 + 连续两轮双站异常，倒计时 10 秒":"仅按低流量触发，倒计时 10 秒";
        bool has=p.RequireFault&&health!=null;
        diagnosis.Text=!p.RequireFault?"已关闭双站检测":!has?testing?"正在检测…":"按需检测，暂无异常记录":
            "百度 "+Health.Ms(health.X)+"        微软 "+Health.Ms(health.Y);
        diagnosticTime.Text=has?(testing?"正在复测":Dur(Clock.Now-lastProbe)+"前更新"):"切换后仍会验证目标网络";
        latest.Text=!Store.Persistent?"临时模式 · 请将程序移动到 C 盘以外的可写目录以保存设置":Store.Error?"请检查数据目录，部分记录可能未保存":eventText;
    }
    Viewbox signalIcon;
    static void AutomationPropertiesSet(Button b,string s){System.Windows.Automation.AutomationProperties.SetName(b,s);}
}
}
