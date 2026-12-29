using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Text;

namespace OfficeWifi {
public static class Clock {
    static readonly Stopwatch watch=Stopwatch.StartNew();
    public static double Now {get{return watch.Elapsed.TotalSeconds;}}
}
public class Sample {
    public string Name="",Gateway="",Adapter="";
    public int Signal;
    public long Rx,Tx;
    public bool Ready {get{return Policy.Other(Name)!="" && Gateway!="";}}
}
public static class Native {
    [DllImport("wlanapi.dll")] static extern int WlanOpenHandle(int ver,IntPtr reserved,out int actual,out IntPtr handle);
    [DllImport("wlanapi.dll")] static extern int WlanCloseHandle(IntPtr h,IntPtr r);
    [DllImport("wlanapi.dll")] static extern int WlanQueryInterface(IntPtr h,ref Guid g,int op,IntPtr r,out int size,out IntPtr data,IntPtr type);
    [DllImport("wlanapi.dll")] static extern void WlanFreeMemory(IntPtr p);
    [DllImport("wlanapi.dll")] static extern int WlanGetProfileList(IntPtr h,ref Guid g,IntPtr r,out IntPtr result);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Connection {
        public int mode;
        [MarshalAs(UnmanagedType.LPWStr)]public string profile;
        public IntPtr ssid,bssidList;
        public int bssType,flags;
    }
    [DllImport("wlanapi.dll")] static extern int WlanConnect(IntPtr h,ref Guid g,ref Connection p,IntPtr r);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref InputInfo input);
    [StructLayout(LayoutKind.Sequential)]struct InputInfo {public int cb;public uint time;}
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr h);
    public static bool Active() {
        var i=new InputInfo{cb=8};
        if(!GetLastInputInfo(ref i)||unchecked((uint)Environment.TickCount-i.time)>=300000)return false;
        var d=OpenInputDesktop(0,false,1); if(d==IntPtr.Zero)return false;
        CloseDesktop(d);return true;
    }
    static IntPtr Open() {
        int actual;IntPtr h; int e=WlanOpenHandle(2,IntPtr.Zero,out actual,out h);
        if(e!=0)throw new Exception("无线服务错误 "+e);
        return h;
    }
    static List<string> Profiles(string id) {
        var g=new Guid(id);var h=Open();IntPtr buf=IntPtr.Zero;
        try{
            int err=WlanGetProfileList(h,ref g,IntPtr.Zero,out buf);
            if(err!=0)throw new Exception(err==5?"请检查 Windows 位置访问权限":"读取网络列表失败 "+err);
            var names=new List<string>();
            for(int i=0;i<Marshal.ReadInt32(buf);i++)names.Add(Marshal.PtrToStringUni(IntPtr.Add(buf,8+i*516)));
            return names;
        }finally{if(buf!=IntPtr.Zero)WlanFreeMemory(buf);WlanCloseHandle(h,IntPtr.Zero);}
    }
    public static bool HasProfiles(string id){
        var names=Profiles(id);
        return Policy.Configured&&names.Contains(Policy.A)&&names.Contains(Policy.B);
    }
    public static List<List<string>> Saved(){
        var result=new List<List<string>>();Exception failure=null;
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211)){
            try{result.Add(Profiles(nic.Id));}catch(Exception e){failure=e;}
        }
        if(result.Count==0&&failure!=null)throw failure;
        return result;
    }
    public static Sample Read(string only=null) {
        var h=Open(); int err=0;
        try{
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211 && (only==null||only==n.Id))){
                if(nic.OperationalStatus!=OperationalStatus.Up)continue;
                var g=new Guid(nic.Id);IntPtr p;int size;
                int ret=WlanQueryInterface(h,ref g,7,IntPtr.Zero,out size,out p,IntPtr.Zero);
                if(ret!=0){err=ret;continue;}
                try{
                    if(size<588||Marshal.ReadInt32(p)!=1)continue;
                    string profile=Marshal.PtrToStringUni(IntPtr.Add(p,8));
                    int len=Marshal.ReadInt32(p,520);if(len<1||len>32)continue;
                    byte[] raw=new byte[len];Marshal.Copy(IntPtr.Add(p,524),raw,0,len);
                    string name=Encoding.UTF8.GetString(raw);
                    if(Policy.Other(name)==""||name!=profile){
                        if(only!=null)return new Sample{Name="其他网络",Adapter=nic.Id};
                        continue;
                    }
                    var st=nic.GetIPv4Statistics();
                    var gw=nic.GetIPProperties().GatewayAddresses.Select(x=>x.Address).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork&&!a.Equals(IPAddress.Any));
                    return new Sample{Name=name,Adapter=nic.Id,Signal=Marshal.ReadInt32(p,576),Rx=st.BytesReceived,Tx=st.BytesSent,Gateway=gw==null?"":gw.ToString()};
                }finally{WlanFreeMemory(p);}
            }
            if(err==5)throw new Exception("请在 Windows 隐私设置中允许位置访问");
            if(err!=0&&err!=5023)throw new Exception("读取 WLAN 状态失败，代码 "+err);
            return new Sample();
        }finally{WlanCloseHandle(h,IntPtr.Zero);}
    }
    public static void Connect(string adapter,string target,string source,bool rollback){
        if(Policy.Other(source)!=target||target=="")throw new Exception("目标不在允许列表");
        var current=Read(adapter);
        if(current.Name==target)return;
        if(current.Name!=source&&!(rollback&&current.Name==""))throw new Exception("网络已变化，已取消");
        if(!HasProfiles(adapter))throw new Exception("请检查两个已保存的网络配置");
        var h=Open();var id=new Guid(adapter);
        try{
            var cp=new Connection{mode=0,profile=target,bssType=1};
            int e=WlanConnect(h,ref id,ref cp,IntPtr.Zero);
            if(e!=0)throw new Exception("Windows 连接请求失败 "+e);
        }finally{WlanCloseHandle(h,IntPtr.Zero);}
    }
}
public class Health {
    public int GW=-1,X=-1,Y=-1;
    public bool Failing {get{return (X<0||X>=1500)&&(Y<0||Y>=1500);}}
    public bool Usable {get{return X>=0||Y>=0;}}
    public static string Ms(int n){return n<0?"未响应":n+" ms";}
    static async Task<int> Tcp(string host){
        var t=Stopwatch.StartNew();
        try{
            using(var client=new TcpClient(AddressFamily.InterNetwork)){
                var task=client.ConnectAsync(host,443);
                if(await Task.WhenAny(task,Task.Delay(2500))!=task){
                    Observe(task);return -1;
                }
                await task;return (int)t.ElapsedMilliseconds;
            }
        }catch{return -1;}
    }
    static async void Observe(Task t){try{await t;}catch{}}
    public static async Task<Health> Test(string gw){
        var a=Tcp("www.baidu.com");var b=Tcp("www.microsoft.com");
        await Task.WhenAll(a,b);return new Health{X=a.Result,Y=b.Result};
    }
}
public class Policy {
    public static string A{get;private set;}
    public static string B{get;private set;}
    public static bool Configured{get{return !String.IsNullOrEmpty(A)&&!String.IsNullOrEmpty(B);}}
    public static bool Valid(string name){
        return !String.IsNullOrWhiteSpace(name)&&name!="其他网络"&&Encoding.UTF8.GetByteCount(name)<=32&&!name.Any(Char.IsControl);
    }
    public static bool Configure(string a,string b){
        if(!Valid(a)||!Valid(b)||a==b){A=B="";return false;}
        A=a;B=b;return true;
    }
    public static string Other(string n){return !Configured?"":n==A?B:n==B?A:"";}
    public int Limit=500,SlowSeconds=30,SevereSeconds=15;
    public bool RequireFault=true;
    public double Low,Deep,Deadline,Until,LastTest=-100,LastFault=-100;
    public int Bad;
    public List<double> Moves=new List<double>();
    readonly Queue<double> recent=new Queue<double>();
    public void Reset(){
        ArmedUntil=Low=Deep=Deadline=0;LastTest=LastFault=-100;Bad=0;recent.Clear();
    }
    public void Wait(double now,int seconds){Reset();Until=Math.Max(Until,now+seconds);}
    public void Attempt(double now,bool automatic){
        if(automatic)Moves.Add(now);Wait(now,600);
    }
    public double Remaining(double now){
        Moves.RemoveAll(x=>now-x>=3600);
        return Math.Max(0,Math.Max(Until-now,Moves.Count>=2?Moves[Moves.Count-2]+3600-now:0));
    }
    public void Probe(double now,Health result){
        if(result.Failing){
            if(now-LastFault>10)Bad=0;
            Bad++;LastFault=now;
        }else{Bad=0;Deadline=0;ArmedUntil=0;LastFault=-100;}
    }
    public double ArmedUntil;
    public void Arm(double now){ArmedUntil=now+SlowSeconds+32;}
    public bool ShouldProbe(double now){
        if(!RequireFault||now>=ArmedUntil||Low<5||now-LastTest<5)return false;
        return Bad==0||Low>=SlowSeconds-6||Deep>=SevereSeconds-6||Deadline>0;
    }
    public bool Tick(double now,double dt,double rate,bool allowed){
        if(!allowed||dt<=0||dt>3.2||rate<0||Remaining(now)>0){Reset();return false;}
        recent.Enqueue(rate);if(recent.Count>5)recent.Dequeue();
        double avg=recent.Average();
        if(avg>=Limit||rate>=Limit*2){Reset();return false;}
        Low+=dt;Deep=avg<100?Deep+dt:0;
        bool enough=Low>=SlowSeconds||Deep>=SevereSeconds;
        if(!enough||rate>=Limit||(RequireFault&&(Bad<2||now-LastFault>8))){
            Deadline=0;return false;
        }
        if(Deadline==0)Deadline=now+10;
        return now>=Deadline;
    }
}
}
