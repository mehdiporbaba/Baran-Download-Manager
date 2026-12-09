using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Text.RegularExpressions;

namespace Baran {
  // Opt-in, local-account-only IPC. Deliberately separate from browser capture.
  // Never exposes the renderer's general-purpose Invoke dispatch.
  public sealed class AutomationPipe : IDisposable {
    readonly Core core;readonly string name;
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly Task loop;
    public AutomationPipe(Core core,string testName=null){this.core=core;name=String.IsNullOrEmpty(testName)?AutomationContract.PipeName:testName;loop=Task.Run((Func<Task>)Run);}
    static PipeSecurity Access(){
      var security=new PipeSecurity();security.SetAccessRuleProtection(true,false);
      security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
      security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
      return security;
    }
    static string SafeMessage(Exception error){
      string message=Regex.Replace(error.Message,@"(?i)\bhttps?://[^\s<>""']+","[URL redacted]");
      return message.Length>512?message.Substring(0,512):message;
    }
    async Task Run(){
      while(!stop.IsCancellationRequested){
        bool failed=false;
        try {
          using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,65536,65536,Access()))
          using(stop.Token.Register(()=>{try{pipe.Dispose();}catch{}})){
            await Task.Factory.FromAsync(pipe.BeginWaitForConnection,pipe.EndWaitForConnection,null).ConfigureAwait(false);
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(stop.Token)){
              limit.CancelAfter(15000);
              using(limit.Token.Register(()=>{try{pipe.Dispose();}catch{}})){
                object response;
                try{
                  var input=await AutomationContract.Read(pipe,limit.Token).ConfigureAwait(false);
                  limit.Token.ThrowIfCancellationRequested();
                  response=J.Obj("ok",true,"result",await core.Automation(input).ConfigureAwait(false));
                }catch(Exception e){response=J.Obj("ok",false,"error",SafeMessage(e));}
                await AutomationContract.Write(pipe,response,limit.Token).ConfigureAwait(false);
              }
            }
          }
        }catch(Exception){failed=true;}
        if(failed&&!stop.IsCancellationRequested)await Task.Delay(250).ConfigureAwait(false);
      }
    }
    public void Dispose(){stop.Cancel();}
    public Task Completion {get{return loop;}}
  }
}
