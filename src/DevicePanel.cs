using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OfficeWifi {
public partial class MonitorApp {
    readonly ReleaseState releases=Store.Load<ReleaseState>(Releases.Cache);
    bool checking;
    long reviewAt=UsageInfo.Now+8;
    Button versionButton;
    Action refreshRelease;
    void ReleaseBadge(){
        if(versionButton==null)return;
        bool newer=releases.Available();
        string text=newer?"有新版":"v"+Releases.Installed.ToString(3);
        Content(versionButton,"",text,newer?Mint:Dim,12);
        versionButton.ToolTip="设备与更新  ·  v"+Releases.Installed+(newer?"  →  "+releases.Latest:"");
    }
    void ReleaseTick(){
        if(preview||ended||checking)return;
        if(refreshRelease!=null)refreshRelease();
        long now=UsageInfo.Now;
        if(!Store.Persistent||!DeviceConfig.Current.AutoUpdates||now<reviewAt)return;
        reviewAt=now+60;
        if(releases.Due(now,false)){
            try{if(NetworkInterface.GetIsNetworkAvailable()){CheckRelease(false);return;}}catch{}
        }
        AnnounceRelease();
    }
    void AnnounceRelease(){
        if(!releases.ShouldNotify()||ended||locked||noticeWindow!=null||!Native.Active())return;
        releases.Notified=releases.Latest;
        Store.Save(Releases.Cache,releases);
        Notify("双网助手 "+releases.Latest+" 已发布","在“设备与更新”中查看正式版。当前版本仍可继续使用。");
    }
    async void CheckRelease(bool manual){
        if(checking||ended||preview||!releases.Due(UsageInfo.Now,manual))return;
        if(!manual&&(!Store.Persistent||!DeviceConfig.Current.AutoUpdates))return;
        releases.Attempt=UsageInfo.Now;
        releases.Issue="上次检查未完成";
        if(!Store.Save(Releases.Cache,releases)){
            releases.Issue="无法保存检查时间，已跳过联网";return;
        }
        checking=true;
        if(refreshRelease!=null)refreshRelease();
        try{
            releases.Latest=await Task.Run(()=>Releases.Latest());
            releases.Issue="";
        }catch(Offline e){releases.Issue=e.Message;}
        catch(OperationCanceledException){releases.Issue="连接 GitHub 超时";}
        catch{releases.Issue="未能连接 GitHub";}
        finally{
            checking=false;
            if(!ended){
                if(manual&&refreshRelease!=null&&releases.Available()&&releases.Issue=="")releases.Notified=releases.Latest;
                Store.Save(Releases.Cache,releases);
                ReleaseBadge();
                if(refreshRelease!=null)refreshRelease();
                if(DeviceConfig.Current.AutoUpdates)AnnounceRelease();
            }
        }
    }
    static void NetworkMenu(Button anchor,IEnumerable<string> choices,Action<string> select){
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom,
            MinWidth=220,MaxHeight=260,Background=C("#1D2B40"),BorderBrush=C("#435470"),Foreground=C(Text),FontFamily=Font};
        foreach(string name in choices){
            string value=name;
            var row=new MenuItem{Header=new TextBlock{Text=name,FontSize=14,MaxWidth=340,TextTrimming=TextTrimming.CharacterEllipsis},
                Padding=new Thickness(10,7,12,7),ToolTip=name};
            row.Click+=(s,e)=>select(value);menu.Items.Add(row);
        }
        menu.IsOpen=true;
    }
    void DevicePanel(){
        if(ended||editing||busy||working||smart.Committing)return;
        var cfg=DeviceConfig.Current;
        editing=true;Reset();
        var page=new Canvas();
        var dialog=PanelWindow("设备与更新",page,550,504);
        var lists=new List<List<string>>();
        string issue="";
        if(preview)lists.Add(new List<string>{Policy.A,Policy.B});
        else try{lists=Native.Saved();}catch(Exception e){issue=e.Message;}
        var names=lists.SelectMany(x=>x).Where(Policy.Valid).Distinct().OrderBy(x=>x).ToList();
        var pair=Policy.Configured?new[]{Policy.A,Policy.B}:DeviceConfig.Suggest(names);
        Box(page,25,70,500,161,15,"#1D2B40","#35465D");
        At(page,Symbol("wifi",Mint,17),44,89);
        Label(page,69,85,360,"允许切换的 Wi-Fi",15,Text,true);
        Label(page,45,115,180,"网络 A",12,Dim);
        Label(page,289,115,180,"网络 B",12,Dim);
        var msg=Label(page,45,191,460,"",12,Dim);
        Button save=null;
        var fields=new Button[2];
        Action refresh=()=>{
            for(int i=0;i<2;i++){
                var field=fields[i];string n=pair[i];
                var caption=new TextBlock{Text=n==""?"选择网络":n,FontFamily=Font,FontSize=14,Foreground=C(n==""?Dim:Text),
                    Width=154,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
                var content=new StackPanel{Orientation=Orientation.Horizontal};
                content.Children.Add(caption);content.Children.Add(Symbol("next",Grey,13));
                field.Content=content;field.IsEnabled=names.Count>0;
                field.ToolTip=n==""?"选择已保存的网络":n;
                AutomationPropertiesSet(field,(i==0?"网络 A ":"网络 B ")+n);
            }
            bool validPair=pair[0]!=""&&pair[1]!=""&&pair[0]!=pair[1]&&lists.Any(l=>l.Contains(pair[0])&&l.Contains(pair[1]));
            msg.Text=issue!=""?issue:names.Count<2?"请先用同一块网卡在 Windows 中保存两个 Wi-Fi。":
                pair[0]==""||pair[1]==""?"从 Windows 已保存的网络中选择两个，助手不读取密码。":
                !validPair?"请选择同一块网卡上两个不同的已保存网络。":
                !Policy.Configured?"确认选择后开始监控，保存时不会立即切网。":"仅在这两个网络间切换。更改选择后请点击保存。";
            msg.Foreground=C(validPair?Dim:Amber);msg.ToolTip=msg.Text;msg.IsHitTestVisible=true;
            save.IsEnabled=validPair;
        };
        for(int i=0;i<2;i++){
            int index=i;
            fields[i]=ActionButton(page,i==0?44:288,137,218,40,"","","选择网络",
                ()=>NetworkMenu(fields[index],names,n=>{pair[index]=n;refresh();}),"#2A3C55");
        }
        At(page,Symbol("swap",Dim,14),268,150);
        Label(page,27,251,220,"版本更新",16,Text,true);
        Label(page,107,255,175,"当前  v"+Releases.Installed,13,Dim);
        var auto=ActionButton(page,381,243,143,34,"","","每天自动检查一次 GitHub 正式版",()=>{
            cfg.AutoUpdates=!cfg.AutoUpdates;
            if(!DeviceConfig.Save()){cfg.AutoUpdates=!cfg.AutoUpdates;MessageBox.Show(dialog,"无法保存设置，请检查数据目录。","版本更新");}
            reviewAt=0;refreshRelease();
        });
        var status=Label(page,27,289,493,"",13,Dim);
        var check=ActionButton(page,26,321,110,34,"","立即检查","向 GitHub 查询最新正式版",()=>CheckRelease(true),ButtonFill,Text,13);
        ActionButton(page,146,321,166,34,"","查看 GitHub 发布页  ›","用默认浏览器打开正式版发布页",()=>{
            try{Process.Start(new ProcessStartInfo(Releases.Page){UseShellExecute=true});}
            catch{MessageBox.Show(dialog,Releases.Page,"请在浏览器打开");}
        },"#302F50",Lilac,13);
        Label(page,325,329,201,"只检查版本，不自动安装",12,Grey).TextAlignment=TextAlignment.Right;
        refreshRelease=()=>{
            bool enabled=Store.Persistent&&cfg.AutoUpdates;
            Content(auto,"",enabled?"每日检查已开":"每日检查已关",enabled?Mint:Dim,13);
            auto.IsEnabled=Store.Persistent;
            status.Text=checking?"正在检查 GitHub 正式版…":(releases.Describe()+
                (releases.Attempt>0?"    ·    上次检查  "+UsageInfo.Date(releases.Attempt):""));
            status.Foreground=C(checking?Dim:!String.IsNullOrEmpty(releases.Issue)?Amber:releases.Available()?Mint:Dim);
            check.IsEnabled=!checking&&releases.Due(UsageInfo.Now,true);
            check.ToolTip=check.IsEnabled?"检查最新正式版":"两次检查至少间隔 60 秒";
        };
        Box(page,26,378,498,1,0,Line);
        Label(page,27,396,91,"数据目录",13,Text,true);
        string path=preview?"程序目录下的 NetworkAssistantData":Store.Persistent?Store.Root:"临时模式 · 未找到 C 盘以外的可写目录，退出后设置失效";
        var location=Label(page,105,396,416,path,12,Store.Persistent?Dim:Amber);location.ToolTip=path;location.IsHitTestVisible=true;
        ActionButton(page,310,443,91,37,"","关闭","关闭",()=>dialog.Close(),ButtonFill,Text,13);
        save=ActionButton(page,412,443,112,37,"","保存网络","应用 Wi-Fi 选择，保留已有冷却时间",()=>{
            string a=cfg.First,b=cfg.Second;
            cfg.First=pair[0];cfg.Second=pair[1];
            if(!DeviceConfig.Save()){cfg.First=a;cfg.Second=b;msg.Text="保存失败，请检查数据目录。";msg.Foreground=C(Amber);return;}
            if(a!=pair[0]||b!=pair[1]){
                Policy.Configure(pair[0],pair[1]);NetworkChanged("");last=new Sample();
                valid=false;previous=rx=tx=0;checkedAt=-500;health=null;down.Clear();up.Clear();
                p.Wait(Clock.Now,15);Record("已保存双网选择");
            }
            dialog.Close();
        },Mint,Dark,13);
        try{
            refresh();refreshRelease();
            if(preview)ImageOf(page,"device");else dialog.ShowDialog();
        }finally{editing=false;refreshRelease=null;Reset();if(!preview&&!ended)Poll();}
    }
}
}
