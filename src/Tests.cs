using System;
using System.Threading;
using OfficeWifi;
public class Tests {
    static void Expect(string label,bool ok){
        if(!ok)throw new Exception("FAIL: "+label);
        Console.WriteLine("PASS "+label);
    }
    static int Sim(Policy p,int length,int rate,bool ok,bool enabled=true,int recover=0){
        p.Arm(1);
        for(int i=1;i<=length;i++){
            bool good=ok||recover>0&&i>=recover;
            if(p.Tick(i,1,rate,enabled))return i;
            if(p.ShouldProbe(i)){
                p.LastTest=i;
                p.Probe(i,new Health{X=good?48:-1,Y=-1});
            }
        }
        return 0;
    }
    public static int Main(string[] args){
        try{Run(args);return 0;}catch(Exception e){Console.Error.WriteLine(e.ToString());return 1;}
    }
    public static void Run(string[] args){
        if(args.Length>0&&args[0]=="--owner"){
            Console.WriteLine("FlClash core listener 7890 = "+Endpoint.Owned(7890)+" | 9090 = "+Endpoint.Owned());
            return;
        }
        if(args.Length>0&&args[0]=="--release"){
            Console.WriteLine("Latest GitHub release = "+Releases.Latest().GetAwaiter().GetResult());
            return;
        }
        Store.Demo=true;
        Policy.Configure("Office-WiFi","Office-VIP");
        if(args.Length>0&&args[0]=="--wifi"){
            Portable.Init(args);Store.Demo=false;DeviceConfig.Load();
            var s=Native.Read();
            Console.WriteLine("network="+s.Name+" signal="+s.Signal+" active="+Native.Active());
            Expect("connected company profile",s.Ready);Expect("both saved",Native.HasProfiles(s.Adapter));
            Thread.Sleep(1100);var n=Native.Read(s.Adapter);
            Expect("counters",n.Tx>=s.Tx&&n.Rx>=s.Rx);Console.WriteLine("Rx +"+(n.Rx-s.Rx)+" Tx +"+(n.Tx-s.Tx));
            return;
        }
        Expect("allow-list",Policy.Other("Office-WiFi")=="Office-VIP"&&Policy.Other("Office-VIP")=="Office-WiFi"&&Policy.Other("Office-Guest")==""&&Policy.Other("")=="");
        var idle=new Policy();bool tested=false;
        for(int i=1;i<2000;i++){idle.Tick(i,1,8,true);tested|=idle.ShouldProbe(i)||idle.Deadline!=0;}
        Expect("idle low traffic never probes or switches",!tested);
        Expect("low but alive",Sim(new Policy(),500,70,true)==0);
        Expect("offline low",Sim(new Policy(),80,440,false)==40);
        Expect("offline severe",Sim(new Policy(),80,90,false)==25);
        Expect("offline zero",Sim(new Policy(),80,0,false)==25);
        Expect("threshold exact",Sim(new Policy(),80,500,false)==0);
        Expect("locked or idle",Sim(new Policy(),500,10,false,false)==0);
        Expect("recovered before cutover",Sim(new Policy(),60,130,false,true,34)==0);
        Expect("traffic only",Sim(new Policy{RequireFault=false},60,210,true)==40);
        Expect("no short triggers",Sim(new Policy(),14,15,false)==0);
        var p=new Policy();Sim(p,20,75,false);
        Expect("countdown",p.Deadline>0);p.Tick(21,1,3000,true);
        Expect("traffic recovers",p.Low==0&&p.Deadline==0);
        Sim(p,20,80,false);p.Tick(22,4,25,true);Expect("suspend",p.Low==0&&p.Bad==0);
        p.Attempt(100,true);Expect("cooldown",p.Remaining(698)==2&&p.Remaining(701)==0);
        p.Attempt(720,true);Expect("hourly limit",p.Remaining(1350)>2300&&p.Remaining(3701)==0);
        p.Wait(4200,1800);Expect("failed cooldown",p.Remaining(5999)==1);
        Expect("fault thresholds",!new Health{X=12,Y=1900}.Failing&&new Health{X=-1,Y=1501}.Failing);
        Expect("invalid target blocked",Blocked("Public")&&Blocked("")&&Blocked(Policy.A));
        PortableTests.Run(Expect);
        TrafficTests.Run(Expect);
        PlanTests.Run(Expect);
        AdaptiveTests.Run(Expect);
        GptTests.Run(Expect).GetAwaiter().GetResult();
        Scenarios.Run(Expect).GetAwaiter().GetResult();
    }
    static bool Blocked(string target){
        try{Native.Connect("fake",target,Policy.A,false);}catch(Exception e){return e.Message=="目标不在允许列表";}return false;
    }
}
