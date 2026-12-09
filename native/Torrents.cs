using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class Torrents : IDisposable {
    readonly StateStore store; readonly string executable,applicationRoot; readonly bool testing;
    readonly SemaphoreSlim startGate = new SemaphoreSlim(1, 1);
    readonly object processGate=new object();
    readonly Timer routingTimer;
    readonly string secret = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    Process process;AriaRoutePolicy routePolicy;string routingFailure;int checkingRoutes; int port; bool closed,routeConfirmed,stoppingEngine;
    public Action<string> RoutingLost;
    public bool Ready { get { var current=process;try{return current!=null&&!current.HasExited;}catch(InvalidOperationException){return false;} } }
    public Torrents(StateStore state, string root, bool test) { store = state;applicationRoot=root; executable = Path.Combine(root, "bin", "aria2c.exe"); testing = test;routingTimer=new Timer(_=>CheckRoutes(),null,250,250); }
    public object RoutingStatus(){lock(processGate)return J.Obj("required",AriaRoutePolicy.Required(store.Settings),"protocol",AriaRoutePolicy.Protocol,"pinned",AriaRoutePolicy.PinsConfigured,"active",routeConfirmed&&routePolicy!=null&&Ready,"routeCount",routePolicy==null?0:routePolicy.Count,"error",routingFailure);}
    public void RequireRoutingSupport(){AriaRoutePolicy.RequirePinned(store.Settings);}
    void CheckRoutes(){
      if(closed||Interlocked.Exchange(ref checkingRoutes,1)!=0)return;
      try{
        Process owned;AriaRoutePolicy policy;lock(processGate){if(stoppingEngine||routingFailure!=null)return;owned=process;policy=routePolicy;}
        if(owned==null||policy==null)return;
        try{if(owned.HasExited)throw new IOException("Bound torrent engine stopped");policy.EnsureCurrent(store.Settings);}
        catch(Exception){
          const string reason="Selected torrent interface changed or disconnected. Transfers were paused; no default-route fallback was used.";
          lock(processGate){if(stoppingEngine||!Object.ReferenceEquals(process,owned)||!Object.ReferenceEquals(routePolicy,policy))return;routingFailure=reason;routeConfirmed=false;}
          try{if(!owned.HasExited)owned.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
          var notify=RoutingLost;if(notify!=null)try{notify(reason);}catch{}
        }
      }finally{Interlocked.Exchange(ref checkingRoutes,0);}
    }
    public async Task Start() {
      RequireRoutingSupport();
      await startGate.WaitAsync().ConfigureAwait(false);
      try {
        if (Ready) { if(routePolicy!=null)routePolicy.EnsureCurrent(store.Settings);else if(AriaRoutePolicy.Required(store.Settings))throw new InvalidOperationException("Restart the torrent engine to apply selected interfaces");return; }
        if (closed) throw new ObjectDisposedException("Torrent engine");
        await StopOwned().ConfigureAwait(false);
        var bound=AriaRoutePolicy.Required(store.Settings)?AriaRoutePolicy.Open(store.Root,applicationRoot,store.Settings):null;
        lock(processGate){routePolicy=bound;routingFailure=null;routeConfirmed=false;stoppingEngine=false;}
        string selectedExecutable=bound==null?executable:bound.Executable;
        if (!File.Exists(selectedExecutable)) throw new Exception("The bundled torrent engine is missing");
        var reserve = new TcpListener(IPAddress.Loopback, 0); reserve.Start(); port = ((IPEndPoint)reserve.LocalEndpoint).Port; reserve.Stop();
        // aria2 tries the requested port first, then a dynamic-range fallback.
        // Apply to both TCP peers and UDP DHT/trackers when another client owns it.
        string peerPorts = J.Num(store.Settings, "torrentPort", 51413) + ",49152-65535";
        var args = new List<string> { "--enable-rpc=true", "--rpc-listen-all=false", "--rpc-allow-origin-all=false", "--rpc-max-request-size=48M", "--rpc-listen-port=" + port,
          "--rpc-secret=" + secret, "--enable-color=false", "--console-log-level=error", "--summary-interval=0", "--disable-ipv6="+(bound==null?"false":"true"),
          "--continue=true", "--allow-overwrite=false", "--auto-file-renaming=false", "--check-integrity=true", "--follow-torrent=true",
          "--listen-port=" + peerPorts, "--dht-listen-port=" + peerPorts,
          "--max-overall-download-limit=" + J.Num(store.Settings, "torrentDownloadLimit"), "--max-overall-upload-limit=" + J.Num(store.Settings, "torrentUploadLimit") };
        if (testing) args.AddRange(new [] { "--enable-dht=false", "--enable-dht6=false", "--enable-peer-exchange=false", "--bt-enable-lpd=false" });
        if(bound!=null)args.AddRange(new[]{"--no-conf=true","--enable-dht6=false","--bt-enable-lpd=false","--async-dns=true"});
        var start=new ProcessStartInfo(selectedExecutable, String.Join(" ", args.Select(J.Quote))) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = store.Root, RedirectStandardOutput = true, RedirectStandardError = true };
        // A caller's environment cannot opt stock aria2 into a claimed policy.
        start.EnvironmentVariables.Remove(AriaRoutePolicy.EnvironmentKey);
        if(bound!=null)start.EnvironmentVariables[AriaRoutePolicy.EnvironmentKey]=bound.FilePath;
        Process owned=Process.Start(start);if(owned==null)throw new IOException("Torrent engine could not be started");
        lock(processGate)process=owned;
        owned.BeginOutputReadLine(); owned.BeginErrorReadLine();
        Exception last = null;
        for (int i = 0; i < 60; i++) {
          if (owned.HasExited) throw new Exception("Torrent engine exited with code " + owned.ExitCode);
          object version=null;try { version=await Rpc("getVersion").ConfigureAwait(false); } catch (Exception error) { last = error; }
          if(version!=null){if(bound!=null){AriaRoutePolicy.Handshake(version,bound.Count);bound.EnsureCurrent(store.Settings);lock(processGate){if(routingFailure!=null)throw new IOException(routingFailure);routeConfirmed=true;}}return;}
          await Task.Delay(100).ConfigureAwait(false);
        }
        throw new Exception("Torrent engine did not become ready", last);
      } catch {
        // A failed startup must not leave a half-ready child that future Start
        // calls mistake for a usable engine. Only this owned child is stopped.
        Process failed;AriaRoutePolicy policy;lock(processGate){failed=process;process=null;policy=routePolicy;routePolicy=null;routeConfirmed=false;}
        if(failed!=null){try{if(!failed.HasExited)failed.Kill();}catch{}try{failed.Dispose();}catch{}}if(policy!=null)policy.Dispose();
        throw;
      } finally { startGate.Release(); }
    }
    async Task<object> Rpc(string method, params object[] args) {
      var values = new List<object> { "token:" + secret }; values.AddRange(args);
      byte[] body = Encoding.UTF8.GetBytes(J.Encode(J.Obj("jsonrpc", "2.0", "id", Guid.NewGuid().ToString("N"), "method", "aria2." + method, "params", values.ToArray())));
      var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/jsonrpc");
      request.Proxy = null; request.Method = "POST"; request.ContentType = "application/json"; request.ContentLength = body.Length; request.Timeout = 10000;
      using (var timeout = new CancellationTokenSource(10000))
      using (timeout.Token.Register(request.Abort)) {
      using (var output = await request.GetRequestStreamAsync().ConfigureAwait(false)) await output.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
      using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
      using (var input = new StreamReader(response.GetResponseStream())) {
        var result = J.Map(J.Decode(await input.ReadToEndAsync().ConfigureAwait(false)));
        if (result.ContainsKey("error")) throw new Exception("Torrent engine: " + J.Str(J.Get(result, "error"), "message"));
        return J.Get(result, "result");
      }
      }
    }
    public async Task Limits() { if (Ready) await Rpc("changeGlobalOption", J.Obj("max-overall-download-limit", J.Num(store.Settings, "torrentDownloadLimit").ToString(), "max-overall-upload-limit", J.Num(store.Settings, "torrentUploadLimit").ToString())).ConfigureAwait(false); }
    public static int[] FileIndices(object raw){
      if(raw==null)return new int[0];
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList)&&!(raw is int[]))throw new ArgumentException("Expected torrent file indices");
      var values=raw is int[]?((int[])raw).Cast<object>().ToArray():J.List(raw);
      if(values.Length>4096)throw new ArgumentException("At most 4096 torrent file selections");
      var result=new List<int>();
      foreach(var value in values){long n;if(!Int64.TryParse(Convert.ToString(value),out n)||n<0||n>99999)throw new ArgumentException("Invalid torrent file index");result.Add((int)n);}
      return result.Distinct().OrderBy(x=>x).ToArray();
    }
    public static long SeedMinutes(object input,object settings){
      long n=StrictNumber(input,"seedMinutes",J.Bool(settings,"seedAfterComplete")?Int32.MaxValue:0);
      if(n<0||(n>525600&&n!=Int32.MaxValue))throw new ArgumentException("Invalid torrent seeding duration");return n;
    }
    public static long SeedRatio(object input,object settings){
      long n=StrictNumber(input,"seedRatioPercent",0);
      if(n<0||n>10000)throw new ArgumentException("Invalid torrent seed ratio");return n;
    }
    static long StrictNumber(object input,string key,long fallback){
      object value=J.Get(input,key);if(value==null)return fallback;long number;
      if(!Int64.TryParse(Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture),System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out number))throw new ArgumentException("Invalid torrent option: "+key);
      return number;
    }
    public static string[] Trackers(object input){
      if(input==null)return new string[0];
      var strings=input as string[];var raw=strings==null?J.List(input):strings.Cast<object>().ToArray();
      if(strings==null&&!(input is object[])&&!(input is System.Collections.ArrayList))throw new ArgumentException("Expected a list of tracker URLs");
      if(raw.Length>32)throw new ArgumentException("At most 32 tracker URLs");
      var result=new List<string>();foreach(var value in raw){
        string text=Convert.ToString(value);Uri uri;
        if(text==null||text.Length>2048||text.Any(c=>c<33||c==127||c==',')||!Uri.TryCreate(text,UriKind.Absolute,out uri)||!new[]{"http","https","udp"}.Contains(uri.Scheme)||uri.UserInfo.Length>0||uri.Host.Length==0||uri.Fragment.Length>0||(uri.Scheme=="udp"&&(uri.Port<1||uri.Port>65535)))throw new ArgumentException("Invalid tracker URL");
        result.Add(uri.AbsoluteUri);
      }
      return result.Distinct(StringComparer.Ordinal).ToArray();
    }
    public static void ValidateFiles(object status,string directory,int[] selection){
      var files=J.List(J.Get(status,"files"));if(files.Length==0||files.Length>100000)throw new InvalidDataException("Torrent file metadata is unavailable or too large");
      var indices=new HashSet<int>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      string root=Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar;
      foreach(var file in files){
        long index=J.Num(file,"index",-1);if(index<1||index>100000||!indices.Add((int)index-1))throw new InvalidDataException("Invalid torrent file metadata");
        string path=Path.GetFullPath(J.Str(file,"path"));
        if(!path.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Torrent path escaped its destination");
        string relative=path.Substring(root.Length).Replace(Path.DirectorySeparatorChar,'/');
        if(!RepositoryFiles.SafeRelative(relative)||!names.Add(relative))throw new InvalidDataException("Unsafe or case-colliding torrent file path");
        DestinationRule.CheckFolder(Path.GetDirectoryName(path));
      }
      foreach(string name in names){var parts=name.Split('/');for(int i=1;i<parts.Length;i++)if(names.Contains(String.Join("/",parts.Take(i))))throw new InvalidDataException("Torrent file/directory collision");}
      if(selection.Any(i=>!indices.Contains(i)))throw new ArgumentException("A selected torrent file is not present in the metadata");
    }
    public static void ValidateExistingFiles(object status,object previous){
      var owned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      string hash=J.Str(status,"infoHash");
      if(hash.Length>0&&hash.Equals(J.Str(previous,"infoHash"),StringComparison.OrdinalIgnoreCase)){
        foreach(var file in J.List(J.Get(previous,"files")))
          if(J.Bool(file,"selected")||J.Num(file,"downloaded")>0)owned.Add(Path.GetFullPath(J.Str(file,"path")));
      }
      foreach(var file in J.List(J.Get(status,"files"))){
        string path=Path.GetFullPath(J.Str(file,"path"));
        if(Directory.Exists(path))throw new IOException("A directory already occupies a torrent file path");
        if(!File.Exists(path))continue;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||!owned.Contains(path))throw new IOException("Torrent destination already exists outside this task: "+Path.GetFileName(path));
      }
    }
    public async Task ActivateMetadata(DownloadRecord record,string gid){
      var status=await Status(gid).ConfigureAwait(false);var indices=FileIndices(J.Get(record.Data,"fileIndices"));ValidateFiles(status,J.Str(record.Data,"dir"),indices);ValidateExistingFiles(status,J.Get(record.Data,"torrent"));
      if(indices.Length>0)await Rpc("changeOption",gid,J.Obj("select-file",String.Join(",",indices.Select(i=>(i+1).ToString())))).ConfigureAwait(false);
      if(J.Str(status,"status")=="paused")await Resume(gid).ConfigureAwait(false);
    }
    public async Task<object> Details(string gid){
      if(!Regex.IsMatch(gid??"",@"^[a-fA-F0-9]{16}$"))throw new ArgumentException("Torrent metadata is not ready");
      var status=await Status(gid).ConfigureAwait(false);var peers=J.Str(status,"status")=="active"?J.List(await Rpc("getPeers",gid).ConfigureAwait(false)):new object[0];
      var trackers=J.List(J.Get(J.Get(status,"bittorrent"),"announceList")).SelectMany(J.List).Select(value=>{Uri uri;return Uri.TryCreate(Convert.ToString(value),UriKind.Absolute,out uri)?uri.GetLeftPart(UriPartial.Authority):"";}).Where(s=>s.Length>0).Distinct().Take(32).ToArray();
      return J.Obj("status",J.Str(status,"status"),"files",J.List(J.Get(status,"files")).Select(f=>J.Obj("index",J.Num(f,"index")-1,"name",Path.GetFileName(J.Str(f,"path")),"length",J.Num(f,"length"),"downloaded",J.Num(f,"completedLength"),"selected",J.Str(f,"selected")=="true")).ToArray(),"trackers",trackers,"peers",peers.Take(256).Select(p=>J.Obj("address",J.Str(p,"ip"),"port",J.Num(p,"port"),"downloadSpeed",J.Num(p,"downloadSpeed"),"uploadSpeed",J.Num(p,"uploadSpeed"),"seeder",J.Str(p,"seeder")=="true")).ToArray());
    }
    public async Task<Dictionary<string,object>> Configure(DownloadRecord record,object input){
      string gid=J.Str(record.Data,"nativeGid");var status=await Status(gid).ConfigureAwait(false);
      if(J.Str(status,"status")!="paused")throw new InvalidOperationException("Pause the torrent before changing its files or seed rules");
      var indices=FileIndices(J.Get(input,"fileIndices",J.Get(record.Data,"fileIndices")));
      ValidateFiles(status,J.Str(record.Data,"dir"),indices);ValidateExistingFiles(status,J.Get(record.Data,"torrent"));
      var requested=new Dictionary<string,object>(record.Data);foreach(var item in J.Map(input))requested[item.Key]=item.Value;
      long minutes=SeedMinutes(requested,store.Settings),ratio=SeedRatio(requested,store.Settings);
      var options=J.Obj("select-file",indices.Length==0?String.Join(",",J.List(J.Get(status,"files")).Select(f=>J.Num(f,"index").ToString())):String.Join(",",indices.Select(i=>(i+1).ToString())),"seed-time",minutes.ToString(System.Globalization.CultureInfo.InvariantCulture),"seed-ratio",(ratio/100.0).ToString(System.Globalization.CultureInfo.InvariantCulture));
      if(J.Map(input).ContainsKey("trackers")){
        if(!J.Bool(input,"confirmTrackers"))throw new ArgumentException("Confirm adding trackers; they can see your network address and torrent hash");
        options["bt-tracker"]=String.Join(",",Trackers(J.Get(input,"trackers")));
      }
      await Rpc("changeOption",gid,options).ConfigureAwait(false);
      return J.Obj("fileIndices",indices,"seedMinutes",minutes,"seedRatioPercent",ratio);
    }
    public async Task<string> Add(DownloadRecord record) {
      await Start().ConfigureAwait(false);
      var options = J.Obj("dir", J.Str(record.Data, "dir"), "seed-time", SeedMinutes(record.Data,store.Settings).ToString(System.Globalization.CultureInfo.InvariantCulture), "seed-ratio", (SeedRatio(record.Data,store.Settings)/100.0).ToString(System.Globalization.CultureInfo.InvariantCulture), "bt-save-metadata", "true", "bt-prioritize-piece", J.Bool(J.Get(record.Data, "torrent"), "sequential", true) ? "head=64M,tail=1M" : "");
      var indices=FileIndices(J.Get(record.Data,"fileIndices"));
      if(indices.Length>0)options["select-file"]=String.Join(",",indices.Select(i=>(i+1).ToString()));
      var torrent = J.Get(record.Data, "torrent"); string file = J.Str(torrent, "torrentFile");
      string gid;
      if (!String.IsNullOrEmpty(file) && File.Exists(file)) {
        options["pause"]="true";
        gid = Convert.ToString(await Rpc("addTorrent", Convert.ToBase64String(File.ReadAllBytes(file)), new object[0], options).ConfigureAwait(false));
        Exception failure=null;try{await ActivateMetadata(record,gid).ConfigureAwait(false);}catch(Exception error){failure=error;}
        if(failure!=null){await RemoveFailed(gid).ConfigureAwait(false);throw failure;}
      }
      else {
        string uri = J.Str(record.Data, "url");
        if (!uri.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase)) J.Url(uri);
        options["pause-metadata"]="true";
        gid = Convert.ToString(await Rpc("addUri", new object[] { uri }, options).ConfigureAwait(false));
      }
      return gid;
    }
    async Task RemoveFailed(string gid){try{await Rpc("forceRemove",gid).ConfigureAwait(false);}catch{}}
    public async Task<object> Status(string gid) { if(routingFailure!=null)throw new IOException(routingFailure);return await Rpc("tellStatus", gid).ConfigureAwait(false); }
    public async Task Pause(string gid) { if (Ready && !String.IsNullOrEmpty(gid)) { try { await Rpc("forcePause", gid).ConfigureAwait(false); } catch { } } }
    public async Task Resume(string gid) { if(routingFailure!=null)throw new IOException(routingFailure);if(routePolicy!=null)routePolicy.EnsureCurrent(store.Settings);else if(AriaRoutePolicy.Required(store.Settings))throw new InvalidOperationException("The running torrent engine has no selected-interface policy");await Rpc("unpause", gid).ConfigureAwait(false); }
    public async Task Remove(string gid) { if (Ready && !String.IsNullOrEmpty(gid)) { try { await Rpc("forceRemove", gid).ConfigureAwait(false); } catch { } } }
    async Task StopOwned(){
      Process owned;AriaRoutePolicy policy;lock(processGate){stoppingEngine=true;routeConfirmed=false;owned=process;policy=routePolicy;}
      try{if(owned!=null){
        if(!owned.HasExited){
          var stop=Rpc("shutdown");await Task.WhenAny(stop,Task.Delay(1500)).ConfigureAwait(false);
          if(stop.IsCompleted){try{await stop.ConfigureAwait(false);}catch{}}
          else{var observer=stop.ContinueWith(t=>{var ignored=t.Exception;},TaskContinuationOptions.OnlyOnFaulted);}
        }
        if(!await Task.Run(()=>owned.WaitForExit(1500)).ConfigureAwait(false)){
          owned.Kill();if(!await Task.Run(()=>owned.WaitForExit(1500)).ConfigureAwait(false))throw new IOException("The owned torrent engine did not stop; routing changes remain blocked");
        }
      }}catch{lock(processGate)stoppingEngine=false;throw;}
      lock(processGate){if(Object.ReferenceEquals(process,owned)){process=null;routePolicy=null;}stoppingEngine=false;}
      if(owned!=null)owned.Dispose();if(policy!=null)policy.Dispose();
    }
    public async Task ResetRouting(){await startGate.WaitAsync().ConfigureAwait(false);try{await StopOwned().ConfigureAwait(false);routingFailure=null;}finally{startGate.Release();}}
    public void Dispose(){closed=true;routingTimer.Dispose();ResetRouting().GetAwaiter().GetResult();}
  }
}
