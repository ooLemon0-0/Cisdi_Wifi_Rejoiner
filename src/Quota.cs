using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Web.Script.Serialization;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace OfficeWifi {
public sealed class UsageInfo {
    public const long G=1073741824L;
    public long Total,Used,Updated,Expires;
    public bool Remote;
    public static long Now {get{return Store.Now-62135596800L;}}
    [ScriptIgnore] public bool Valid{get{return Total>0&&Used>=0&&Updated>=0&&Updated<=Now+300;}}
    [ScriptIgnore] public long Left{get{return Math.Max(0L,Total-Used);}}
    [ScriptIgnore] public double Percent{get{return Total>0?100.0*Used/Total:0;}}
    public static string Amount(long bytes){
        return bytes>0&&bytes<G/200?"< 0.01 G":(bytes/(double)G).ToString("0.##",CultureInfo.InvariantCulture)+" G";
    }
    public static string Date(long seconds){
        if(seconds<=0||seconds>253402214400L)return "未知";
        return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(seconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm",CultureInfo.InvariantCulture);
    }
    public bool Stale(long now){return Updated<=0||now-Updated>=86400;}
    static long Seconds(long s){if(s>100000000000L)s/=1000;return s<0||s>253402214400L?0:s;}
    public static UsageInfo Parse(J fields,long at,bool remote){
        long up,down,total,expires;
        if(fields==null||!Read(fields,"upload",out up)||!Read(fields,"download",out down)||!Read(fields,"total",out total)
              ||total<=0||up>long.MaxValue-down)return null;
        Read(fields,"expire",out expires);
        var res=new UsageInfo{Used=up+down,Total=total,Updated=Seconds(at),Expires=Seconds(expires),Remote=remote};
        return res.Valid?res:null;
    }
    static bool Read(J fields,string key,out long n){
        return Int64.TryParse(Convert.ToString(Json.Val(fields,key),CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out n);
    }
    public static UsageInfo Header(string value,long at){
        if(String.IsNullOrEmpty(value)||value.Length>8192)return null;
        var data=new J(StringComparer.OrdinalIgnoreCase);
        foreach(string entry in value.Split(';',',')){
            int i=entry.IndexOf('=');if(i<1)continue;
            string k=entry.Substring(0,i).Trim();
            if(data.ContainsKey(k))return null;
            data.Add(k,entry.Substring(i+1).Trim());
        }
        return Parse(data,at,true);
    }
    public int UsageLevel(){
        if(Left>0&&Left<=G&&(decimal)Used*100>=(decimal)Total*99)return 99;
        foreach(int v in new[]{100,98,95,90,80,70})if((decimal)Used*100>=(decimal)Total*v)return v;
        return 0;
    }
    public int ExpiryLevel(long now){
        if(Expires==0)return 0;
        long left=Expires-now;
        return left<=0?4:left<=86400?3:left<=259200?2:left<=604800?1:0;
    }
    public string TimeLeft(long now){
        if(Expires==0)return "未提供到期日";
        long s=Expires-now;if(s<=0)return "已到期";
        if(s<=86400)return "24 小时内到期";
        return (long)Math.Ceiling(s/86400.0)+" 天内到期";
    }
}
public sealed partial class QuotaCache {
    public const int MaxInterval=21600,ManualInterval=60;
    public long EmptySince,RetryAfter;
    public int Failures;
    public string Key="";
    public long Attempt;
    public bool Failed;
    public string Issue="";
    public UsageInfo Usage;
    public bool Adopt(UsageInfo usage){
        if(usage==null||!usage.Valid)return false;
        if(Usage!=null&&Usage.Valid&&(Usage.Updated>usage.Updated||Usage.Updated==usage.Updated&&(!usage.Remote||Usage.Remote)))return false;
        if(usage.Left!=0)EmptySince=0;
        else if(Usage==null||Usage.Left!=0||Usage.Total!=usage.Total||Usage.Expires!=usage.Expires)
            EmptySince=usage.Updated;
        else if(EmptySince<=0||EmptySince>usage.Updated)EmptySince=Usage.Updated;
        Track(usage);Usage=usage;return true;
    }
}
public sealed class QuotaReminder {
    public string Key="";
    public int Level,Expiry,Pace;
    public long PaceAt;
    public long LastUsed,LastTotal,LastExpiry,LastUpdate,StaleStamp=-1;
    public string Advance(string key,UsageInfo u,long now,Forecast forecast=null){
        if(u==null||!u.Valid)return "";
        if(Key!=key){
            Key=key;Level=Expiry=Pace=0;PaceAt=0;LastUsed=LastTotal=LastExpiry=LastUpdate=0;StaleStamp=-1;
        }
        if(u.Updated<LastUpdate)return "";
        // A later bill can reflect a monthly reset even when the subscription expiry is unchanged.
        if(LastTotal!=u.Total||(u.Updated>LastUpdate&&u.Used<LastUsed&&
               (u.Percent<70||LastUsed-u.Used>=u.Total/10))){Level=Pace=0;PaceAt=0;}
        // A small top-up can leave the account above the usual 90% warning.
        if(LastTotal>0&&LastUsed>=LastTotal&&u.Left>0&&u.Updated>LastUpdate){
            Level=Math.Min(Level,u.UsageLevel());Pace=0;PaceAt=0;
        }
        if(u.Expires!=LastExpiry)Expiry=0;
        LastUsed=u.Used;LastTotal=u.Total;LastExpiry=u.Expires;LastUpdate=u.Updated;
        int use=u.UsageLevel(),exp=u.ExpiryLevel(now);
        bool a=use>Level,b=exp>Expiry,c=u.Stale(now)&&StaleStamp!=u.Updated;
        Level=Math.Max(Level,use);Expiry=Math.Max(Expiry,exp);
        if(c)StaleStamp=u.Updated;
        int risk=forecast==null||u.Stale(now)||u.Left==0||exp==4?0:forecast.Risk;
        bool fast=risk>0&&(risk>Pace||now-PaceAt>=43200&&u.Updated>PaceAt);
        if(fast){Pace=risk;PaceAt=now;}
        if(!a&&!b&&!c&&!fast)return "";
        if(a&&b)return "余量及到期提醒";
        if(b)return exp==4?"套餐已到期":"套餐即将到期";
        if(a&&use==100)return "套餐流量已用完";
        if(fast)return risk>=3?"流量可能很快用尽":"流量消耗较快";
        if(a)return use==99?"套餐余量 ≤ 1 G":"已用 "+use+"% 以上";
        return "用量记录待更新";
    }
}
}
