using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Principal;

namespace OfficeWifi {
public static class Portable {
    public static readonly string ApplicationDir=Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
    public static bool Allowed(string folder){
        if(String.IsNullOrWhiteSpace(folder)||folder.Length<3||!Char.IsLetter(folder[0])||folder[1]!=':'||
            (folder[2]!='\\'&&folder[2]!='/'))return false;
        try{
            string root=Path.GetPathRoot(Path.GetFullPath(folder));
            return !String.Equals(root,@"C:\",StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }
    static bool PlainFolder(string folder){
        for(var dir=new DirectoryInfo(folder);dir!=null;dir=dir.Parent)
            if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
    static bool Writable(string path){
        try{
            if(!Allowed(path))return false;
            var drive=new DriveInfo(Path.GetPathRoot(path));
            if(drive.DriveType!=DriveType.Fixed&&drive.DriveType!=DriveType.Removable&&drive.DriveType!=DriveType.Ram)return false;
            if(!PlainFolder(path))return false;
            Directory.CreateDirectory(path);
            foreach(var dir in new[]{"","config","data","logs"}){
                var dest=Path.Combine(path,dir);
                if(!PlainFolder(dest))return false;
                Directory.CreateDirectory(dest);
                using(var f=new FileStream(Path.Combine(dest,".write-"+Guid.NewGuid().ToString("N")),
                    FileMode.CreateNew,FileAccess.Write,FileShare.None,8,FileOptions.DeleteOnClose))f.WriteByte(1);
            }
            return true;
        }catch{return false;}
    }
    public static string Choose(string requested,string home,IEnumerable<string> others,Func<string,bool> test){
        if(!String.IsNullOrWhiteSpace(requested))return Allowed(requested)&&test(requested)?Path.GetFullPath(requested):null;
        if(Allowed(home)&&test(home))return Path.GetFullPath(home);
        foreach(var folder in others)if(Allowed(folder)&&test(folder))return Path.GetFullPath(folder);
        return null;
    }
    static IEnumerable<string> Alternates(){
        string uid;
        using(var identity=WindowsIdentity.GetCurrent())uid=Store.Id(identity.User.Value).Substring(0,12);
        foreach(var drive in DriveInfo.GetDrives().OrderBy(d=>d.Name)){
            if(!Allowed(drive.Name))continue;
            bool fixedDisk=false;
            try{fixedDisk=drive.DriveType==DriveType.Fixed&&drive.IsReady;}catch{}
            if(fixedDisk)yield return Path.Combine(drive.Name,"NetworkAssistantData",uid);
        }
    }
    public static void Init(string[] args){
        int i=Array.IndexOf(args,"--data-dir");
        if(i>=0&&(i+1>=args.Length||String.IsNullOrWhiteSpace(args[i+1])))throw new ArgumentException("请提供数据目录的绝对路径。");
        string custom=i<0?null:args[i+1];
        // Retain the layout of an existing installation. New copies get their own subfolder.
        bool existing=File.Exists(Path.Combine(ApplicationDir,@"config\settings.json"))&&
            File.Exists(Path.Combine(ApplicationDir,@"config\window.json"))&&
            File.Exists(Path.Combine(ApplicationDir,@"data\state.json"));
        string home=existing?
            ApplicationDir:Path.Combine(ApplicationDir,"NetworkAssistantData");
        string chosen=Choose(custom,home,Alternates(),Writable);
        if(chosen==null&&custom!=null)throw new IOException("所选数据目录不可写。请选择 C 盘以外的可写本地目录。");
        Store.Persistent=chosen!=null;
        if(chosen!=null)Store.Root=new DirectoryInfo(chosen).FullName;
    }
}
public sealed class DeviceConfig {
    public const string Location=@"config\device.json";
    public static DeviceConfig Current=new DeviceConfig();
    public string First="",Second="",ApprovedHost="",ApprovedProfile="",ProfileLabel="";
    public bool AutoUpdates=true,AdaptiveQuota=false;
    public string ApprovedDevice="";
    public static string LocalId{get{
        using(var user=WindowsIdentity.GetCurrent())return Store.Id(Environment.MachineName+"/"+user.User.Value);
    }}
    public static bool Bound{get{return Store.Persistent&&!String.IsNullOrEmpty(Current.ApprovedHost)
        &&!String.IsNullOrEmpty(Current.ApprovedProfile)&&Current.ApprovedDevice==LocalId;}}
    public static string PlanName{get{return String.IsNullOrWhiteSpace(Current.ProfileLabel)?"订阅":Current.ProfileLabel;}}
    public static void Load(){
        Current=Store.Load<DeviceConfig>(Location);
        Policy.Configure(Current.First,Current.Second);
    }
    public static bool Save(){return Store.Save(Location,Current);}
    public static string Compact(string target){
        if(String.IsNullOrEmpty(target))return "";
        string other=Policy.Other(target);
        int common=0,last=-1;
        while(common<target.Length&&common<other.Length&&target[common]==other[common]){
            if("-_ .".IndexOf(target[common])>=0)last=common;
            common++;
        }
        string shortName=last>=0&&last+1<target.Length?target.Substring(last+1):target;
        var info=new System.Globalization.StringInfo(shortName);
        return info.LengthInTextElements<=5?shortName:info.SubstringByTextElements(0,4)+"…";
    }
    public static string[] Suggest(IEnumerable<string> saved){
        var names=saved.Distinct().ToList();
        var result=new List<string[]>();
        foreach(string n in names){
            if(!n.EndsWith("-wifi",StringComparison.OrdinalIgnoreCase))continue;
            string vip=names.FirstOrDefault(x=>String.Equals(x,n.Substring(0,n.Length-4)+"VIP",StringComparison.OrdinalIgnoreCase));
            if(vip!=null)result.Add(new[]{n,vip});
        }
        return result.Count==1?result[0]:new[]{"",""};
    }
}
}
