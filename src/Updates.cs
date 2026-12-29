using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Authentication;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

[assembly:AssemblyTitle("双网助手")]
[assembly:AssemblyProduct("NetworkAssistant")]
[assembly:AssemblyVersion("3.5.0.0")]
[assembly:AssemblyFileVersion("3.5.0.0")]
[assembly:AssemblyInformationalVersion("3.5.0")]

namespace OfficeWifi {
public sealed class ReleaseState {
    public long Attempt;
    public string Latest="",Notified="",Issue="";
    public bool Due(long now,bool manual){
        return Attempt<=0||now-Attempt>=(manual?60:86400);
    }
    public bool Available(){
        var current=Releases.Parse(Latest);
        return current!=null&&current>Releases.Installed;
    }
    public bool ShouldNotify(){return Available()&&Notified!=Latest;}
    public string Describe(){
        if(!String.IsNullOrEmpty(Issue))return Issue;
        if(Available())return "可更新到 "+Latest;
        if(Releases.Parse(Latest)==null)return "尚未检查";
        return "已是最新正式版";
    }
}
public static class Releases {
    public const string Cache=@"data\updates.json";
    const string Repo="ooLemon0-0/Cisdi_Wifi_Rejoiner";
    public const string Page="https://github.com/"+Repo+"/releases/latest";
    internal const string Api="https://api.github.com/repos/"+Repo+"/releases/latest";
    public static readonly Version Installed=new Version(typeof(Releases).Assembly.GetName().Version.ToString(3));
    public static readonly string Agent="NetworkAssistant/"+Installed;
    public static Version Parse(string tag){
        if(String.IsNullOrEmpty(tag)||!Regex.IsMatch(tag,@"\Av?(?:0|[1-9][0-9]{0,5})(?:\.(?:0|[1-9][0-9]{0,5})){2}\z"))return null;
        Version v;
        return Version.TryParse(tag.TrimStart('v'),out v)?v:null;
    }
    internal static string Stable(string json){
        var item=Json.Parse(json);
        if(!Object.Equals(Json.Val(item,"draft"),false)||!Object.Equals(Json.Val(item,"prerelease"),false))return "";
        var v=Parse(Json.Text(item,"tag_name"));
        return v==null?"":"v"+v;
    }
    // Only the tag and release flags are used. No links or executable content from API responses.
    public static async Task<string> Latest(){
        using(var handler=new HttpClientHandler{SslProtocols=SslProtocols.Tls12,AllowAutoRedirect=false,
                UseDefaultCredentials=false,UseCookies=false,UseProxy=true})
        using(var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(14),MaxResponseContentBufferSize=512*1024})
        using(var req=new HttpRequestMessage(HttpMethod.Get,Api)){
            req.Headers.UserAgent.ParseAdd(Agent);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using(var result=await client.SendAsync(req).ConfigureAwait(false)){
                if(result.StatusCode==HttpStatusCode.NotFound)throw new Offline("暂未找到正式版");
                if(!result.IsSuccessStatusCode)throw new Offline("GitHub 返回 "+(int)result.StatusCode);
                string tag=Stable(await result.Content.ReadAsStringAsync().ConfigureAwait(false));
                if(tag=="")throw new Offline("无法识别发布版本");
                return tag;
            }
        }
    }
}
}
