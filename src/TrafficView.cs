using System;
using System.Windows;
using System.Windows.Controls;

namespace OfficeWifi {
public partial class MonitorApp {
    bool aiView;
    bool? drawnView;
    TextBlock trafficHeading,aiCount,aiSmallCount,aiBytesDown,aiBytesUp,aiPeriod,aiHint;
    FrameworkElement aiDownIcon,aiUpIcon;
    Button wifiTab,aiTab,smallWifiTab,smallAiTab;
    const string ScopeTip="仅统计 FlClash 识别的 ChatGPT、OpenAI API、静态资源与文件连接。\n箭头表示近 60 秒内观测到的下载和上传量。短连接和未经过 FlClash 的流量可能漏计。";
    void BuildTrafficBar(Canvas a,bool small){
        double left=small?15:43,top=small?46:198,w=small?214:245,h=small?30:34,first=small?91:103;
        Box(a,left,top,w,h,10,"#101B2B","#304157");
        var wifi=ActionButton(a,left+3,top+3,first,h-6,"","全部 Wi-Fi","显示整张 Wi-Fi 网卡的收发速率    Ctrl+G",()=>SelectTraffic(false),"Transparent",Dim,12);
        var aiFilter=ActionButton(a,left+first+4,top+3,w-first-7,h-6,"","GPT / OpenAI","仅查看 GPT / OpenAI 流量    Ctrl+G\n"+ScopeTip,()=>SelectTraffic(true),"Transparent",Dim,12);
        if(small){
            smallWifiTab=wifi;smallAiTab=aiFilter;
            aiSmallCount=Label(a,230,52,78,"",11,Dim,true);
            aiSmallCount.TextAlignment=TextAlignment.Right;
            aiSmallCount.IsHitTestVisible=true;
        }else{
            wifiTab=wifi;aiTab=aiFilter;
            aiHint=Label(a,302,206,402,"",12,Dim);
            aiHint.TextAlignment=TextAlignment.Right;
            aiCount=Label(a,292,206,130,"",12,Text,true);
            aiCount.TextAlignment=TextAlignment.Right;
            aiPeriod=Label(a,436,206,66,"近 60 秒",12,Grey);
            aiDownIcon=At(a,Symbol("down",Mint,13),502,208);
            aiBytesDown=Label(a,521,206,85,"",12,Mint,true);
            aiUpIcon=At(a,Symbol("up",Lilac,13),611,208);
            aiBytesUp=Label(a,630,206,79,"",12,Lilac,true);
            var hit=Box(a,297,198,412,34,0,"Transparent");
            hit.ToolTip=ScopeTip;
            Box(a,45,241,661,1,0,Line);
        }
    }
    void SelectTraffic(bool scoped){
        if(ended)return;
        aiView=scoped;
        if(!preview){Remember();SaveView();}
        RenderTraffic();
    }
    void PaintTrafficTab(Button button,bool selected,bool chat,bool small){
        button.Background=C(selected?"#214844":"Transparent");
        string fg=selected?Mint:Dim;
        string name=chat?"GPT / OpenAI":"全部 Wi-Fi";
        Content(button,small?"":chat?"pulse":"wifi",name,fg,small?12:13,14);
        AutomationPropertiesSet(button,name+(selected?"，当前显示":"，切换折线图"));
    }
    string AiMessage(){
        if(!opt.Enabled)return "FlClash 联动已关闭";
        if(!last.Ready)return "等待指定 Wi-Fi";
        if(busy)return "正在切换 Wi-Fi";
        if(locked||trafficIdle)return "空闲保护中";
        if(snap==null){
            if(offline.Contains("正在"))return "正在读取本机状态";
            if(offline.Contains("控制器")||offline.Contains("认证"))return offline;
            return "FlClash 未连接";
        }
        if(ai.NoHost)return "连接缺少可识别的域名";
        if(!ai.HaveRate)return "正在采样…";
        return "";
    }
    static string ByteSize(double n){
        if(n<1024)return n.ToString("0")+" B";
        if(n<1048576)return (n/1024).ToString("0.#")+" KB";
        if(n<1073741824)return (n/1048576).ToString("0.##")+" MB";
        return (n/1073741824).ToString("0.##")+" GB";
    }
    string PlotNumber(double rate){
        if(aiView&&rate>0&&rate<1)return Math.Max(1,Math.Round(rate*1000)).ToString("0");
        if(aiView&&rate>=1&&rate<100)return rate.ToString(rate<10?"0.##":"0.#");
        return Number(rate);
    }
    string PlotUnit(double rate){return aiView&&rate>0&&rate<1?"bps":Unit(rate);}
    string PlotRate(double rate){return PlotNumber(rate)+" "+PlotUnit(rate);}
    void SetReadout(TextBlock value,TextBlock unit,double rate,bool available){
        value.Text=available?PlotNumber(rate):"—";
        unit.Text=available?PlotUnit(rate):"";
        Fit(value);
        Canvas.SetLeft(unit,Math.Ceiling(Canvas.GetLeft(value)+value.DesiredSize.Width+6));
    }
    void RenderTraffic(){
        if(drawnView!=aiView){
            PaintTrafficTab(wifiTab,!aiView,false,false);PaintTrafficTab(aiTab,aiView,true,false);
            PaintTrafficTab(smallWifiTab,!aiView,false,true);PaintTrafficTab(smallAiTab,aiView,true,true);
            drawnView=aiView;
        }
        string status=AiMessage();
        bool ready=status=="";
        bool unseen=ready&&ai.Count==0&&ai.Downloaded==0&&ai.Uploaded==0;
        if(unseen)status="未发现匹配连接";
        string count=ai.Count+" 条连接";
        bool haveTotals=ready&&!unseen;
        var visible=haveTotals?Visibility.Visible:Visibility.Collapsed;
        aiCount.Visibility=aiPeriod.Visibility=aiBytesDown.Visibility=aiBytesUp.Visibility=aiDownIcon.Visibility=aiUpIcon.Visibility=visible;
        aiHint.Text=haveTotals?"":aiView?"仅统计 FlClash 可识别的流量":"GPT / OpenAI  ·  "+status;
        aiCount.Text="OpenAI  ·  "+count;
        aiSmallCount.Text=haveTotals?count:unseen?"暂无匹配":!opt.Enabled?"联动已关":!last.Ready?"等待 Wi-Fi":trafficIdle?"空闲保护":snap==null?"未连接":ai.NoHost?"域名未知":"采样中";
        aiSmallCount.Foreground=C(haveTotals?Mint:Dim);
        aiBytesDown.Text=ByteSize(ai.Downloaded);aiBytesUp.Text=ByteSize(ai.Uploaded);
        aiSmallCount.ToolTip=(haveTotals?"OpenAI  ·  "+count+"   ↓ "+aiBytesDown.Text+"   ↑ "+aiBytesUp.Text:status)+"\n"+ScopeTip;
        trafficHeading.Text=aiView?"GPT / OpenAI 总速率":"Wi-Fi 总速率";
        double r=aiView?ai.Rx:rx,t=aiView?ai.Tx:tx;
        bool available=aiView?haveTotals:last.Ready&&!busy;
        SetReadout(total,units,r+t,available);
        SetReadout(mRx,mRxUnit,r,available);SetReadout(mTx,mTxUnit,t,available);
        rxText.Text=available?PlotRate(r):"—";txText.Text=available?PlotRate(t):"—";
        string message=aiView?status:busy?"正在切换 Wi-Fi":!last.Ready?"等待 Wi-Fi 连接":down.Count<2?"正在采样…":"";
        DrawPlot(widget?spark:chart,widget,message);
    }
}
}
