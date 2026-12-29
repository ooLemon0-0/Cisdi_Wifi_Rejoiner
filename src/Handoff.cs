using System;
using System.Threading;
using System.Security.AccessControl;
using System.Security.Principal;

namespace OfficeWifi {
// The already installed successor waits for exclusive ownership. No download, path, or command payload.
public sealed class Handoff:IDisposable {
    readonly EventWaitHandle request;
    readonly string name;
    public bool Pending{get;private set;}
    public static string Channel {get{
        using(var identity=WindowsIdentity.GetCurrent())return @"Local\CisdiWifiUpdate_61D27_"+identity.User.Value;
    }}
    static EventWaitHandle Create(string id,bool waiting,out bool first){
        var permissions=new EventWaitHandleSecurity();
        using(var identity=WindowsIdentity.GetCurrent()){
            permissions.SetAccessRuleProtection(true,false);
            permissions.AddAccessRule(new EventWaitHandleAccessRule(identity.User,EventWaitHandleRights.FullControl,AccessControlType.Allow));
        }
        return new EventWaitHandle(waiting,waiting?EventResetMode.ManualReset:EventResetMode.AutoReset,id,out first,permissions);
    }
    public Handoff(string channel){
        name=channel;
        bool first;request=Create(name,false,out first);
    }
    public bool Check(bool safe){
        if(request.WaitOne(0))Pending=true;
        if(!Pending)return false;
        try{
            using(var waiting=EventWaitHandle.OpenExisting(name+"_waiting",EventWaitHandleRights.Synchronize)){
                Pending=waiting.WaitOne(0);return Pending&&safe;
            }
        }catch(WaitHandleCannotBeOpenedException){Pending=false;return false;}
        catch(UnauthorizedAccessException){Pending=false;return false;}
    }
    public static bool TakeOver(Mutex owner,string channel,int timeout){
        bool first;
        try{
            using(var waiting=Create(channel+"_waiting",true,out first)){
                if(!first)return false;
                using(var signal=EventWaitHandle.OpenExisting(channel,EventWaitHandleRights.Modify))signal.Set();
                try{return owner.WaitOne(timeout);}
                catch(AbandonedMutexException){return true;}
                finally{waiting.Reset();}
            }
        }catch(WaitHandleCannotBeOpenedException){return false;}
        catch(UnauthorizedAccessException){return false;}
    }
    public void Dispose(){request.Dispose();}
}
}
