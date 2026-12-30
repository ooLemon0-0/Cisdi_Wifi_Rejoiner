using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Net.Http;
using System.Text;
using System.Collections.Generic;
using System.Linq;

namespace OfficeWifi {
// The SQLite file belongs to FlClash. Use Windows' read-only connection, never a copy or a second DB.
internal static class LocalProfile {
    const string Lib="winsqlite3.dll";
    const int Row=100,Done=101;
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_busy_timeout(IntPtr db,int ms);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_bind_text(IntPtr stmt,int index,byte[] value,int size,IntPtr lifetime);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern long sqlite3_column_int64(IntPtr stmt,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern IntPtr sqlite3_column_text16(IntPtr stmt,int i);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)]static extern int sqlite3_close(IntPtr db);
    static byte[] Utf8(string v){return Encoding.UTF8.GetBytes(v+"\0");}
    static string Field(IntPtr stmt,int i){return Marshal.PtrToStringUni(sqlite3_column_text16(stmt,i))??"";}
    public static UsageInfo Read(bool includeAddress,out string key,out string address){
        string unused;
        return Read(includeAddress,out key,out address,out unused);
    }
    public static UsageInfo Read(bool includeAddress,out string key,out string address,out string profile){
        key=address=profile="";
        var file=Path.Combine(Path.GetDirectoryName(Endpoint.Pref),"database.sqlite");
        if(!File.Exists(file))throw new Offline("未找到 FlClash 订阅记录");
        var db=IntPtr.Zero;var stmt=IntPtr.Zero;
        try{
            const int ReadOnly=1,PrivateCache=0x40000;
            if(sqlite3_open_v2(Utf8(file),out db,ReadOnly|PrivateCache,IntPtr.Zero)!=0)throw new Offline("暂时无法只读访问订阅");
            sqlite3_busy_timeout(db,450);
            string label=DeviceConfig.Current.ProfileLabel;
            bool named=!String.IsNullOrWhiteSpace(label);
            long active=named?0:Json.Number(Endpoint.Prefs(),"currentProfileId");
            if(!named&&active<=0)throw new Offline("请先在 FlClash 中选择订阅");
            string filter=named?"lower(trim(label))=lower(?)":"id="+active.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string sql="SELECT id,last_update_date,subscription_info"+(includeAddress?",url":"")+" FROM profiles WHERE type='url' AND "+filter+" LIMIT 2";
            if(sqlite3_prepare_v2(db,Utf8(sql),-1,out stmt,IntPtr.Zero)!=0)throw new Offline("无法识别订阅格式");
            if(named&&sqlite3_bind_text(stmt,1,Utf8(label),-1,new IntPtr(-1))!=0)throw new Offline("无法匹配订阅");
            int rc=sqlite3_step(stmt);
            if(rc!=Row)throw new Offline(rc==Done?"未找到匹配的在线订阅":"订阅正在更新");
            string selected=sqlite3_column_int64(stmt,0).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string id=Store.Id(DeviceConfig.PlanName+"/"+selected);
            profile=Store.Id(selected);
            long at=sqlite3_column_int64(stmt,1);string data=Field(stmt,2);
            string target=includeAddress?Field(stmt,3):"";
            rc=sqlite3_step(stmt);
            if(rc!=Done)throw new Offline(rc==Row?"存在多个同名订阅":"订阅正在更新");
            key=id;address=target;
            try{return UsageInfo.Parse(Json.Parse(data),at,false);}catch{return null;}
        }finally{
            if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);
            if(db!=IntPtr.Zero)sqlite3_close(db);
        }
    }
}
public enum PlanQuery { Local, Automatic, Manual }
public sealed class PlanRead {
    public QuotaCache Cache=new QuotaCache();
    public string Status="";
    public bool Connected,UpdatedOnline;
    public string Profile="";
}
public static class QuotaSource {
    public const string Reauthorize="订阅已变化，请重新授权";
    const string CachePath=@"data\quota.json";
    internal static bool Suitable(Uri address){
        return address!=null&&address.IsAbsoluteUri&&address.Scheme==Uri.UriSchemeHttps&&address.IsDefaultPort&&
            String.IsNullOrEmpty(address.UserInfo)&&String.IsNullOrEmpty(address.Fragment)&&!address.IsLoopback&&
            address.HostNameType==UriHostNameType.Dns&&address.IdnHost.IndexOf('.')>0&&
            !address.IdnHost.EndsWith(".local",StringComparison.OrdinalIgnoreCase);
    }
    public static bool Approved(Uri address){
        return Suitable(address)&&DeviceConfig.Bound&&Store.Id(address.IdnHost.ToLowerInvariant())==DeviceConfig.Current.ApprovedHost;
    }
    public static string Binding(out string key){
        string url;
        LocalProfile.Read(true,out key,out url);
        Uri uri;
        if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||!Suitable(uri))throw new Offline("仅支持标准 HTTPS 订阅域名");
        return uri.IdnHost.ToLowerInvariant();
    }
    internal delegate UsageInfo ReadProfile(bool includeAddress,out string key,out string address,out string profile);
    internal delegate UsageInfo RequestUsage(Uri uri,out string status,out long retryAfter);
    internal static long ServerWait(HttpResponseMessage response,long now){
        var retry=response.Headers.RetryAfter;
        if(retry!=null){
            if(retry.Delta.HasValue&&retry.Delta.Value.TotalSeconds>0)
                return now+(long)Math.Ceiling(retry.Delta.Value.TotalSeconds);
            if(retry.Date.HasValue&&retry.Date.Value.ToUnixTimeSeconds()>now)
                return retry.Date.Value.ToUnixTimeSeconds();
        }
        return (int)response.StatusCode==429?now+900:0;
    }
    static UsageInfo Fetch(Uri uri,out string status,out long retryAfter){
        status="查询未完成";retryAfter=0;
        using(var handler=new HttpClientHandler{SslProtocols=System.Security.Authentication.SslProtocols.Tls12,UseProxy=false,UseCookies=false,AllowAutoRedirect=false,UseDefaultCredentials=false})
        using(var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(12)})
        using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){
            request.Headers.UserAgent.ParseAdd(Releases.Agent);
            request.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{NoCache=true};
            using(var response=client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult()){
                if(!response.IsSuccessStatusCode){
                    retryAfter=ServerWait(response,UsageInfo.Now);
                    status=(int)response.StatusCode==429?"服务商限流":"服务商返回 "+(int)response.StatusCode;
                    return null;
                }
                IEnumerable<string> values;
                if(!response.Headers.TryGetValues("subscription-userinfo",out values)){
                    status="服务商未提供用量头";return null;
                }
                var u=UsageInfo.Header(String.Join(";",values),UsageInfo.Now);
                status=u==null?"用量字段不完整":"";
                return u;
            }
        }
    }
    static string ErrorCode(Exception e){
        for(var t=e;t!=null;t=t.InnerException){
            var web=t as System.Net.WebException;
            if(t is OperationCanceledException)return "查询超时";
            if(web==null)continue;
            switch(web.Status){
                case System.Net.WebExceptionStatus.NameResolutionFailure:return "订阅域名解析失败";
                case System.Net.WebExceptionStatus.ConnectFailure:return "无法连接服务商";
                case System.Net.WebExceptionStatus.Timeout:return "查询超时";
                case System.Net.WebExceptionStatus.TrustFailure:return "证书校验失败";
                case System.Net.WebExceptionStatus.SecureChannelFailure:return "TLS 连接失败";
                default:return "连接失败 · "+web.Status;
            }
        }
        return "同步失败";
    }
    // Synchronous worker only, never held on the WPF thread. Reserve the time slot before sending.
    public static PlanRead Check(PlanQuery query,bool allowOnline,int risk,string hintKey){
        return CheckUsing(query,allowOnline,risk,hintKey,LocalProfile.Read,Fetch);
    }
    internal static PlanRead CheckUsing(PlanQuery query,bool allowOnline,int risk,string hintKey,ReadProfile read,RequestUsage fetch){
        var r=new PlanRead();
        if(Store.Demo)return r;
        bool manual=query==PlanQuery.Manual;
        bool online=allowOnline&&DeviceConfig.Bound&&query!=PlanQuery.Local;
        using(var gate=new Mutex(false,@"Local\NetworkAssistantQuota_2F149")){
            bool held=false;
            try{
                try{held=gate.WaitOne(500);}catch(AbandonedMutexException){held=true;}
                var cache=Store.Load<QuotaCache>(CachePath);
                if(cache.Usage!=null&&!cache.Usage.Valid)cache.Usage=null;
                r.Cache=cache;
                if(!held){r.Status="用量正在同步，请稍后再试";return r;}
                string key,url;
                if(cache.Key!=hintKey)risk=0;
                bool includeAddress=online&&cache.ShouldFetch(query,UsageInfo.Now,risk);
                var local=read(includeAddress,out key,out url,out r.Profile);
                r.Connected=true;
                if(key!=cache.Key){
                    risk=0;
                    r.Cache=cache=new QuotaCache{Key=key,Attempt=cache.Attempt,RetryAfter=cache.RetryAfter};
                }
                bool changed=cache.Adopt(local);
                if(changed)risk=0;
                if(manual&&!online)r.Status=DeviceConfig.Bound?"网络不可用，请联网后重试":"请先授权在线同步";
                else if(manual&&cache.ManualWait(UsageInfo.Now)>0)r.Status="请稍后刷新";
                else if(includeAddress&&cache.ShouldFetch(query,UsageInfo.Now,risk)){
                    Uri address;
                    if(String.IsNullOrEmpty(url)||!Uri.TryCreate(url,UriKind.Absolute,out address)||key!=DeviceConfig.Current.ApprovedProfile||!Approved(address)){
                        r.Status=Reauthorize;
                    }else{
                        cache.Attempt=UsageInfo.Now;cache.Failed=true;cache.RetryAfter=0;
                        cache.Failures=Math.Max(0,Math.Min(3,cache.Failures))+1;
                        cache.Issue="上次同步未完成";
                        if(!Store.Save(CachePath,cache)){r.Status="无法保存同步时间，已跳过查询";return r;}
                        try{
                            var live=fetch(address,out r.Status,out cache.RetryAfter);
                            if(live!=null&&live.Valid){
                                r.UpdatedOnline=cache.Adopt(live);
                                if(!r.UpdatedOnline)r.Status="已保留时间较新的账单";
                                cache.Failed=false;cache.Failures=0;cache.RetryAfter=0;
                            }else if(String.IsNullOrEmpty(r.Status))r.Status="服务商未提供有效用量";
                        }catch(Exception e){
                            r.Status=ErrorCode(e);
                        }
                        cache.Issue=r.Status;changed=true;
                    }
                }
                if(changed&&!Store.Save(CachePath,cache))r.Status="本次同步未能保存";
                if(query!=PlanQuery.Local&&r.Status==""&&cache.Failed)r.Status=String.IsNullOrWhiteSpace(cache.Issue)?"同步失败":cache.Issue;
            }catch(Offline e){r.Status=e.Message;}
            catch{r.Status="暂时无法读取订阅";}
            finally{if(held)gate.ReleaseMutex();}
        }
        return r;
    }
}
}
