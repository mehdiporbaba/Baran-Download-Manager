using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class BrowserPipe : IDisposable {
    readonly CancellationTokenSource stop = new CancellationTokenSource();
    readonly PanelTransfer transfers;
    readonly Core core; readonly string pipeName; NamedPipeServerStream pipe;
    public BrowserPipe(Core app, string testName = null) { core = app; transfers = new PanelTransfer(app); pipeName = testName ?? "baran-download-manager-" + Regex.Replace(Environment.UserName, "[^a-zA-Z0-9_-]", "_"); Task.Run((Func<Task>)Run); }
    static async Task<byte[]> Read(Stream stream, int length, CancellationToken token) {
      var bytes = new byte[length]; int offset = 0;
      while (offset < length) { int count = await stream.ReadAsync(bytes, offset, length - offset, token).ConfigureAwait(false); if (count == 0) throw new EndOfStreamException(); offset += count; }
      return bytes;
    }
    async Task Run() {
      while (!stop.IsCancellationRequested) {
        try {
          var security = new PipeSecurity(); security.SetAccessRuleProtection(true, false);
          security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
          security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
          using (var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, security)) {
            pipe = server;
            await Task.Factory.FromAsync(server.BeginWaitForConnection, server.EndWaitForConnection, null).ConfigureAwait(false);
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token)) {
              timeout.CancelAfter(5000);
              using (timeout.Token.Register(server.Dispose)) {
                object result;
                try {
                  int length = BitConverter.ToInt32(await Read(server, 4, timeout.Token).ConfigureAwait(false), 0);
                  if (length < 1 || length > 256 * 1024) throw new Exception("Browser message exceeds 256 KB");
                  var request = J.Decode(Encoding.UTF8.GetString(await Read(server, length, timeout.Token).ConfigureAwait(false)));
                  string action = J.Str(request, "action");
                  if(action!="panelChunk" && action!="recentDownloads" && action!="ping")
                    core.Events.Log("browser","command","info",null,J.Obj("action",action,"url",J.Str(request,"url")));
                  if (action == "ping") result = J.Obj("ok", true, "version", core.Version, "downloadPrompt", true, "browserReview", true, "panelTransfer", true);
                  else if(action=="panelStart" || action=="panelChunk" || action=="panelEnd" || action=="panelAbort"){
                    timeout.CancelAfter(90000);
                    result=await transfers.Handle(request).ConfigureAwait(false);
                  }
                  else if(action=="recentDownloads"){
                    var snapshot=core.MobileSnapshot();
                    result=J.Obj("ok",true,"tasks",J.List(J.Get(snapshot,"tasks")).Take(20).ToArray(),"recaptures",BrowserRecapture.List(J.Now()));
                  }
                  else if(action=="recapture"){
                    timeout.CancelAfter(60000);
                    string ticket=J.Str(request,"ticket"),url=J.Url(J.Str(request,"url")).AbsoluteUri;
                    string id=BrowserRecapture.Claim(ticket,url,J.Now());
                    try{
                      await core.Replace(id,url,J.Obj()).ConfigureAwait(false);
                      BrowserRecapture.Complete(ticket);
                      result=J.Obj("ok",true,"replaced",true,"paused",true);
                    }catch{BrowserRecapture.Release(ticket);throw;}
                  }
                  else if(action=="sessionImport"){
                    string url=J.Url(J.Str(request,"url")).AbsoluteUri;
                    var headers=BrowserSessionPolicy.SessionHeaders(url,J.Str(request,"cookie"),J.Num(request,"expiresAt"),J.Now());
                    core.Inbox.AddSession(url,headers);core.BrowserImported(new[]{url});result=J.Obj("ok",true,"count",1,"sessionReview",true);
                  }
                  else {
                  if (action != "import") throw new Exception("Unsupported browser command");
                  var values = J.List(J.Get(request, "urls"));
                  foreach (object value in values) if (!(value is string)) throw new Exception("Invalid URL list");
                  bool download = J.Str(request, "intent") == "download";
                  if (download && values.Length != 1) throw new Exception("A download request must contain exactly one URL");
                  if (download) {
                    if (BrowserSessionPolicy.GoogleVerification(J.Url(Convert.ToString(values[0])))) throw new Exception("This Google verification file needs your browser session. Continue in the browser. / فایل تأیید گوگل باید در مرورگر واردشده دانلود شود.");
                  }
                  var urls=Array.ConvertAll(values, Convert.ToString);
                  int valid=urls.Count(url=>{try{J.Url(url);return true;}catch{return false;}});
                  int count = core.Inbox.Add(urls, "browser");
                  core.Events.Log("browser","import.completed","info",null,J.Obj("received",urls.Length,"added",count,
                    "duplicates",valid-count,"rejected",urls.Length-valid,"kind",download?"download_prompt":"collect"));
                  result = J.Obj("ok", true, "count", count);
                  if (download) { result = J.Obj("ok", true, "count", count, "downloadPrompt", true); core.BrowserDownloadRequested(Convert.ToString(values[0])); }
                  else core.BrowserImported(urls);
                  }
                } catch (Exception error) { core.Events.Error("browser","handoff_failed",null,error);result = J.Obj("ok", false, "error", error.Message); }
                byte[] body = Encoding.UTF8.GetBytes(J.Encode(result)); byte[] header = BitConverter.GetBytes(body.Length);
                await server.WriteAsync(header, 0, 4, timeout.Token).ConfigureAwait(false); await server.WriteAsync(body, 0, body.Length, timeout.Token).ConfigureAwait(false);
              }
            }
          }
          // A successful chunk immediately releases the pipe for the next frame.
          continue;
        } catch (Exception error) { if(!stop.IsCancellationRequested)core.Events.Error("browser","pipe_failed",null,error); }
        // Keep the recovery delay outside catch for the .NET Framework compiler.
        if (!stop.IsCancellationRequested) await Task.Delay(250).ConfigureAwait(false);
      }
    }
    public void Dispose() { stop.Cancel(); if (pipe != null) pipe.Dispose(); transfers.Dispose(); }
  }
}
