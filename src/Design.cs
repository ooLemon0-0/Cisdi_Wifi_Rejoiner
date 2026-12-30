using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using System.Windows.Media.Effects;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using Forms=System.Windows.Forms;
using Path=System.Windows.Shapes.Path;
using Brush=System.Windows.Media.Brush;

namespace OfficeWifi {
public partial class MonitorApp {
    const string Mint="#64E9C1",Lilac="#B6A1FF",Text="#F3F6FF",Dim="#A4AEC4",Grey="#808EA8",Line="#2D384E",ButtonFill="#263248",Amber="#FFD287",Dark="#0D1724";
    static readonly FontFamily Font=new FontFamily("Segoe UI, Microsoft YaHei UI");
    static Color Col(string hex){return (Color)ColorConverter.ConvertFromString(hex);}
    static SolidColorBrush C(string hex){var b=new SolidColorBrush(Col(hex));b.Freeze();return b;}
    static LinearGradientBrush Fade(string a,string b,double deg=90){return new LinearGradientBrush(Col(a),Col(b),deg);}
    static T At<T>(Canvas parent,T e,double x,double y) where T:UIElement{
        Canvas.SetLeft(e,x);Canvas.SetTop(e,y);parent.Children.Add(e);return e;
    }
    static Border Box(Canvas panel,double x,double y,double w,double h,double r,string fill,string stroke=null){
        return At(panel,new Border{Width=w,Height=h,Background=C(fill),CornerRadius=new CornerRadius(r),BorderBrush=stroke==null?null:C(stroke),BorderThickness=new Thickness(stroke==null?0:1)},x,y);
    }
    static TextBlock Label(Canvas host,double x,double y,double w,string text,double size,string color=Text,bool strong=false){
        var t=new TextBlock{FontFamily=Font,FontSize=size,Width=w,Foreground=C(color),Text=text,FontWeight=strong?FontWeights.SemiBold:FontWeights.Normal,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis,IsHitTestVisible=false};
        return At(host,t,x,y);
    }
    static readonly Dictionary<string,string> icons=new Dictionary<string,string>{
        {"wifi","M2,8 Q12,-1 22,8 M5.6,12 Q12,6 18.4,12 M9,16 Q12,13.2 15,16 M12,20 L12.01,20"},
        {"widget","M4,3 H20 Q22,3 22,5 V19 Q22,21 20,21 H4 Q2,21 2,19 V5 Q2,3 4,3 M12,11 H18 V17 H12 Z"},
        {"window","M3,9 V3 H9 M15,3 H21 V9 M21,15 V21 H15 M9,21 H3 V15 M15,9 L21,3 M3,21 L9,15"},
        {"gear","M4,6 H10 M15,6 H20 M4,17 H14 M19,17 H20 M15,6 A2.5,2.5 0 1 1 10,6 A2.5,2.5 0 1 1 15,6 M19,17 A2.5,2.5 0 1 1 14,17 A2.5,2.5 0 1 1 19,17"},
        {"minus","M5,12 H19"},{"close","M5,5 L19,19 M19,5 L5,19"},
        {"pause","M8,5 V19 M16,5 V19"},{"play","M6,4 L19,12 L6,20 Z"},
        {"swap","M3,8 H20 L15,3 M21,16 H4 L9,21"},
        {"refresh","M20,9 A8.5,8.5 0 1 0 20,15 M20,3 V9 H14"},
        {"history","M3,11 A9,9 0 1 1 5,18 M3,4 V11 H9 M12,7 V12 L16,14"},
        {"down","M12,3 V20 M5,13 L12,20 L19,13"},{"up","M12,21 V4 M5,11 L12,4 L19,11"},
        {"pin","M6,3 H18 M8,3 L7,11 L4,14 V15 H20 V14 L17,11 L16,3 M12,15 V22"},
        {"next","M9,5 L16,12 L9,19"},{"signal","M4,18 V20 M9,14 V20 M14,10 V20 M19,5 V20"},
        {"check","M4,12 L10,18 L20,6"},{"pulse","M2,13 H6 L10,4 L14,20 L18,11 H22"},
        {"hide","M4,6 L12,14 L20,6 M5,19 H19"}
    };
    static Viewbox Symbol(string icon,string color,double size){
        var panel=new Canvas{Width=24,Height=24};
        var path=new Path{Data=Geometry.Parse(icons[icon]),Stroke=C(color),StrokeThickness=icon=="pause"||icon=="signal"?3.2:icon=="wifi"?2.6:2,StrokeLineJoin=PenLineJoin.Round,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        panel.Children.Add(path);return new Viewbox{Width=size,Height=size,Child=panel,VerticalAlignment=VerticalAlignment.Center};
    }
    static readonly ControlTemplate buttonTemplate=(ControlTemplate)XamlReader.Parse(
        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>"+
        "<Border Name='plate' Background='{TemplateBinding Background}' CornerRadius='9' BorderThickness='1' BorderBrush='Transparent'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>"+
        "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='plate' Property='BorderBrush' Value='#70BCFFF0'/><Setter TargetName='plate' Property='Opacity' Value='.85'/></Trigger>"+
        "<Trigger Property='IsPressed' Value='True'><Setter Property='Opacity' Value='.68'/></Trigger>"+
        "<Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='plate' Property='BorderBrush' Value='#CDF8FF'/></Trigger>"+
        "<Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='.42'/></Trigger></ControlTemplate.Triggers></ControlTemplate>");
    static readonly Style scrollStyle=(Style)XamlReader.Parse(
        "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ScrollBar'>"+
        "<Setter Property='Width' Value='10'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ScrollBar'>"+
        "<Border Background='#162133' CornerRadius='5'><Track Name='PART_Track' Orientation='Vertical' IsDirectionReversed='True'>"+
        "<Track.DecreaseRepeatButton><RepeatButton Command='ScrollBar.PageUpCommand' Opacity='0' Focusable='False'/></Track.DecreaseRepeatButton>"+
        "<Track.Thumb><Thumb MinHeight='22'><Thumb.Template><ControlTemplate TargetType='Thumb'><Border Background='#536681' CornerRadius='4' Margin='1'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>"+
        "<Track.IncreaseRepeatButton><RepeatButton Command='ScrollBar.PageDownCommand' Opacity='0' Focusable='False'/></Track.IncreaseRepeatButton>"+
        "</Track></Border></ControlTemplate></Setter.Value></Setter></Style>");
    static void Skin(ScrollViewer v){v.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)]=scrollStyle;}
    static void Content(Button btn,string icon,string text,string color=Text,double size=14,double iconSize=17){
        var panel=new StackPanel{Orientation=Orientation.Horizontal};
        if(icon!="")panel.Children.Add(Symbol(icon,color,iconSize));
        if(text!="")panel.Children.Add(new TextBlock{Text=text,FontFamily=Font,FontWeight=FontWeights.SemiBold,FontSize=size,VerticalAlignment=VerticalAlignment.Center,Foreground=C(color),Margin=new Thickness(icon==""?0:7,0,0,0)});
        btn.Content=panel;
    }
    static Button ActionButton(Canvas host,double x,double y,double w,double h,string icon,string text,string tip,Action click,string fill=ButtonFill,string fg=Text,double size=14,double iconSize=17){
        var b=new Button{Width=w,Height=h,ToolTip=tip,Background=C(fill),Template=buttonTemplate,Cursor=Cursors.Hand,Focusable=true};
        Content(b,icon,text,fg,size,iconSize);
        AutomationProperties.SetName(b,tip);
        b.Click+=(s,e)=>click();return At(host,b,x,y);
    }
    static string Number(double speed){
        if(speed>=1000000)return (speed/1000000).ToString("0.00");
        if(speed>=1000)return (speed/1000).ToString(speed>=100000?"0.0":"0.00");
        return Math.Floor(Math.Max(0,speed)).ToString("0");
    }
    static string Unit(double speed){return speed>=1000000?"Gbps":speed>=1000?"Mbps":"Kbps";}
    static string Rate(double speed){return Number(speed)+" "+Unit(speed);}
    static void Fit(TextBlock t){
        t.Width=double.NaN;t.TextTrimming=TextTrimming.None;
        t.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
    }
    static void Drag(Window w,Canvas root,Action done){
        root.MouseLeftButtonDown+=(s,e)=>{
            if(e.ButtonState!=MouseButtonState.Pressed)return;
            var v=e.OriginalSource as DependencyObject;
            while(v!=null&&v!=root){if(v is Button||v is TextBox||v is CheckBox||v is ComboBox||v is ScrollViewer)return;v=VisualTreeHelper.GetParent(v);}
            e.Handled=true;try{w.DragMove();if(done!=null)done();}catch(InvalidOperationException){}
        };
    }
    static Border Shell(Canvas canvas,int r){
        var frame=new Border{Background=Fade("#192637","#101724",66),CornerRadius=new CornerRadius(r),BorderBrush=C("#39465B"),BorderThickness=new Thickness(1),Child=canvas};
        frame.Effect=new DropShadowEffect{ShadowDepth=4,Direction=270,Opacity=.34,BlurRadius=17,Color=Colors.Black};
        return frame;
    }
    static Window Blank(string title){
        var win=new Window{WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ResizeMode=ResizeMode.NoResize,Title=title,FontFamily=Font,WindowStartupLocation=WindowStartupLocation.Manual};
        TextOptions.SetTextFormattingMode(win,TextFormattingMode.Display);
        return win;
    }
    Window window;
    Canvas main,mini;
    Viewbox mainView,miniView;
    Point? posA,posB;
    bool switching;
    static Rect WorkArea(Point? pt){
        if(!pt.HasValue)return SystemParameters.WorkArea;
        var source=PresentationSource.CurrentSources.OfType<PresentationSource>().FirstOrDefault(s=>s.CompositionTarget!=null);
        var matrix=source==null?Matrix.Identity:source.CompositionTarget.TransformToDevice;
        if(source==null){using(var g=System.Drawing.Graphics.FromHwnd(IntPtr.Zero)){matrix.Scale(g.DpiX/96,g.DpiY/96);}}
        var p=matrix.Transform(pt.Value);var monitor=Forms.Screen.FromPoint(new System.Drawing.Point((int)p.X,(int)p.Y)).WorkingArea;
        matrix.Invert();return new Rect(matrix.Transform(new Point(monitor.Left,monitor.Top)),matrix.Transform(new Point(monitor.Right,monitor.Bottom)));
    }
    void Remember(){
        if(!window.IsVisible||window.WindowState!=WindowState.Normal||switching)return;
        Point pt=new Point(window.Left,window.Top);
        if(widget)posB=pt;else posA=pt;
    }
    void LoadView(){
        try{
            var a=Store.Load<Layout>(@"config\window.json");
            var cv=new PointConverter();
            if(!String.IsNullOrEmpty(a.Main))posA=(Point)cv.ConvertFromInvariantString(a.Main);
            if(!String.IsNullOrEmpty(a.Small))posB=(Point)cv.ConvertFromInvariantString(a.Small);
            pin=a.Pin;widget=a.Mini;aiView=a.OpenAiView;
            if(arrivedByUpdate){paused=a.PausedOnUpdate;startHidden=a.HiddenOnUpdate;}
        }catch{posA=posB=null;}
    }
    void SaveView(){
        if(preview)return;
        var cv=new PointConverter();
        Store.Save(@"config\window.json",new Layout{Mini=widget,Pin=pin,OpenAiView=aiView,PausedOnUpdate=leavingForUpdate&&paused,HiddenOnUpdate=leavingForUpdate&&!window.IsVisible,Main=posA.HasValue?cv.ConvertToInvariantString(posA.Value):"",Small=posB.HasValue?cv.ConvertToInvariantString(posB.Value):""});
    }
    static Point SafePoint(Point pt,Rect area,double width,double height){
        return new Point(Math.Max(area.Left,Math.Min(area.Right-width,pt.X)),Math.Max(area.Top,Math.Min(area.Bottom-height,pt.Y)));
    }
    void ArrangeView(){
        switching=true;
        var dest=widget?posB:posA;
        var bounds=WorkArea(dest);
        var page=widget?mini:main;
        double w=page.Width+26,h=page.Height+26;
        double scale=Math.Min(1,Math.Min(bounds.Width/w,bounds.Height/h));
        window.Content=widget?miniView:mainView;
        window.Width=Math.Floor(w*scale);window.Height=Math.Floor(h*scale);
        window.Topmost=widget&&pin;
        window.ShowInTaskbar=!widget;
        Point pt=dest??(widget?new Point(bounds.Right-window.Width-14,bounds.Bottom-window.Height-12):new Point(bounds.Left+(bounds.Width-window.Width)/2,bounds.Top+(bounds.Height-window.Height)/2));
        pt=SafePoint(pt,bounds,window.Width,window.Height);window.Left=pt.X;window.Top=pt.Y;
        switching=false;Render();
    }
    void SwitchView(){
        if(editing||ended)return;
        Remember();widget=!widget;ArrangeView();Remember();SaveView();
    }
    Viewbox Wrap(Canvas page){
        var shell=Shell(page,19);
        shell.Margin=new Thickness(12);
        return new Viewbox{Child=shell,Stretch=Stretch.Uniform};
    }
    void CreateWindow(){
        window=Blank("双网助手");main=new Canvas{Width=752,Height=696,Background=Brushes.Transparent};
        mini=new Canvas{Width=324,Height=306,Background=Brushes.Transparent};
        BuildMain();BuildMini();
        mainView=Wrap(main);miniView=Wrap(mini);
        foreach(var page in new[]{main,mini})Drag(window,page,()=>{
            var dest=SafePoint(new Point(window.Left,window.Top),WorkArea(new Point(window.Left+window.Width/2,window.Top+window.Height/2)),window.Width,window.Height);
            window.Left=dest.X;window.Top=dest.Y;Remember();SaveView();
        });
        window.StateChanged+=(s,e)=>{if(window.WindowState==WindowState.Minimized)window.Hide();};
        window.PreviewKeyDown+=(s,e)=>{
            if(e.Key==Key.M&&Keyboard.Modifiers==ModifierKeys.Control){SwitchView();e.Handled=true;}
            else if(e.Key==Key.G&&Keyboard.Modifiers==ModifierKeys.Control){SelectTraffic(!aiView);e.Handled=true;}
            else if(e.Key==Key.Escape){HideToTray();e.Handled=true;}
        };
        var menu=new ContextMenu();
        Action<string,Action> option=(title,act)=>{var item=new MenuItem{Header=title};item.Click+=(s,e)=>act();menu.Items.Add(item);};
        option("展开主窗口",SwitchView);option("节点管理",NodesPanel);option("切换设置",Settings);option("设备与更新",DevicePanel);option("查看记录",History);
        option("收起到托盘",HideToTray);option("退出双网助手",()=>window.Close());mini.ContextMenu=menu;
    }
    void HideToTray(){Remember();SaveView();ai.Clear();window.Hide();}
}
}
