using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace Baran {
  // Same interactive Windows user and same application mutex as the desktop.
  // No service registration, no browser capture or WebView initialization.
  public static class HeadlessHost {
    static string StopName{get{return "Local\\BaranHeadlessStop-"+WindowsIdentity.GetCurrent().User.Value;}}
    public static int Stop(){
      try{using(var signal=EventWaitHandle.OpenExisting(StopName,EventWaitHandleRights.Modify)){signal.Set();return 0;}}
      catch(WaitHandleCannotBeOpenedException){return 1;}catch(UnauthorizedAccessException){return 1;}
    }
    public static int Run(string profile,string root){
      var security=new EventWaitHandleSecurity();security.SetAccessRuleProtection(true,false);
      security.AddAccessRule(new EventWaitHandleAccessRule(WindowsIdentity.GetCurrent().User,EventWaitHandleRights.FullControl,AccessControlType.Allow));
      bool created;
      using(var signal=new EventWaitHandle(false,EventResetMode.ManualReset,StopName,out created,security)){
        if(!created)return 1;
        using(var core=new Core(profile,root,_=>{})){
          // Require a previously enabled local control surface. An invisible,
          // uncontrollable transfer engine must never start by accident.
          if(!J.Bool(core.Store.Settings,"automationEnabled")&&!J.Bool(core.Store.Settings,"rpcEnabled"))return 2;
          signal.WaitOne();core.Stop().GetAwaiter().GetResult();return 0;
        }
      }
    }
  }
}
