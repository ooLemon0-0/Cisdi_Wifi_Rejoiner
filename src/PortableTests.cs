using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using OfficeWifi;
class PortableTests {
    public static void Run(Action<string,bool> ok){
        string alt=@"F:\data\user",home=@"D:\移动 目录\tools";
        var others=new[]{alt};
        ok("portable paths recognize non-C drives",Portable.Allowed(home)&&!Portable.Allowed(@"C:\demo")&&!Portable.Allowed(@"c:/demo")&&
            !Portable.Allowed(@"..\data")&&!Portable.Allowed(@"\\server\share"));
        ok("prefer executable location",Portable.Choose(null,home,others,x=>true)==home);
        ok("custom path has priority",Portable.Choose(alt,home,new string[0],x=>true)==alt);
        ok("read-only folder falls back",Portable.Choose(null,home,others,x=>x==alt)==alt);
        ok("explicit path never silently redirected",Portable.Choose(@"C:\test",home,others,x=>true)==null&&Portable.Choose(home,home,others,x=>x==alt)==null);
        ok("memory only if no usable drive",Portable.Choose(null,@"C:\app",others,x=>false)==null);
        ok("memory mode suppresses reads and writes",Memory());
        ok("no Wi-Fi implicitly enabled",!Policy.Configure("","")&&!Policy.Configured&&Policy.Other("")=="");
        ok("reject unsafe profiles",!Policy.Configure("x","x")&&!Policy.Valid("a\nb")&&!Policy.Valid("其他网络")&&!Policy.Valid(new string('汉',11)));
        ok("case sensitive SSIDs and short names",Policy.Configure("a","A")&&Policy.Other("A")=="a"&&DeviceConfig.Compact("A")=="A");
        ok("unicode labels",Policy.Configure("上海-来宾","上海-办公")&&DeviceConfig.Compact("上海-办公")=="办公");
        ok("unique suggestion",DeviceConfig.Suggest(new[]{"Lab-WiFi","Lab-VIP","Guest"})[1]=="Lab-VIP");
        ok("ambiguous pairs not suggested",DeviceConfig.Suggest(new[]{"Lab-WiFi","Lab-VIP","B-WiFi","B-VIP"})[0]=="");
        Policy.Configure("Office-WiFi","Office-VIP");
        ok("alternate local controller ports",Endpoint.LocalPort("127.0.0.1:8081")==8081&&Endpoint.LocalPort("127.0.0.1:65535")==65535);
        ok("block wildcard, malformed and remote listeners",new[]{"localhost:9090","0.0.0.0:9090","127.0.0.1:9090@x","192.168.1.1:9090","127.0.0.1:0","127.0.0.1:65536","127.0.0.1: +80"}.All(v=>Endpoint.LocalPort(v)==0));
        ok("new user has no subscription permission",!DeviceConfig.Bound&&!QuotaSource.Approved(new Uri("https://example.org")));
        ok("deny loopback and literal subscription addresses",!QuotaSource.Suitable(new Uri("https://127.0.0.1"))&&!QuotaSource.Suitable(new Uri("https://localhost"))&&!QuotaSource.Suitable(new Uri("https://192.168.0.25")));
        var cfg=DeviceConfig.Current;
        cfg.ApprovedHost=Store.Id("example.org");cfg.ApprovedProfile="fixture";cfg.ApprovedDevice="another device";
        ok("copied consent invalidated",!DeviceConfig.Bound);
        cfg.ApprovedDevice=DeviceConfig.LocalId;
        ok("only consented hostname",QuotaSource.Approved(new Uri("https://example.org"))&&!QuotaSource.Approved(new Uri("https://elsewhere.example.org")));
        DeviceConfig.Current=new DeviceConfig();
        string result=Releases.Stable("{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v3.10.2\",\"html_url\":\"https://example.org\"}");
        ok("numeric release order",Releases.Parse(result)>Releases.Parse("3.9.9"));
        ok("release link fixed independently of API",Releases.Page=="https://github.com/ooLemon0-0/Cisdi_Wifi_Rejoiner/releases/latest");
        ok("draft, preview and incomplete releases ignored",Releases.Stable("{\"draft\":true,\"prerelease\":false,\"tag_name\":\"v6.4.3\"}")==""&&Releases.Stable("{\"draft\":false,\"prerelease\":true,\"tag_name\":\"v6.4.3\"}")==""&&Releases.Stable("{}")=="");
        ok("invalid tags rejected",new[]{"v3.3","v3.4.0-beta","v3.4.0+build","v5.0.0\n","4.0.0/","v0.00.0","V39999.1.1","v99999999.0.0"}.All(x=>Releases.Parse(x)==null));
        var state=new ReleaseState{Latest="v"+Releases.Installed};
        long now=UsageInfo.Now;
        ok("current release does not notify",!state.ShouldNotify()&&state.Due(now,false));
        state.Attempt=now;state.Latest="v99.10.4";state.Issue="timeout";
        ok("daily check throttled even on failure",!state.Due(now-1,false)&&!state.Due(now+86399,false)&&state.Due(now+86400,false));
        ok("manual retry cooldown",!state.Due(now+59,true)&&state.Due(now+60,true));
        ok("new version notifies",state.ShouldNotify());
        state.Notified=state.Latest;
        var restored=Store.Codec().Deserialize<ReleaseState>(Store.Codec().Serialize(state));
        ok("notification deduplication survives restart",!restored.ShouldNotify()&&!restored.Due(now+5,false));
    }
    static bool Memory(){
        bool previous=Store.Demo;
        string name="test-"+Guid.NewGuid().ToString("N")+".json";
        try{
            Store.Demo=false;Store.Persistent=false;
            return Store.Save(name,new Options{Guard=false})&&!File.Exists(Store.FileAt(name))&&
                Store.Load<Options>(name).Guard&&Store.NodeBytes()==0&&Store.LogBytes()==0;
        }finally{Store.Demo=previous;Store.Persistent=true;}
    }
}
