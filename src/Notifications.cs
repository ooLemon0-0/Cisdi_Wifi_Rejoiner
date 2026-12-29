using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Runtime.InteropServices;

namespace OfficeWifi {
public partial class MonitorApp {
    Window noticeWindow;
    NodeNotice deferredNotice;
    double deferredUntil;
    const int GwlExStyle=-20,NoActivate=0x08000000,ToolWindow=0x80;
    [DllImport("user32.dll",EntryPoint="GetWindowLongW")]static extern int ReadStyle(IntPtr w,int key);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW")]static extern int WriteStyle(IntPtr w,int key,int value);

    static NodeNotice ExampleNotice(){
        return new NodeNotice(ChangeResult.Verified,"香港 03 · 专线","新加坡 02",0,126);
    }
    void OnNodeNotice(NodeNotice item){
        if(ended||preview)return;
        if(locked){deferredNotice=item;deferredUntil=Clock.Now+120;return;}
        ShowNodeNotice(item,false);
    }
    void NoticeSessionChanged(){
        if(locked){DismissNotice();return;}
        var pending=deferredNotice;deferredNotice=null;
        if(pending!=null&&Clock.Now<deferredUntil)OnNodeNotice(pending);
    }
    void DismissNotice(){
        var old=noticeWindow;noticeWindow=null;
        if(old!=null)old.Close();
    }
    static Canvas NoticeCard(NodeNotice n,bool demo,Action dismiss){
        bool success=n.Result==ChangeResult.Verified;
        bool back=n.Result==ChangeResult.Restored;
        string accent=success?Mint:Amber;
        var a=new Canvas{Width=394,Height=159,Background=Brushes.Transparent};
        Box(a,18,16,32,32,10,success?"#163F40":"#493A32");
        At(a,Symbol(success?"check":back?"swap":"pulse",accent,19),24.5,22.5);
        Label(a,61,20,280,demo?"通知预览 · 未实际切换":"FlClash   "+n.Title,16,Text,true);
        ActionButton(a,347,13,34,34,"close","","关闭通知",dismiss,"Transparent",Dim,12,16);
        Label(a,19,57,358,n.Detail,13,Dim);
        Box(a,19,86,356,1,0,Line);
        Label(a,19,98,65,back?"尝试过":"原节点",12,Grey);
        Label(a,85,96,290,Clean(back?n.Target:n.Origin),14,Dim);
        Label(a,19,125,65,success?"新节点":back?"已恢复":"候选",12,accent,true);
        Label(a,85,122,290,Clean(back?n.Origin:n.Target),15,accent,true);
        return a;
    }
    static Point NoticePoint(Rect area,Rect avoid,double width,double height){
        double x=area.Right-width-6,y=area.Bottom-height-5;
        if(!avoid.IsEmpty&&avoid.IntersectsWith(new Rect(x,y,width,height))){
            if(avoid.Top-height>=area.Top)y=avoid.Top-height;
            else if(avoid.Left-width>=area.Left)x=avoid.Left-width;
        }
        return SafePoint(new Point(x,y),area,width,height);
    }
    void ShowNodeNotice(NodeNotice n,bool demo){
        ShowCard("节点通知",n.Result==ChangeResult.Verified?10:15,close=>NoticeCard(n,demo,close),
            demo?"节点通知预览":"FlClash · "+n.Title,demo?"仅预览，未切换节点":n.Detail);
    }
    void ShowCard(string title,int seconds,Func<Action,Canvas> build,string systemTitle,string systemBody){
        if(ended||locked)return;
        try{
            DismissNotice();
            var w=Blank("双网助手 · "+title);
            w.ShowActivated=false;w.ShowInTaskbar=false;w.Topmost=!preview;w.Focusable=false;
            if(preview){w.Opacity=0;w.IsHitTestVisible=false;}
            // Apply only to this application's own new notification window.
            w.SourceInitialized+=(s,e)=>{
                var handle=new WindowInteropHelper(w).Handle;
                WriteStyle(handle,GwlExStyle,ReadStyle(handle,GwlExStyle)|NoActivate|ToolWindow);
            };
            var card=build(()=>w.Close());
            w.Content=Wrap(card);
            var center=new Point(window.Left+window.Width/2,window.Top+window.Height/2);
            var area=WorkArea(center);
            double scale=Math.Min(1,Math.Min(area.Width/(card.Width+26),area.Height/(card.Height+26)));
            w.Width=(card.Width+26)*scale;w.Height=(card.Height+26)*scale;
            var avoid=window.IsVisible&&widget?new Rect(window.Left,window.Top,window.Width,window.Height):Rect.Empty;
            var pt=NoticePoint(area,avoid,w.Width,w.Height);
            w.Left=pt.X;w.Top=pt.Y;
            var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(seconds)};
            timeout.Tick+=(s,e)=>{timeout.Stop();if(noticeWindow==w)w.Close();};
            w.Closed+=(s,e)=>{timeout.Stop();if(noticeWindow==w)noticeWindow=null;};
            noticeWindow=w;w.Show();timeout.Start();
        }catch{
            // Use only a generic message for system notification history.
            try{DismissNotice();}catch{}
            try{Notify(systemTitle,systemBody);}catch{}
        }
    }
    void PreviewNotifications(){
        Action<NodeNotice,string,bool> save=(n,file,demo)=>{
            var card=NoticeCard(n,demo,()=>{});
            var host=Wrap(card);ImageOf(card,file);GC.KeepAlive(host);
        };
        save(ExampleNotice(),"notice",false);
        save(new NodeNotice(ChangeResult.Verified,"香港 08 · 商务专线","东京 05",1830,95),"notice-slow",false);
        save(new NodeNotice(ChangeResult.Restored,"香港 03 · 专线","新加坡 02",-1),"notice-rollback",false);
        save(new NodeNotice(ChangeResult.Unconfirmed,"香港 03 · 专线","新加坡 02",-1),"notice-unknown",false);
        save(ExampleNotice(),"notice-demo",true);
        var area=new Rect(-1920,0,1920,1040);
        var avoid=new Rect(-355,785,350,245);
        var test=new Rect(NoticePoint(area,avoid,420,185),new Size(420,185));
        if(!area.Contains(test)||Rect.Intersect(avoid,test).Height>0)throw new Exception("Notice placement");
        // Exercise an invisible instance of our own WPF popup with the actual dismissal timer.
        var frame=new DispatcherFrame();
        var watch=System.Diagnostics.Stopwatch.StartNew();
        var guard=new DispatcherTimer{Interval=TimeSpan.FromSeconds(14)};
        guard.Tick+=(s,e)=>{frame.Continue=false;};
        ShowNodeNotice(ExampleNotice(),true);
        var popup=noticeWindow;
        if(popup==null||popup.IsActive||popup.ShowActivated||popup.ShowInTaskbar||popup.Opacity!=0)
            throw new Exception("Unexpected preview activation");
        var flags=ReadStyle(new WindowInteropHelper(popup).Handle,GwlExStyle);
        if((flags&NoActivate)==0||(flags&ToolWindow)==0)throw new Exception("Notice window styles");
        popup.Closed+=(s,e)=>{frame.Continue=false;};
        guard.Start();
        try{Dispatcher.PushFrame(frame);}finally{guard.Stop();}
        if(noticeWindow!=null||watch.Elapsed.TotalSeconds<9.9)throw new Exception("Notice timeout");
        System.IO.File.WriteAllText(Store.FileAt(@"work\notice-check.txt"),"Non-activating popup, hidden from taskbar. Closed after "+watch.Elapsed.TotalSeconds.ToString("0.00")+"s.");
    }
}
}
