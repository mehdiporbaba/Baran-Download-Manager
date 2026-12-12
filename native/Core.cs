using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class Core : IDisposable {
    public readonly StateStore Store;
    public readonly Diagnostics Events;
    public readonly NativeNetwork Network;
    public readonly Links Inbox;
    public readonly Media Media;
    public readonly Torrents Torrent;
    public readonly MobileControl Mobile;
    readonly DebridProviders debrid;
    readonly RepositoryFiles repositoryFiles;
    readonly GalleryMonitor galleries;
    readonly object updateGate=new object();
    object preparedUpdate;string preparedUpdateTicket;long preparedUpdateExpires;
    readonly WakeScheduler wake;
    readonly bool testing;
    readonly object automationGate=new object();
    AutomationPipe automation;
    readonly LocalRpc rpc;
    readonly UserSecrets rpcVault;
    readonly SemaphoreSlim rpcSettings=new SemaphoreSlim(1,1);
    readonly HttpDownload http;
    readonly FtpTransport ftp;
    readonly ZipWorkbench zip;
    readonly SubscriptionMonitor subscriptions;
    readonly RateLimiter throttle = new RateLimiter();
    readonly Dictionary<string, DownloadRecord> records = new Dictionary<string, DownloadRecord>();
    readonly object gate = new object();
    readonly Action<object> emit;
    readonly Timer timer;
    readonly Dictionary<string, long> previous = new Dictionary<string, long>();
    readonly List<object> history = new List<object>();
    bool dirty; long saved,diagnosticProgressAt; int ticking; bool closed, routingChanging;
    readonly object archiveGate=new object();
    readonly CancellationTokenSource archiveStop=new CancellationTokenSource();
    Task archiveWork; long archivePoll;
    public Func<string, object[], Task<object>> Ui;
    public Action RevealBrowserImport;
    public string Runtime = "WebView2", Version = "2.2.3";
    public Core(string profile, string root, Action<object> notify, bool testing = false) {
      this.testing = testing;
      emit = notify; Store = new StateStore(profile); Events = new Diagnostics(profile); Network = new NativeNetwork(Store, Events);
      Events.Log("app","started","info",null,J.Obj("version",Version,"buildId",typeof(Core).Assembly.ManifestModule.ModuleVersionId.ToString("N"),"osVersion",Environment.OSVersion.Version.ToString(),"runtime",Environment.Version.ToString(),"proxyMode",J.Str(Store.Settings,"proxyMode"),"vpn",Network.Vpn.Enabled,"fusion",Network.Fusion.Enabled));
      debrid = new DebridProviders(profile, Network);
      repositoryFiles=new RepositoryFiles(Network);
      wake = new WakeScheduler(Path.Combine(root, "Baran Download Manager.exe"), testing);
      Mobile = new MobileControl(this, root);
      Inbox = new Links(Network, () => Emit(J.Obj("type", "links:changed")), profile);
      Media = new Media(Store, Network, root); Torrent = new Torrents(Store, root, testing);
      Torrent.RoutingLost=TorrentRoutingLost;
      galleries=new GalleryMonitor(Store,Media,assets=>{
        int count=Inbox.Add(assets.Select(a=>J.Str(a,"url")),"public-gallery-watch");
        foreach(var item in Inbox.List()){
          var asset=assets.FirstOrDefault(a=>J.Str(a,"url")==J.Str(item,"url"));
          if(asset!=null)Inbox.Patch(J.Str(item,"id"),J.Obj("fileName",J.Str(asset,"fileName")));
        }
        return count;
      },SubscriptionsAllowed);
      zip=new ZipWorkbench(Network,Store);
      ftp=new FtpTransport(Network,Store,throttle,Patch);
      http = new HttpDownload(Network, Store, throttle, Patch); throttle.Set(EffectiveHttpLimit());
      foreach (var value in Store.Tasks) {
        var data = new Dictionary<string, object>(value);
        data["speed"] = 0; data["eta"] = 0; data["connections"] = 0;
        string status = J.Str(data, "status");
        if (new [] { "downloading", "connecting", "verifying" }.Contains(status)) data["status"] = J.Bool(Store.Settings, "autoResume") ? "queued" : "paused";
        if (J.Str(data, "kind") == "torrent") { var meta = new Dictionary<string, object>(J.Map(J.Get(data, "torrent"))); meta["seeding"] = false; meta["uploadSpeed"] = 0; data["torrent"] = meta; data.Remove("nativeGid"); }
        if(J.Bool(data,"browserStream") && status!="completed"){
          data["status"]="error";data["error"]=PanelInterrupted;
        }
        records[J.Str(data, "id")] = new DownloadRecord(data);
      }
      subscriptions=new SubscriptionMonitor(Store,Network,EnqueueSubscription,SubscriptionsAllowed);
      rpc=new LocalRpc(this);rpcVault=new UserSecrets(profile,"local-rpc-secret");
      if(J.Bool(Store.Settings,"rpcEnabled")){try{rpc.Start((int)J.Num(Store.Settings,"rpcPort",6800),rpcVault.Read());}catch(Exception){Toast("error","Local RPC could not start; review its settings.");}}
      timer = new Timer(state => { if (Interlocked.Exchange(ref ticking, 1) == 0) Task.Run(async () => { try { await Tick().ConfigureAwait(false); } catch (Exception error) { Events.Error("scheduler","tick.failed",null,error); Toast("error", error.Message); } finally { Interlocked.Exchange(ref ticking, 0); } }); }, null, 1000, 1000);
      SyncWake(); SyncAutomation();
    }
    void SyncAutomation(){lock(automationGate){
      if(!closed&&J.Bool(Store.Settings,"automationEnabled")){if(automation==null)automation=new AutomationPipe(this,testing?Environment.GetEnvironmentVariable("BARAN_AUTOMATION_TEST_PIPE"):null);}
      else if(automation!=null){automation.Dispose();automation=null;}
    }}
    public async Task<object> Automation(object input){
      if(closed||!J.Bool(Store.Settings,"automationEnabled"))throw new InvalidOperationException("Local automation is disabled");
      string action=J.Str(input,"action");
      string[] allowed=action=="add"?new[]{"action","url","fileName","queueId","expectedSha256"}:action=="list"?new[]{"action"}:new[]{"action","id"};
      if(!(input is Dictionary<string,object>)||J.Map(input).Keys.Any(k=>!allowed.Contains(k)))throw new ArgumentException("Unexpected automation argument");
      if(action=="list")return MobileSnapshot();
      if(action=="add"){
        var url=J.Url(J.Str(input,"url"));
        var request=J.Obj("kind","http","url",url.AbsoluteUri,"fileName",J.Str(input,"fileName"),"queueId",J.Str(input,"queueId","main"),"expectedSha256",J.Str(input,"expectedSha256"));
        return J.Obj("id",J.Str(Add(request),"id"));
      }
      if(action!="status"&&action!="pause"&&action!="resume")throw new ArgumentException("Unsupported automation action");
      string id=J.Str(input,"id");var row=Find(id);
      if(action=="pause"&&J.Str(row.Data,"status")!="completed")await Pause(id).ConfigureAwait(false);
      else if(action=="resume")Resume(id);
      var data=row.Data;return J.Obj("id",id,"name",J.Str(data,"name"),"status",J.Str(data,"status"),"size",J.Num(data,"size"),"downloaded",J.Num(data,"downloaded"));
    }
    public bool HasHeadlessControl {get{return J.Bool(Store.Settings,"automationEnabled")||J.Bool(rpc.Status(),"running");}}
    public Dictionary<string,object>[] RpcRows(){lock(gate)return records.Values.OrderBy(r=>J.Num(r.Data,"order")).Select(r=>LocalRpc.Row(r.Data)).ToArray();}
    string RpcId(string gid){lock(gate){
      var matching=records.Values.Where(r=>LocalRpc.Gid(J.Str(r.Data,"id"))==gid).ToArray();
      if(matching.Length!=1)throw new ArgumentException("Unknown or ambiguous GID");return J.Str(matching[0].Data,"id");
    }}
    public Dictionary<string,object> RpcFind(string gid){return LocalRpc.Row(Find(RpcId(gid)).Data);}
    public object RpcGlobal(){var rows=RpcRows();var stats=Stats();return J.Obj("downloadSpeed",J.Num(stats,"downSpeed").ToString(),"uploadSpeed",J.Num(stats,"upSpeed").ToString(),"numActive",rows.Count(r=>J.Str(r,"status")=="active").ToString(),"numWaiting",rows.Count(r=>new[]{"waiting","paused"}.Contains(J.Str(r,"status"))).ToString(),"numStopped",rows.Count(r=>new[]{"complete","error","removed"}.Contains(J.Str(r,"status"))).ToString(),"numStoppedTotal",rows.Count(r=>new[]{"complete","error","removed"}.Contains(J.Str(r,"status"))).ToString());}
    public string RpcAdd(object input,bool torrent){lock(gate){if(closed||!J.Bool(Store.Settings,"rpcEnabled"))throw new InvalidOperationException("Local RPC is disabled");return LocalRpc.Gid(J.Str(Add(input,torrent),"id"));}}
    public async Task RpcControl(string gid,bool pause,CancellationToken token){
      token.ThrowIfCancellationRequested();if(closed||!J.Bool(Store.Settings,"rpcEnabled"))throw new InvalidOperationException("Local RPC disabled");
      string id=RpcId(gid);if(pause){if(J.Str(Find(id).Data,"status")!="completed")await Pause(id).ConfigureAwait(false);}else Resume(id);
    }
    async Task<object> ConfigureRpc(object input){
      await rpcSettings.WaitAsync().ConfigureAwait(false);
      try{
        if(closed)throw new InvalidOperationException("Baran is shutting down");
        bool enabled=J.Bool(input,"enabled");int port=(int)J.Num(input,"port",6800);
        if(port<1024||port>65535)throw new ArgumentException("Invalid local RPC port");
        // Rotation on the same bound port does not rely on Windows TCP
        // rebinding after recently closed connections.
        if(enabled&&rpc.IsPort(port)){
          if(J.Bool(input,"rotate")){string key=LocalRpc.NewSecret();rpcVault.Write(key);rpc.Rotate(key);}
          return rpc.Status(true);
        }
        lock(gate)Store.Patch(J.Obj("rpcEnabled",false));await rpc.Stop().ConfigureAwait(false);
        if(enabled){
          string key=rpcVault.Read();if(!LocalRpc.ValidSecret(key)||J.Bool(input,"rotate")){key=LocalRpc.NewSecret();rpcVault.Write(key);}
          rpc.Start(port,key);
          Exception saveFailure=null;
          try{lock(gate)Store.Patch(J.Obj("rpcEnabled",true,"rpcPort",port));}catch(Exception e){saveFailure=e;}
          if(saveFailure!=null){await rpc.Stop().ConfigureAwait(false);throw saveFailure;}
        }
        Emit(J.Obj("type","settings","settings",Store.Settings));return rpc.Status(true);
      }finally{rpcSettings.Release();}
    }
    void Emit(object value) {
      if(closed)return;
      if(J.Str(value,"type")=="task:update"||J.Str(value,"type")=="task:add"){
        var view=new Dictionary<string,object>(J.Map(value));view["task"]=ProtectedRequestState.PublicTask(J.Get(value,"task"));emit(view);
      }else emit(value);
    }
    public void Toast(string level, string message) { Emit(J.Obj("type", "toast", "level", level, "message", message)); }
    public DownloadRecord Find(string id) { lock (gate) { DownloadRecord value; if (!records.TryGetValue(id, out value)) throw new Exception("Download no longer exists"); return value; } }
    public string[] ActiveTaskIds() { lock (gate) return records.Values.Where(row => new [] { "connecting", "downloading", "verifying" }.Contains(J.Str(row.Data, "status"))).Select(row => J.Str(row.Data, "id")).ToArray(); }
    public void Patch(DownloadRecord record, Dictionary<string, object> values) {
      Dictionary<string, object> data;
      lock (gate) { data = new Dictionary<string, object>(record.Data); foreach (var item in values) data[item.Key] = item.Value; record.Metrics.Update(record.Data,data,TransferMetrics.Clock); data["updatedAt"] = J.Now(); record.Data = data; dirty = true; }
      if(values.ContainsKey("status") || values.ContainsKey("error"))
        Events.Log("task","state",J.Str(data,"status")=="error"?"error":"info",J.Str(data,"id"),J.Obj("state",J.Str(data,"status"),"reason",J.Str(data,"error"),"size",J.Num(data,"size"),"downloaded",J.Num(data,"downloaded"),"resumable",J.Bool(data,"resumable")));
      if (values.ContainsKey("status") || values.ContainsKey("error") || J.Now() - record.LastEmit >= 120) { record.LastEmit = J.Now(); Emit(J.Obj("type", "task:update", "task", data)); }
    }
    void Save() { lock (gate) { Store.Tasks = records.Values.Select(row => row.Data).ToList(); Store.Save(); dirty = false; saved = J.Now(); SyncWake(); } }
    long NextWake() { lock(gate) {
      long now=J.Now();var book=QueueRule.Book(Store.Settings);long earliest=0;
      foreach(var row in records.Values.Where(r=>J.Str(r.Data,"status")=="queued"||(J.Str(r.Data,"status")=="paused"&&J.Bool(r.Data,"queueHeld")))){
        var q=QueueRule.For(book,row.Data);
        long after=Math.Max(now,J.Num(row.Data,"startAt"));
        long start=q.NextOpening(after,TimeZoneInfo.Local);
        if(start>now&&(earliest==0||start<earliest))earliest=start;
      }
      return earliest;
    } }
    long EffectiveHttpLimit(){
      long normal=J.Num(Store.Settings,"globalSpeedLimit");
      if(!J.Bool(Store.Settings,"slowMode"))return normal;
      long slow=J.Num(Store.Settings,"slowModeLimit",262144);
      return normal==0?slow:Math.Min(normal,slow);
    }
    static bool Active(DownloadRecord row){return new[]{"connecting","downloading","verifying"}.Contains(J.Str(row.Data,"status"))||(J.Str(row.Data,"status")!="completed"&&row.Work!=null&&!row.Work.IsCompleted);}
    long wakeAttempt; string wakeError = "";
    void SyncWake() {
      if (wakeError.Length > 0 && J.Now() - wakeAttempt < 30000) return;
      wakeAttempt = J.Now();
      try { wake.Sync(J.Bool(Store.Settings, "wakeToRun"), NextWake()); wakeError = ""; }
      catch (Exception error) { if (wakeError != error.Message) Toast("error", error.Message); wakeError = error.Message; }
    }
    static long? StartAt(object input) {
      object raw = J.Get(input, "startAt"); if (raw == null) return null;
      long value = Convert.ToInt64(raw); if (value <= 0 || value > 8640000000000000L) throw new Exception("Invalid scheduled start time"); return value;
    }
    static bool MediaUrl(string url) { var value = new Uri(url); return new [] { "youtube.com", "www.youtube.com", "youtu.be", "m.youtube.com", "vimeo.com", "www.vimeo.com" }.Contains(value.Host); }
    static string ExpectedHash(object input) {
      string hash = J.Str(input, "expectedSha256").Trim().ToLowerInvariant();
      if (hash.Length > 0 && !System.Text.RegularExpressions.Regex.IsMatch(hash, "^[a-f0-9]{64}$")) throw new Exception("Enter a complete 64-character SHA-256 digest");
      return hash;
    }
    bool SubscriptionsAllowed(){return !closed&&!routingChanging&&!Network.Vpn.Enabled&&!Network.Fusion.Enabled&&J.Str(Store.Settings,"proxyMode")=="direct";}
    bool EnqueueSubscription(object input,string key){lock(gate){
      if(!SubscriptionsAllowed()||!QueueRule.Book(Store.Settings).ContainsKey(J.Str(input,"queueId","main")))throw new InvalidOperationException("Subscription route or queue changed");
      if(records.Values.Any(r=>J.Str(r.Data,"subscriptionKey")==key))return false;
      Add(input,true,key);return true;
    }}
    public Dictionary<string, object> Add(object input, bool torrent = false, string subscriptionKey = null) {
      if((Network.Vpn.Enabled||Network.Fusion.Enabled)&&torrent)Torrent.RequireRoutingSupport();
      if (Network.Fusion.Enabled && !torrent && (new [] { "youtube" }.Contains(J.Str(input, "kind")) || MediaUrlSafe(J.Str(input, "url")))) throw new Exception("Media downloads are unavailable in multiple-interface mode");
      long? start = StartAt(input); string url = J.Str(input, torrent ? "uri" : "url").Trim();
      string kind = torrent ? "torrent" : J.Str(input, "kind", "auto");
      bool isFtp=!torrent&&FtpTransport.IsUrl(url);
      if(isFtp){
        if(!Network.FtpAllowed)throw new InvalidOperationException("FTP/FTPS requires direct mode without VPN or selected adapters");
        if(kind!="auto"&&kind!="http")throw new ArgumentException("FTP requires a direct download");
        url=FtpTransport.Normalize(url).AbsoluteUri;FtpTransport.Credentials(url,J.Get(input,"headers"));kind="http";
      }else if (!torrent) { url = J.Url(url).AbsoluteUri; if (kind == "auto") kind = MediaUrl(url) ? "youtube" : "http"; if (!new [] { "http", "youtube" }.Contains(kind)) throw new Exception("Unsupported download kind"); }
      else if (!url.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase) && String.IsNullOrEmpty(J.Str(input, "data")) && !(Path.IsPathRooted(url) && File.Exists(url) && Path.GetExtension(url).Equals(".torrent", StringComparison.OrdinalIgnoreCase))) J.Url(url);
      string directory = J.Str(input, "dir", J.Str(Store.Settings, "downloadDir"));
      string name = J.Str(input, "fileName", J.Str(input, "name", ""));
      if (name.Length == 0) name = torrent ? "Torrent" : J.SafeName(Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath)));
      name = J.SafeName(name); string id = Guid.NewGuid().ToString("N");
      var destination=kind=="http"&&!isFtp&&J.Bool(input,"useDestinationRules")?DestinationRule.Match(Store.Settings,url,name):null;
      if(destination!=null){directory=destination.Folder;DestinationRule.CheckFolder(directory);}
      directory=Path.GetFullPath(directory);Directory.CreateDirectory(directory);
      if(destination!=null)DestinationRule.CheckFolder(directory);
      string expectedHash = ExpectedHash(input); long speedLimit = J.Num(input, "speedLimit");
      string[] mirrors=MirrorSources.Parse(J.Get(input,"mirrors"));
      if(mirrors.Length>0&&(isFtp||kind!="http"||expectedHash.Length!=64))throw new ArgumentException("Mirrors require a trusted full-file SHA-256 for a direct download");
      string queueId=J.Str(input,"queueId","main");
      if(!QueueRule.Book(Store.Settings).ContainsKey(queueId))throw new ArgumentException("Select an existing download queue");
      long priority=J.Num(input,"priority");
      if(priority< -10||priority>10)throw new ArgumentException("Invalid queue priority");
      if (speedLimit < 0 || speedLimit > 1099511627776L) throw new Exception("Invalid download speed limit");
      if (kind != "http" && (expectedHash.Length > 0 || speedLimit > 0)) throw new Exception("Per-download speed limits and SHA-256 checks currently support direct downloads");
      var data = J.Obj("id", id, "kind", kind, "url", url, "name", J.Str(input, "title", name), "fileName", name, "dir", directory,
        "status", "queued", "size", 0, "downloaded", 0, "speed", 0, "eta", 0, "connections", 0, "createdAt", J.Now(), "updatedAt", J.Now(),
        "category", Category(name), "headers", J.Get(input, "headers"), "maxConnections", J.Num(input, "connections", J.Num(Store.Settings, "connections")), "thumbnail", J.Get(input, "thumbnail"), "startAt", start, "speedLimit", speedLimit, "expectedSha256", expectedHash, "mirrors",mirrors,"queueId",queueId,"priority",priority);
      if(destination!=null){data["categoryLabel"]=destination.Label;data["destinationRuleId"]=destination.Id;}
      if(subscriptionKey!=null)data["subscriptionKey"]=subscriptionKey;
      if (kind == "youtube") { var youtube = new Dictionary<string, object>(J.Map(J.Get(input, "youtube"))); youtube["formatId"] = J.Get(youtube, "selector"); youtube["embedThumbnail"] = J.Bool(youtube, "thumbnail"); data["youtube"] = youtube; }
      if (torrent) {
        var meta = J.Obj("infoHash", "", "peers", 0, "seeds", 0, "uploadSpeed", 0, "uploaded", 0, "ratio", 0, "files", new object[0], "sequential", J.Bool(input, "sequential", true), "seeding", false);
        string source = J.Str(input, "data");
        if (source.Length > 48 * 1024 * 1024) throw new Exception("Torrent file exceeds 32 MB");
        if (source.Length > 0) { string folder = Path.Combine(Store.Root, "torrent-inputs"); Directory.CreateDirectory(folder); string file = Path.Combine(folder, id + ".torrent"); File.WriteAllBytes(file, Convert.FromBase64String(source)); meta["torrentFile"] = file; if (url.Length == 0) data["url"] = "file:" + file; }
        else if (File.Exists(url)) { if (new FileInfo(url).Length > 32 * 1024 * 1024) throw new Exception("Torrent file exceeds 32 MB"); string folder = Path.Combine(Store.Root, "torrent-inputs"); Directory.CreateDirectory(folder); string file = Path.Combine(folder, id + ".torrent"); File.Copy(url, file); meta["torrentFile"] = file; }
        data["torrent"] = meta; data["fileIndices"] = Torrents.FileIndices(J.Get(input,"fileIndices"));data["seedMinutes"]=Torrents.SeedMinutes(input,Store.Settings);data["seedRatioPercent"]=Torrents.SeedRatio(input,Store.Settings);
      }
      lock (gate) { data["order"] = records.Count == 0 ? 1 : records.Values.Max(row => J.Num(row.Data, "order")) + 1; records[id] = new DownloadRecord(data); dirty = true; }
      Events.Log("task","created","info",id,J.Obj("url",url,"kind",kind,"connections",J.Num(data,"maxConnections"),"state","queued"));
      Emit(J.Obj("type", "task:add", "task", data)); Save(); Schedule(); return data;
    }
    static bool MediaUrlSafe(string url) { try { return MediaUrl(url); } catch { return false; } }
    internal static string Category(string name) {
      string extension = Path.GetExtension(name).ToLowerInvariant();
      if (new [] { ".mp4", ".mkv", ".webm", ".avi", ".mov" }.Contains(extension)) return "video";
      if (new [] { ".mp3", ".m4a", ".wav", ".flac", ".ogg" }.Contains(extension)) return "audio";
      if (new [] { ".png", ".jpg", ".jpeg", ".webp", ".gif", ".svg" }.Contains(extension)) return "image";
      if (new [] { ".zip", ".rar", ".7z", ".tar", ".gz", ".iso" }.Contains(extension)) return "archive";
      if (new [] { ".exe", ".msi" }.Contains(extension)) return "app";
      if (new [] { ".pdf", ".txt", ".docx", ".xlsx", ".csv" }.Contains(extension)) return "document";
      return "other";
    }
    void Schedule() {
      lock (gate) {
        if (closed || routingChanging) return;
        var book=QueueRule.Book(Store.Settings);
        var used=records.Values.Where(Active).GroupBy(row=>QueueRule.For(book,row.Data).Id).ToDictionary(g=>g.Key,g=>g.Count());
        int slots=(int)J.Num(Store.Settings,"maxConcurrent",3)-used.Values.Sum();
        foreach(var row in records.Values.OrderByDescending(value=>J.Num(value.Data,"priority")).ThenBy(value=>J.Num(value.Data,"order"))) {
          if (slots <= 0) break;
          if(J.Bool(row.Data,"browserStream"))continue;
          if (J.Str(row.Data, "status") != "queued" || J.Num(row.Data, "startAt") > J.Now() || row.Refreshing || (row.Work != null && !row.Work.IsCompleted)) continue;
          if(Network.Fusion.Enabled||Network.Vpn.Enabled){
            string kind=J.Str(row.Data,"kind");
            if(kind=="torrent"&&!AriaRoutePolicy.PinsConfigured){Patch(row,J.Obj("status","paused","error","Selected-interface torrents require the verified Baran aria2 transport build","torrentRouteHeld",true));continue;}
            if(kind!="http"&&kind!="torrent"&&!(kind=="youtube"&&Network.Vpn.Enabled&&!Network.Fusion.Enabled))continue;
          }
          if(FtpTransport.IsUrl(J.Str(row.Data,"url"))){if(!Network.FtpAllowed)continue;}else if(J.Str(row.Data,"kind")=="http"&&Network.Usage.Exhausted)continue;
          var q=QueueRule.For(book,row.Data);int count;used.TryGetValue(q.Id,out count);
          if(!q.Allows(DateTime.Now)||count>=q.MaxConcurrent)continue;
          used[q.Id]=count+1;
          row.Cancel = new CancellationTokenSource(); Patch(row, J.Obj("status", "connecting", "error", null)); slots--;
          var record = row; row.Work = Task.Run(() => Execute(record));
        }
      }
    }
    // Describe the stored attempt, without inferring its creation version or
    // claiming that a URL-only request carries the browser's live response.
    void TraceTaskAttempt(string name,object data) {
      try {
        bool stream=J.Bool(data,"browserStream");
        string url=J.Str(data,"url");
        object requiresBrowser=stream?(object)true:null;
        if(!stream) { try { requiresBrowser=BrowserSessionPolicy.RequiresBrowser(url); } catch { } }
        Events.Log("task",name,"info",J.Str(data,"id"),J.Obj("kind",J.Str(data,"kind"),"url",url,
          "state",J.Str(data,"status"),"downloaded",J.Num(data,"downloaded"),
          "browserStream",stream,"requiresBrowser",requiresBrowser,
          "proxyMode",J.Str(Store.Settings,"proxyMode"),"vpn",Network.Vpn.Enabled,"fusion",Network.Fusion.Enabled));
      } catch { /* Diagnostics must not change the transfer or retry behavior. */ }
    }
    async Task Execute(DownloadRecord row) {
      using(Events.Scope(J.Str(row.Data,"id"))){
      TraceTaskAttempt("start",row.Data);
      try {
        string kind = J.Str(row.Data, "kind");
        if (kind == "http") { row.Limiter.Reset(J.Num(row.Data, "speedLimit")); if(FtpTransport.IsUrl(J.Str(row.Data,"url")))await ftp.Start(row,row.Cancel.Token).ConfigureAwait(false);else await http.Start(row, row.Cancel.Token).ConfigureAwait(false); }
        else if (kind == "youtube") await Media.Download(row, row.Cancel.Token, Patch).ConfigureAwait(false);
        else await DownloadTorrent(row).ConfigureAwait(false);
      } catch (DataBudgetReached) {
        if(row.Cancel.IsCancellationRequested)MarkPaused(row);
        else if(J.Bool(row.Data,"resumable"))Patch(row,J.Obj("status","paused","quotaHeld",true,"error","HTTP data budget reached","speed",0,"eta",0,"connections",0));
        else Patch(row,J.Obj("status","error","quotaHeld",false,"error","HTTP budget reached; server does not support safe resume. Partial file kept.","speed",0,"eta",0,"connections",0));
      } catch (OperationCanceledException) { MarkPaused(row); }
      catch (Exception error) { Events.Error("task","failed",null,error,J.Obj("phase","execute")); if (row.Cancel.IsCancellationRequested) MarkPaused(row); else Patch(row, J.Obj("status", "error", "error", error.Message, "speed", 0, "eta", 0, "connections", 0)); }
      finally { Network.Usage.Flush(); Save(); }
      if (J.Str(row.Data, "status") == "completed") {
        string archive=J.Str(row.Data,"archiveVerification");
        bool uncheckedFile = !J.Bool(row.Data,"sizeVerified",true) || archive.StartsWith("unverified",StringComparison.Ordinal) || archive=="group_damaged";
        Emit(J.Obj("type", "toast", "level", uncheckedFile ? "info" : "success", "message", (uncheckedFile ? "Downloaded (verification incomplete): " : "Completed: ") + J.Str(row.Data, "name")));
        Emit(J.Obj("type","download:finished","id",J.Str(row.Data,"id"),"outcome",uncheckedFile?"unchecked":"complete"));
      }else if(J.Str(row.Data,"status")=="error")Emit(J.Obj("type","download:finished","id",J.Str(row.Data,"id"),"outcome","error"));
      }
    }
    void MarkPaused(DownloadRecord row) {
      var update = J.Obj("status", J.Get(row.Data, "completedAt") != null && J.Num(row.Data, "size") > 0 && J.Num(row.Data, "downloaded") >= J.Num(row.Data, "size") ? "completed" : "paused", "speed", 0, "eta", 0, "connections", 0);
      if (J.Str(row.Data, "kind") == "torrent") { var meta = new Dictionary<string, object>(J.Map(J.Get(row.Data, "torrent"))); meta["seeding"] = false; meta["uploadSpeed"] = 0; update["torrent"] = meta; }
      Patch(row, update);
    }
    async Task DownloadTorrent(DownloadRecord row) {
      string gid = J.Str(row.Data, "nativeGid");
      string source = J.Str(row.Data, "url");
      if (String.IsNullOrEmpty(gid) && (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) && !File.Exists(J.Str(J.Get(row.Data, "torrent"), "torrentFile"))) {
        using (var response = await Network.Open(source, null, row.Cancel.Token).ConfigureAwait(false))
        using (row.Cancel.Token.Register(response.Close)) {
          if ((int)response.StatusCode != 200) throw new Exception("Torrent metadata download failed: HTTP " + (int)response.StatusCode);
          byte[] data = await NativeNetwork.Read(response.GetResponseStream(), 32 * 1024 * 1024, row.Cancel.Token).ConfigureAwait(false);
          string directory = Path.Combine(Store.Root, "torrent-inputs"); Directory.CreateDirectory(directory);
          string file = Path.Combine(directory, J.Str(row.Data, "id") + ".torrent"); File.WriteAllBytes(file, data);
          var meta = new Dictionary<string, object>(J.Map(J.Get(row.Data, "torrent"))); meta["torrentFile"] = file; Patch(row, J.Obj("torrent", meta));
        }
      }
      if (String.IsNullOrEmpty(gid)) { gid = await Torrent.Add(row).ConfigureAwait(false); Patch(row, J.Obj("nativeGid", gid)); }
      else await Torrent.Resume(gid).ConfigureAwait(false);
      using (row.Cancel.Token.Register(() => { Task.Run(() => Torrent.Pause(gid)); })) {
        while (true) {
          row.Cancel.Token.ThrowIfCancellationRequested();
          var status = await Torrent.Status(gid).ConfigureAwait(false); string state = J.Str(status, "status");
          if (state == "error" || state == "removed") throw new Exception(J.Str(status, "errorMessage", "Torrent transfer failed"));
          string follow = J.List(J.Get(status, "followedBy")).Select(Convert.ToString).FirstOrDefault();
          if (!String.IsNullOrEmpty(follow)) { gid = follow; Patch(row, J.Obj("nativeGid", gid)); await Torrent.ActivateMetadata(row,gid).ConfigureAwait(false); continue; }
          var files = J.List(J.Get(status, "files"));
          var selectedFiles = files.Where(file => J.Str(file,"selected") == "true").ToArray();
          long total = selectedFiles.Sum(file => J.Num(file,"length")), downloaded = selectedFiles.Sum(file => Math.Min(J.Num(file,"length"),J.Num(file,"completedLength")));
          bool metadataReady = !String.IsNullOrEmpty(J.Str(J.Get(J.Get(status,"bittorrent"),"info"),"name"));
          bool complete = state == "complete" || (metadataReady && selectedFiles.Length > 0 && downloaded >= total);
          var torrent = new Dictionary<string, object>(J.Map(J.Get(row.Data, "torrent")));
          torrent["infoHash"] = J.Str(status, "infoHash"); torrent["peers"] = J.Num(status, "connections"); torrent["seeds"] = J.Num(status, "numSeeders");
          torrent["uploadSpeed"] = J.Num(status, "uploadSpeed"); torrent["uploaded"] = J.Num(status, "uploadLength"); torrent["ratio"] = downloaded > 0 ? J.Num(status, "uploadLength") / (double)downloaded : 0;
          torrent["seeding"] = complete && state == "active";
          torrent["files"] = files.Select(file => J.Obj("name", Path.GetFileName(J.Str(file, "path")), "path", J.Str(file, "path"), "length", J.Num(file, "length"), "downloaded", J.Num(file, "completedLength"), "selected", J.Str(file, "selected") == "true")).ToArray();
          string name = J.Str(J.Get(J.Get(status, "bittorrent"), "info"), "name", J.Str(row.Data, "name"));
          var update = J.Obj("status", complete ? "completed" : state == "paused" ? "paused" : "downloading", "size", total, "downloaded", downloaded, "speed", J.Num(status, "downloadSpeed"), "connections", J.Num(status, "connections"), "torrent", torrent, "name", name);
          if (files.Length == 1) { update["filePath"] = J.Str(files[0], "path"); update["fileName"] = Path.GetFileName(J.Str(files[0], "path")); }
          if (complete && J.Get(row.Data, "completedAt") == null) update["completedAt"] = J.Now();
          Patch(row, update);
          if (state == "complete" || state == "paused") break;
          await Task.Delay(1000, row.Cancel.Token).ConfigureAwait(false);
        }
      }
    }
    public async Task Pause(string id,bool queueHold=false) {
      var row = Find(id); if (row.Refreshing) throw new Exception("Wait for link verification to finish");
      lock(gate){
        if(J.Bool(row.Data,"browserStream")){
          if(!queueHold && J.Str(row.Data,"status")=="downloading")UpdatePanel(id,J.Num(row.Data,"downloaded"),null,PanelInterrupted);
          return;
        }
        if(queueHold&&!new[]{"connecting","downloading","verifying"}.Contains(J.Str(row.Data,"status")))return;
        if(J.Str(row.Data,"status")!="completed")Patch(row,J.Obj("status","paused","speed",0,"eta",0,"connections",0,"queueHeld",queueHold,"quotaHeld",false));
      }
      if (row.Cancel != null) row.Cancel.Cancel();
      if (row.Work != null) await row.Work.ConfigureAwait(false);
      if (J.Str(row.Data, "kind") == "torrent") await Torrent.Pause(J.Str(row.Data, "nativeGid")).ConfigureAwait(false);
      Save();
    }
    public void Resume(string id) {
      var row = Find(id);
      TraceTaskAttempt("resume.requested",row.Data);
      if (row.Refreshing || (row.Work != null && !row.Work.IsCompleted)) throw new Exception("Wait for the current operation to stop");
      if(J.Bool(row.Data,"browserStream"))throw new InvalidOperationException(PanelInterrupted);
      if (!new [] { "paused", "error", "canceled" }.Contains(J.Str(row.Data, "status"))) return;
      if(J.Str(row.Data,"kind")=="torrent")Torrent.RequireRoutingSupport();
      Patch(row, J.Obj("status", "queued", "error", null,"queueHeld",false,"quotaHeld",false,"torrentRouteHeld",false)); Save(); Schedule();
    }
    void TorrentRoutingLost(string reason){
      lock(gate){foreach(var row in records.Values.Where(r=>J.Str(r.Data,"kind")=="torrent")){
        bool held=(row.Work!=null&&!row.Work.IsCompleted)||new[]{"queued","connecting","downloading"}.Contains(J.Str(row.Data,"status"))||J.Bool(J.Get(row.Data,"torrent"),"seeding")||(J.Str(row.Data,"nativeGid").Length>0&&J.Str(row.Data,"status")=="error");
        var change=J.Obj("nativeGid",null);
        if(held){var meta=new Dictionary<string,object>(J.Map(J.Get(row.Data,"torrent")));meta["seeding"]=false;meta["uploadSpeed"]=0;change["torrent"]=meta;change["status"]=J.Str(row.Data,"status")=="completed"?"completed":"paused";change["error"]=reason;change["torrentRouteHeld"]=true;change["speed"]=0;change["connections"]=0;if(row.Cancel!=null)row.Cancel.Cancel();}
        Patch(row,change);
      }}
    }
    async Task ResetTorrentRouting(){
      await Torrent.ResetRouting().ConfigureAwait(false);
      lock(gate){foreach(var row in records.Values.Where(r=>J.Str(r.Data,"kind")=="torrent"))Patch(row,J.Obj("nativeGid",null));}
    }
    public async Task Replace(string id, string url,object headers=null) {
      var row = Find(id);
      if(FtpTransport.IsUrl(J.Str(row.Data,"url")))throw new InvalidOperationException("FTP source replacement is not supported; keep the original partial file");
      if(J.Bool(row.Data,"browserStream"))throw new InvalidOperationException(PanelInterrupted);
      lock (gate) { if (J.Str(row.Data, "kind") != "http" || !new [] { "paused", "error" }.Contains(J.Str(row.Data, "status")) || row.Refreshing || (row.Work != null && !row.Work.IsCompleted)) throw new Exception("Pause the direct download first"); row.Refreshing = true; }
      try { var result = await http.Replace(row, url,headers).ConfigureAwait(false); result["status"] = "paused"; result["error"] = null; Patch(row, result); Save(); }
      finally { row.Refreshing = false; }
    }
    public async Task Remove(string id, bool delete) {
      var row = Find(id); await Pause(id).ConfigureAwait(false);
      if (J.Str(row.Data, "kind") == "torrent") await Torrent.Remove(J.Str(row.Data, "nativeGid")).ConfigureAwait(false);
      if (delete) {
        string directory = Path.GetFullPath(J.Str(row.Data, "dir")).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string file = J.Str(row.Data, "filePath");
        foreach (string target in new [] { file, file + ".pulse-part", file + ".pulse-meta" }) {
          if (String.IsNullOrEmpty(file) || !Path.GetFullPath(target).StartsWith(directory, StringComparison.OrdinalIgnoreCase)) continue;
          if (File.Exists(target)) File.Delete(target);
        }
      }
      lock (gate) records.Remove(id); Emit(J.Obj("type", "task:remove", "id", id)); Save();
    }
    void CheckArchiveSets(DownloadRecord[] tasks) {
      lock(archiveGate) {
        if(closed||archiveStop.IsCancellationRequested||(archiveWork!=null&&!archiveWork.IsCompleted)||J.Now()-archivePoll<3000)return;
        archivePoll=J.Now();
        archiveWork=Task.Run(async()=>{
          try {
            var settings=Store.Settings;
            var set=ArchiveSet.Next(tasks,settings);
            if(set==null)return;
            string result=await ArchiveIntegrity.TestGroup(set.First,set.Size,settings,archiveStop.Token).ConfigureAwait(false);
            if(!set.Unchanged(settings)||archiveStop.IsCancellationRequested)return;
            string verdict=result=="verified"?"group_verified":result=="damaged"?"group_damaged":result;
            lock(gate) {
              if(closed||set.Rows.Any(row=>!records.ContainsKey(J.Str(row.Data,"id"))||!Object.ReferenceEquals(records[J.Str(row.Data,"id")],row)||J.Str(row.Data,"status")!="completed"))return;
              foreach(var row in set.Rows)Patch(row,J.Obj("archiveVerification",verdict,"archiveGroupStamp",set.Stamp));
              Save();
            }
            if(verdict=="group_damaged")Toast("error","Multipart archive test found damaged data; files were preserved.");
            else if(verdict=="group_verified")Toast("info","Multipart archive set passed verification.");
          }catch(OperationCanceledException){}catch(Exception){if(!closed)Toast("info","Multipart archive test could not be completed; files were preserved.");}
        });
      }
    }
    async Task ApplyQueueWindows(){
      var book=QueueRule.Book(Store.Settings);DownloadRecord[] rows;
      lock(gate)rows=records.Values.ToArray();
      bool changed=false;
      foreach(var row in rows){
        var q=QueueRule.For(book,row.Data);
        if(!q.Allows(DateTime.Now)&&!row.Refreshing&&new[]{"connecting","downloading","verifying"}.Contains(J.Str(row.Data,"status"))){
          try{await Pause(J.Str(row.Data,"id"),true).ConfigureAwait(false);}catch(Exception error){Toast("info",error.Message);}
        }else if(q.Allows(DateTime.Now)&&J.Str(row.Data,"status")=="paused"&&J.Bool(row.Data,"queueHeld")&&(row.Work==null||row.Work.IsCompleted)){
          lock(gate){if(records.ContainsKey(J.Str(row.Data,"id"))&&J.Str(row.Data,"status")=="paused"&&J.Bool(row.Data,"queueHeld")){Patch(row,J.Obj("status","queued","queueHeld",false,"error",null));changed=true;}}
        }
      }
      if(changed)Save();
    }
    async Task Tick() {
      if(closed)return;
      if(J.Now()-diagnosticProgressAt>=5000){
        diagnosticProgressAt=J.Now();
        lock(gate){foreach(var row in records.Values.Where(Active))
          Events.Log("task","progress","info",J.Str(row.Data,"id"),J.Obj("state",J.Str(row.Data,"status"),"size",J.Num(row.Data,"size"),"downloaded",J.Num(row.Data,"downloaded"),"speed",J.Num(row.Data,"speed"),"connections",J.Num(row.Data,"connections")));}
      }
      subscriptions.Tick();
      galleries.Tick();
      long sessionNow=J.Now();
      lock(gate){foreach(var row in records.Values){
        var headers=new Dictionary<string,object>(J.Map(J.Get(row.Data,"headers")));
        if(BrowserSessionPolicy.ScrubExpired(headers,sessionNow))Patch(row,J.Obj("headers",headers));
      }}
      Inbox.ExpireSessions(sessionNow);
      if(!Network.Usage.Exhausted)lock(gate){foreach(var row in records.Values.Where(r=>J.Str(r.Data,"status")=="paused"&&J.Bool(r.Data,"quotaHeld")&&(r.Work==null||r.Work.IsCompleted)).ToArray())Patch(row,J.Obj("status","queued","quotaHeld",false,"error",null));}
      await ApplyQueueWindows().ConfigureAwait(false); Schedule();
      long down = 0, up = 0; DownloadRecord[] tasks; lock (gate) tasks = records.Values.ToArray();
      CheckArchiveSets(tasks);
      foreach (var row in tasks) {
        string id = J.Str(row.Data, "id"); long downloaded = J.Num(row.Data, "downloaded"), last;
        if (!previous.TryGetValue(id, out last)) last = downloaded;
        previous[id] = downloaded;
        long speed = J.Str(row.Data, "status") == "downloading" ? Math.Max(0, downloaded - last) : 0;
        if (J.Str(row.Data, "kind") == "http" && (J.Str(row.Data, "status") == "downloading" || J.Num(row.Data, "speed") > 0)) Patch(row, J.Obj("speed", speed, "eta", speed > 0 ? Math.Max(0, J.Num(row.Data, "size") - downloaded) / speed : 0));
        down += J.Num(row.Data, "speed"); up += J.Num(J.Get(row.Data, "torrent"), "uploadSpeed");
      }
      lock (gate) { history.Add(J.Obj("t", J.Now(), "down", down, "up", up)); if (history.Count > 90) history.RemoveAt(0); }
      Emit(J.Obj("type", "stats", "stats", Stats()));
      if (dirty && J.Now() - saved > 1500) Save();
      await Task.FromResult(0);
    }
    public object Stats() {
      Dictionary<string,object>[] values;object[] samples;
      lock(gate){values=records.Values.Select(row=>row.Data).ToArray();samples=history.ToArray();}
      return J.Obj("downSpeed", values.Sum(row => J.Num(row, "speed")), "upSpeed", values.Sum(row => J.Num(J.Get(row, "torrent"), "uploadSpeed")),
        "activeCount", values.Count(row => new [] { "connecting", "downloading", "verifying" }.Contains(J.Str(row, "status"))), "queuedCount", values.Count(row => J.Str(row, "status") == "queued"),
        "completedCount", values.Count(row => J.Str(row, "status") == "completed"), "totalDownloaded", values.Sum(row => J.Num(row, "downloaded")), "history", samples, "torrentEngine", Torrent.Ready ? "ready" : "idle", "ytdlp", Media.Status("yt-dlp"), "ffmpeg", Media.Status("ffmpeg"));
    }
    public object Snapshot() {
      object[] tasks;object settings;
      lock(gate){tasks=records.Values.Select(row=>(object)ProtectedRequestState.PublicTask(row.Data)).ToArray();settings=Store.Settings;}
      string directory = J.Str(Store.Settings, "downloadDir"); long free = 0; try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(directory))).AvailableFreeSpace; } catch { }
      return J.Obj("tasks", tasks, "settings", settings, "stats", Stats(), "system", J.Obj("platform", "win32", "version", Environment.OSVersion.VersionString, "appVersion", Version, "freeDisk", free, "downloadDir", directory, "defaultDir", directory, "runtime", J.Obj("electron", "", "chrome", Runtime, "node", ""), "maximized", false, "autoStartSupported", true));
    }
    // A task window must become useful without scanning all history, tool paths
    // or the destination drive. Its initial state is already held in memory.
    // Only presentation preferences and the public form of this task belong in
    // this view; proxy/session credentials and unrelated tasks never cross it.
    public object ProgressSnapshot(string taskId) {
      lock(gate) {
        DownloadRecord row;
        object[] tasks = !String.IsNullOrEmpty(taskId) && records.TryGetValue(taskId, out row)
          ? new object[] { ProtectedRequestState.PublicTask(row.Data) } : new object[0];
        return J.Obj("tasks", tasks, "settings", J.Obj("language", J.Str(Store.Settings, "language", "en"), "theme", J.Str(Store.Settings, "theme", "dark")));
      }
    }
    const string PanelInterrupted="The live browser transfer stopped. Click the original download again. / انتقال قطع شد. روی لینک اصلی دانلود دوباره کلیک کنید.";
    // A live response has no replayable URL. Only the origin belongs in history.
    public string BeginPanel(string url,string fileName,long size) {
      string id=Guid.NewGuid().ToString("N");
      var data=J.Obj("id",id,"kind","http","browserStream",true,"url",J.Url(url).GetLeftPart(UriPartial.Authority)+"/",
        "fileName",fileName,"name",fileName,"dir",J.Str(Store.Settings,"downloadDir"),"category",Category(fileName),
        "status","downloading","downloaded",0,"size",Math.Max(0L,size),"speed",0,"eta",0,"connections",1,
        "resumable",false,"queueId","main","priority",0,"createdAt",J.Now(),"updatedAt",J.Now());
      lock(gate){
        if(closed)throw new InvalidOperationException("Baran is closing");
        data["order"]=records.Count==0?1:records.Values.Max(r=>J.Num(r.Data,"order"))+1;
        records[id]=new DownloadRecord(data);
        try{Save();}catch{records.Remove(id);throw;}
      }
      Emit(J.Obj("type","task:add","task",data));
      TraceTaskAttempt("start",data);
      Events.Log("browser","transfer.started","info",id,J.Obj("url",url,"size",size,"browserStream",true,"state","downloading"));
      if(RevealBrowserImport!=null)RevealBrowserImport();
      return id;
    }
    public bool PanelActive(string id){
      DownloadRecord row;
      lock(gate)return !closed && records.TryGetValue(id,out row) && J.Bool(row.Data,"browserStream") && J.Str(row.Data,"status")=="downloading";
    }
    public void UpdatePanel(string id,long received,string finalPath,string error){
      lock(gate){
        DownloadRecord row;
        if(!records.TryGetValue(id,out row)||!J.Bool(row.Data,"browserStream")||J.Str(row.Data,"status")!="downloading")return;
        if(finalPath==null && error==null){Patch(row,J.Obj("downloaded",received));return;}
        if(finalPath==null)Patch(row,J.Obj("status","error","error",error??PanelInterrupted,"speed",0,"connections",0,"eta",0));
        else Patch(row,J.Obj("status","completed","fileName",Path.GetFileName(finalPath),"name",Path.GetFileName(finalPath),
          "filePath",finalPath,"downloaded",received,"size",received,"completedAt",J.Now(),"speed",0,"eta",0,"connections",0));
        Save();
      }
    }
    public void BrowserImported(IEnumerable<string> urls = null) {
      var canonical=new HashSet<string>(StringComparer.Ordinal);
      foreach(string url in urls??new string[0]) { try { canonical.Add(J.Url(url).AbsoluteUri); } catch { } }
      // Include existing rows so sending an already imported URL reveals it
      // even when a previous search or package filter would hide it.
      string[] ids=Inbox.List().Where(row=>canonical.Contains(J.Str(row,"url"))).Select(row=>J.Str(row,"id")).ToArray();
      lock(gate) {
        if(browserReady)Emit(J.Obj("type","navigate","view","links","linkIds",ids));
        else { pendingBrowserImport=true;pendingBrowserLinkIds.UnionWith(ids); }
      }
      if (RevealBrowserImport != null) RevealBrowserImport();
      Toast("info", "Browser links received. Review them in Link Grabber.");
    }
    bool browserReady,pendingBrowserImport; string pendingBrowserUrl;
    readonly HashSet<string> pendingBrowserLinkIds=new HashSet<string>(StringComparer.Ordinal);
    public void BrowserDownloadRequested(string url) {
      lock (gate) { if (browserReady) Emit(J.Obj("type", "open-add", "url", url)); else pendingBrowserUrl = url; }
      if (RevealBrowserImport != null) RevealBrowserImport();
    }
    public async Task<object> Invoke(string method, object[] args) {
      if(new[]{"snapshot","readClipboard","browserReady"}.Contains(method))return await InvokeCore(method,args).ConfigureAwait(false);
      string taskId=args.Length>0 && new[]{"pauseTask","cancelTask","resumeTask","retryTask","removeTask","openProgressWindow","exportDiagnostics","replaceUrl","scheduleTask","setTaskSpeedLimit","setTaskChecksum","setTaskCloseOnComplete","openTask","revealTask"}.Contains(method)?Convert.ToString(args[0]):null;
      using(Events.Scope(taskId)){
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        Events.Log("command","begin","info",taskId,J.Obj("action",method));
        try {
          object result=await InvokeCore(method,args).ConfigureAwait(false);
          Events.Log("command","complete","info",taskId,J.Obj("action",method,"elapsedMs",elapsed.ElapsedMilliseconds));
          return result;
        }catch(Exception error){Events.Error("command","failed",taskId,error,J.Obj("action",method,"elapsedMs",elapsed.ElapsedMilliseconds));throw;}
      }
    }
    async Task<object> InvokeCore(string method, object[] args) {
      Func<int, object> arg = index => index < args.Length ? args[index] : null;
      Func<int, string> str = index => Convert.ToString(arg(index)) ?? "";
      switch (method) {
        case "browserReady": {
          lock (gate) {
            browserReady = true;
            if(pendingBrowserImport) {
              Emit(J.Obj("type","navigate","view","links","linkIds",pendingBrowserLinkIds.ToArray()));
              pendingBrowserImport=false;pendingBrowserLinkIds.Clear();
            }
            if (pendingBrowserUrl != null) { Emit(J.Obj("type", "open-add", "url", pendingBrowserUrl)); pendingBrowserUrl = null; }
          } return null;
        }
        case "connected": return await Connected(str(0), arg(1)).ConfigureAwait(false);
        case "snapshot": return Snapshot();
        case "addDownload": return ProtectedRequestState.PublicTask(Add(arg(0)));
        case "addTorrent": return ProtectedRequestState.PublicTask(Add(arg(0), true));
        case "probe": if(FtpTransport.IsUrl(str(0)))return await ftp.Probe(str(0),arg(1),CancellationToken.None).ConfigureAwait(false);return await Network.Probe(str(0), arg(1)).ConfigureAwait(false);
        case "probeYoutube": return await Media.Probe(str(0)).ConfigureAwait(false);
        case "pauseTask": case "cancelTask": await Pause(str(0)).ConfigureAwait(false); return null;
        case "resumeTask": case "retryTask": Resume(str(0)); return null;
        case "replaceUrl": await Replace(str(0), str(1)).ConfigureAwait(false); return null;
        case "removeTask": await Remove(str(0), Convert.ToBoolean(arg(1))).ConfigureAwait(false); return null;
        case "scheduleTask": {
          var row = Find(str(0)); if(J.Bool(row.Data,"browserStream"))throw new InvalidOperationException(PanelInterrupted);
          if (row.Refreshing || (row.Work != null && !row.Work.IsCompleted) || !new [] { "paused", "queued", "error" }.Contains(J.Str(row.Data, "status"))) throw new Exception("Pause the download before scheduling");
          Patch(row, J.Obj("startAt", StartAt(J.Obj("startAt", arg(1))), "status", "queued", "error", null)); Save(); Schedule(); return null;
        }
        case "clearCompleted": { string[] ids; lock (gate) ids = records.Values.Where(row => J.Str(row.Data, "status") == "completed").Select(row => J.Str(row.Data, "id")).ToArray(); foreach (string id in ids) await Remove(id, false).ConfigureAwait(false); return null; }
        case "updateSettings": {
          var patch = J.Map(arg(0));
          if (patch.ContainsKey("vpnInterfaceId") || patch.ContainsKey("wakeToRun") || patch.ContainsKey("fusionRoutes") || patch.ContainsKey("queueRules") || patch.ContainsKey("feedRules") || patch.ContainsKey("torrentWatch") || patch.ContainsKey("rpcEnabled") || patch.ContainsKey("rpcPort") || patch.ContainsKey("destinationRules")) throw new Exception("Use Connected services to configure VPN binding and wake tasks");
          Network.ApplySettings(()=>Store.Patch(patch)); SyncAutomation(); throttle.Set(EffectiveHttpLimit()); await Torrent.Limits().ConfigureAwait(false); Emit(J.Obj("type", "settings", "settings", Store.Settings)); if (Ui != null) await Ui("applySettings", new object[0]).ConfigureAwait(false); Schedule(); return Store.Settings;
        }
        case "setSpeedLimit": return await Invoke("updateSettings", new object[] { J.Obj("globalSpeedLimit", Convert.ToInt64(arg(0))) }).ConfigureAwait(false);
        case "setTaskSpeedLimit": {
          var row = Find(str(0)); long limit = Convert.ToInt64(arg(1));
          if (J.Str(row.Data, "kind") != "http") throw new Exception("Per-download speed limits currently support direct downloads");
          if (limit < 0 || limit > 1099511627776L) throw new Exception("Invalid download speed limit");
          row.Limiter.Set(limit); Patch(row, J.Obj("speedLimit", limit)); Save(); return null;
        }
        case "setTaskChecksum": {
          var row = Find(str(0)); string hash = ExpectedHash(J.Obj("expectedSha256", str(1)));
          lock (gate) {
            if (J.Str(row.Data, "kind") != "http" || !new [] { "paused", "error" }.Contains(J.Str(row.Data, "status")) || (row.Work != null && !row.Work.IsCompleted)) throw new Exception("Pause the direct download before changing its expected checksum");
            if(J.Str(row.Data,"validatorMode")=="date-sha256"&&hash!=J.Str(row.Data,"pinnedSha256"))throw new InvalidOperationException("This partial is pinned to its original SHA-256. Start a new download to change it.");
            if(hash.Length==0&&J.List(J.Get(row.Data,"mirrors")).Length>0)throw new Exception("Mirror downloads require a trusted SHA-256");
            Patch(row, J.Obj("expectedSha256", hash, "checksum", null)); Save();
          } return null;
        }
        case "setTaskCloseOnComplete": {
          var row = Find(str(0)); Patch(row, J.Obj("closeProgressOnComplete", Convert.ToBoolean(arg(1)))); Save(); return null;
        }
        case "linksList": return Inbox.List();
        case "linksImport": return Inbox.Import(str(0));
        case "linksRemove": Inbox.Remove(J.List(arg(0))); return null;
        case "linksProbe": await Inbox.Probe(J.List(arg(0))).ConfigureAwait(false); return null;
        case "scanStart": return await Inbox.Scan(arg(0)).ConfigureAwait(false);
        case "scanCancel": Inbox.CancelScan(); return null;
        case "linksDownload": {
          var ids = J.List(arg(0)); if (ids.Length > 2000) throw new Exception("Maximum 2000 selected links"); int added = 0; var errors = new List<string>();
          foreach (object id in ids) try { var link = Inbox.Find(Convert.ToString(id)); Add(J.Obj("url", J.Str(link, "url"), "kind", "http", "dir", str(1), "fileName", J.Str(link, "fileName"), "headers", J.Get(link, "headers"), "startAt", arg(2))); Inbox.Remove(new [] { id }); added++; } catch (Exception error) { errors.Add(error.Message); }
          return J.Obj("added", added, "errors", errors.ToArray());
        }
        case "instagramCollect": {
          var assets = await Media.Instagram(str(0)).ConfigureAwait(false); int count = Inbox.Add(assets.Select(asset => J.Str(asset, "url")), str(0));
          foreach (object link in Inbox.List()) { var asset = assets.FirstOrDefault(item => J.Str(item, "url") == J.Str(link, "url")); if (asset != null) Inbox.Patch(J.Str(link, "id"), J.Obj("fileName", J.Str(asset, "fileName"), "source", str(0), "headers", J.Obj("Referer", "https://www.instagram.com/"))); } return count;
        }
        case "installGallery": await Media.Install(true).ConfigureAwait(false); return null;
        case "installYtDlp": await Media.Install(false).ConfigureAwait(false); Emit(J.Obj("type", "stats", "stats", Stats())); return J.Obj("ok", true, "message", "yt-dlp installed from the official release");
        case "rescanTools": Emit(J.Obj("type", "stats", "stats", Stats())); return null;
        case "githubSearch": case "githubRepo": return await Github(method, str(0), arg(1)).ConfigureAwait(false);
        default: if (Ui != null) return await Ui(method, args).ConfigureAwait(false); throw new Exception("Unsupported desktop action: " + method);
      }
    }
    async Task<object> Github(string method, string query, object page) {
      var headers = J.Obj("Accept", "application/vnd.github+json"); string token = J.Str(Store.Settings, "githubToken"); if (token.Length > 0) headers["Authorization"] = "Bearer " + token;
      string url;
      if (method == "githubSearch") url = "https://api.github.com/search/repositories?q=" + Uri.EscapeDataString(query) + "&per_page=30&page=" + Math.Max(1, page == null ? 1 : Convert.ToInt32(page));
      else { if (!System.Text.RegularExpressions.Regex.IsMatch(query, "^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$")) throw new Exception("Invalid repository name"); url = "https://api.github.com/repos/" + query; }
      var response = J.Decode(await Network.GithubText(url, headers).ConfigureAwait(false));
      if (method == "githubSearch") return J.Obj("total", J.Num(response, "total_count"), "items", J.List(J.Get(response, "items")).Select(MapRepo).ToArray());
      var result = MapRepo(response);
      var releases = J.List(J.Decode(await Network.GithubText(url + "/releases?per_page=30", headers).ConfigureAwait(false)));
      result["releases"] = releases.Where(release => !J.Bool(release, "draft")).Select(release => J.Obj("id", J.Get(release, "id"), "tagName", J.Str(release, "tag_name"), "name", J.Str(release, "name", J.Str(release, "tag_name")), "publishedAt", J.Get(release, "published_at"), "prerelease", J.Bool(release, "prerelease"), "draft", false, "htmlUrl", J.Get(release, "html_url"), "zipUrl", "https://github.com/" + query + "/archive/refs/tags/" + Uri.EscapeDataString(J.Str(release, "tag_name")) + ".zip", "tarballUrl", J.Get(release, "tarball_url"), "assets", J.List(J.Get(release, "assets")).Select(asset => J.Obj("id", J.Get(asset, "id"), "name", J.Str(asset, "name"), "size", J.Num(asset, "size"), "contentType", J.Str(asset, "content_type"), "downloadCount", J.Num(asset, "download_count"), "url", J.Str(asset, "browser_download_url"), "apiUrl", J.Str(asset, "url"))).ToArray())).ToArray();
      return result;
    }
    public object MobileSnapshot() { lock (gate) return J.Obj("stats", J.Obj("downSpeed", records.Values.Sum(row=>J.Num(row.Data,"speed")), "upSpeed", records.Values.Sum(row=>J.Num(J.Get(row.Data,"torrent"),"uploadSpeed"))), "tasks", records.Values.OrderByDescending(row => J.Num(row.Data, "createdAt")).Take(500).Select(row => J.Obj("id", J.Str(row.Data, "id"), "name", J.Str(row.Data, "name"), "status", J.Str(row.Data, "status"), "size", J.Num(row.Data, "size"), "downloaded", J.Num(row.Data, "downloaded"))).ToArray()); }
    object ConnectedStatus() { return J.Obj("debridConfigured", debrid.Configured, "providers", debrid.Status(), "mobile", Mobile.Status(true), "interfaces", VpnBinding.Interfaces(), "vpnInterfaceId", J.Str(Store.Settings, "vpnInterfaceId"), "fusionRoutes", J.Get(Store.Settings,"fusionRoutes"), "fusionStats",Network.Fusion.Snapshot(),"torrentRouting",Torrent.RoutingStatus(), "wakeEnabled", J.Bool(Store.Settings, "wakeToRun"), "wakeError", wakeError, "nextWake", NextWake()); }
    async Task<object> Connected(string action, object input) {
      switch (action) {
        case "status": return ConnectedStatus();
        case "browserRecaptureBegin": {
          lock(gate){
            var row=Find(J.Str(input,"id"));
            if(J.Bool(row.Data,"browserStream"))throw new InvalidOperationException(PanelInterrupted);
            if(J.Str(row.Data,"kind")!="http"||FtpTransport.IsUrl(J.Str(row.Data,"url"))||!new[]{"paused","error"}.Contains(J.Str(row.Data,"status"))||row.Refreshing||(row.Work!=null&&!row.Work.IsCompleted))throw new InvalidOperationException("Pause the direct download before browser recapture");
            return BrowserRecapture.Begin(J.Str(row.Data,"id"),J.Str(row.Data,"name"),J.Str(row.Data,"url"),J.Now());
          }
        }
        case "galleryWatch": return await galleries.Command(J.Str(input,"action"),input).ConfigureAwait(false);
        case "installTool": {
          await Media.InstallManaged(J.Str(input,"name"),false,J.Bool(input,"requirePublisherSignature")).ConfigureAwait(false);
          Emit(J.Obj("type", "stats", "stats", Stats())); return J.Obj("ok", true);
        }
        case "rollbackTool": await Media.InstallManaged(J.Str(input,"name"),true).ConfigureAwait(false);Emit(J.Obj("type","stats","stats",Stats()));return J.Obj("ok",true);
        case "galleryPreview": return await Media.GalleryPreview(J.Str(input,"url")).ConfigureAwait(false);
        case "galleryCollect": {
          var assets=Media.GallerySelection(J.Str(input,"previewId"),J.Get(input,"ids"));
          int count=Inbox.Add(assets.Select(a=>J.Str(a,"url")),"public-gallery");
          foreach(var item in Inbox.List()){
            var asset=assets.FirstOrDefault(a=>J.Str(a,"url")==J.Str(item,"url"));
            if(asset!=null)Inbox.Patch(J.Str(item,"id"),J.Obj("fileName",J.Str(asset,"fileName")));
          }
          return J.Obj("added",count);
        }
        case "openChromiumExtensionFolder": return await Ui("openChromiumExtensionFolder", new object[0]).ConfigureAwait(false);
        case "debridSave": debrid.Save(J.Str(input, "provider", "real-debrid"), J.Str(input, "token").Trim()); return ConnectedStatus();
        case "debridOAuth": return await debrid.OAuth(J.Str(input,"action")).ConfigureAwait(false);
        case "torrentDetails": {
          var row=Find(J.Str(input,"taskId"));if(J.Str(row.Data,"kind")!="torrent")throw new InvalidOperationException("Select a torrent task");
          var details=J.Map(await Torrent.Details(J.Str(row.Data,"nativeGid")).ConfigureAwait(false));
          details["seedMinutes"]=Torrents.SeedMinutes(row.Data,Store.Settings);details["seedRatioPercent"]=Torrents.SeedRatio(row.Data,Store.Settings);return details;
        }
        case "torrentConfigure": {
          var row=Find(J.Str(input,"taskId"));
          lock(gate){if(J.Str(row.Data,"kind")!="torrent"||!new[]{"paused","completed"}.Contains(J.Str(row.Data,"status"))||J.Bool(J.Get(row.Data,"torrent"),"seeding")||row.Refreshing||(row.Work!=null&&!row.Work.IsCompleted))throw new InvalidOperationException("Pause the torrent before changing its files or seed rules");row.Refreshing=true;}
          try{var patch=await Torrent.Configure(row,input).ConfigureAwait(false);Patch(row,patch);Save();return ProtectedRequestState.PublicTask(row.Data);}finally{lock(gate)row.Refreshing=false;}
        }
        case "debridAccount": return await debrid.Account(J.Str(input, "provider", "real-debrid")).ConfigureAwait(false);
        case "debridForget": debrid.Complete(J.Str(input, "provider", "real-debrid")); return ConnectedStatus();
        case "repositoryPreview": return await repositoryFiles.Preview(J.Str(input,"provider"),J.Str(input,"repository"),input).ConfigureAwait(false);
        case "repositoryQueue": return repositoryFiles.Queue(this,input);
        case "updateCheck": return await AppUpdate.Check(Network,Version).ConfigureAwait(false);
        case "updateQueue": {
          if(!J.Bool(input,"confirm"))throw new InvalidOperationException("Confirm download only");
          var update=await AppUpdate.Check(Network,Version).ConfigureAwait(false);
          if(!J.Bool(update,"available"))throw new InvalidOperationException("No newer stable release");
          if(J.Str(input,"version")!=J.Str(update,"version")||J.Str(input,"sha256")!=J.Str(update,"sha256"))throw new InvalidOperationException("Release changed; review its version and checksum again");
          var task=Add(J.Obj("kind","http","url",J.Str(update,"url"),"fileName",J.Str(update,"name"),"expectedSha256",J.Str(update,"sha256")));
          Patch(Find(J.Str(task,"id")),J.Obj("officialUpdate",J.Obj("version",J.Str(update,"version"),"sha256",J.Str(update,"sha256"),"size",J.Num(update,"size"))));Save();
          return ProtectedRequestState.PublicTask(task);
        }
        case "updatePrepare": {
          var row=Find(J.Str(input,"taskId"));var task=row.Data;
          if(J.Str(task,"status")!="completed"||J.Get(task,"officialUpdate")==null)throw new InvalidOperationException("Select a completed official update download");
          var update=await AppUpdate.Check(Network,Version).ConfigureAwait(false);
          if(J.Str(update,"version")!=J.Str(J.Get(task,"officialUpdate"),"version")||J.Str(update,"sha256")!=J.Str(task,"expectedSha256"))throw new InvalidOperationException("Official release metadata changed; download and review it again");
          byte[] manifest=await AppUpdate.SignedManifest(Network,update).ConfigureAwait(false);
          string app=System.Reflection.Assembly.GetExecutingAssembly().Location;
          var plan=await Task.Run(()=>UpdatePackage.Prepare(J.Str(task,"filePath"),manifest,app,Version,Store.Root)).ConfigureAwait(false);
          if(J.Str(plan,"version")!=J.Str(update,"version")||J.Str(plan,"sha256")!=J.Str(update,"sha256")||J.Num(plan,"size")!=J.Num(update,"size"))throw new InvalidDataException("Signed installer metadata does not match the reviewed release");
          lock(updateGate){preparedUpdate=plan;preparedUpdateTicket=Guid.NewGuid().ToString("N");preparedUpdateExpires=J.Now()+5*60*1000L;return J.Obj("ticket",preparedUpdateTicket,"expiresAt",preparedUpdateExpires,"version",J.Str(plan,"version"),"publisher",J.Str(plan,"publisher"),"signatureVerified",true);}
        }
        case "updateApply": {
          object plan;
          lock(updateGate){
            if(!J.Bool(input,"confirm")||preparedUpdate==null||J.Str(input,"ticket")!=preparedUpdateTicket||J.Now()>=preparedUpdateExpires)throw new InvalidOperationException("Review and confirm the verified installer again");
            if(testing||Ui==null)throw new InvalidOperationException("Installer handoff is available only in the desktop app");
            if(ActiveTaskIds().Length>0)throw new InvalidOperationException("Pause active downloads before installing the update");
            plan=preparedUpdate;preparedUpdate=null;preparedUpdateTicket=null;
          }
          return await Ui("installVerifiedUpdate",new[]{plan}).ConfigureAwait(false);
        }
        case "debridCloud": return await debrid.Cloud(J.Str(input,"action"),input,links=>{
          int count=Inbox.Add(links.Select(link=>J.Str(link,"url")),"real-debrid-cloud");
          foreach(var link in links)foreach(var item in Inbox.List())if(J.Str(item,"url")==J.Str(link,"url"))Inbox.Patch(J.Str(item,"id"),J.Obj("fileName",J.Str(link,"fileName"),"size",J.Num(link,"size")));
          return count;
        }).ConfigureAwait(false);
        case "debridCollect": {
          string provider = J.Str(input, "provider", "real-debrid");
          var result = await debrid.Resolve(provider, J.Str(input, "url"), J.Bool(input, "checkPending")).ConfigureAwait(false);
          object[] links = J.List(J.Get(result, "links"));
          int count = Inbox.Add(links.Select(link => J.Str(link, "url")), provider);
          foreach (object link in links) foreach (object item in Inbox.List()) if (J.Str(item, "url") == J.Str(link, "url")) Inbox.Patch(J.Str(item, "id"), J.Obj("fileName", J.Str(link, "fileName"), "size", J.Num(link, "size")));
          if (!J.Bool(result, "pending")) debrid.Complete(provider);
          return J.Obj("added", count, "pending", J.Bool(result, "pending"));
        }
        case "mobileStart": return Mobile.Start(J.Str(input,"address"),testing,J.Str(input,"certificateThumbprint"),J.Bool(input,"allowHttp"));
        case "mobileDeviceAdd": return Mobile.AddDevice(input);
        case "mobileDeviceRevoke": return Mobile.Revoke(J.Str(input,"id"));
        case "mobileStop": Mobile.Dispose(); return Mobile.Status();
        case "wake": {
          bool enable = J.Bool(input, "enabled"); wake.Sync(enable, NextWake()); Store.Patch(J.Obj("wakeToRun", enable)); wakeError = ""; Save(); return ConnectedStatus();
        }
        case "queueSave": {
          var rule=QueueRule.Parse(input);
          lock(gate){
            var list=QueueRule.ParseAll(J.Get(Store.Settings,"queueRules",new object[0])).Where(q=>q.Id!=rule.Id).Concat(new[]{rule}).Select(q=>q.Export()).ToArray();
            Store.Patch(J.Obj("queueRules",list));Save();
          }
          Emit(J.Obj("type","settings","settings",Store.Settings));Schedule();return J.Get(Store.Settings,"queueRules");
        }
        case "queueRemove": {
          string id=J.Str(input,"id");if(id=="main")throw new ArgumentException("The main queue cannot be removed");
          lock(gate){
            var rows=records.Values.Where(r=>QueueRule.IdOf(r.Data)==id).ToArray();
            if(rows.Any(Active))throw new InvalidOperationException("Stop the queue before removing it");
            foreach(var row in rows)Patch(row,J.Obj("queueId","main","queueHeld",false,"status",J.Str(row.Data,"status")=="queued"?"paused":J.Str(row.Data,"status")));
            Store.Patch(J.Obj("queueRules",QueueRule.ParseAll(J.Get(Store.Settings,"queueRules",new object[0])).Where(q=>q.Id!=id).Select(q=>q.Export()).ToArray()));Save();
          }
          Emit(J.Obj("type","settings","settings",Store.Settings));return J.Get(Store.Settings,"queueRules");
        }
        case "queueAssign": {
          string queue=J.Str(input,"queueId","main");long priority=J.Num(input,"priority");
          var ids=J.List(J.Get(input,"ids")).Select(Convert.ToString).Distinct().ToArray();
          if(ids.Length==0||ids.Length>500||priority< -10||priority>10)throw new ArgumentException("Invalid queue assignment");
          lock(gate){
            if(!QueueRule.Book(Store.Settings).ContainsKey(queue))throw new ArgumentException("Select an existing queue");
            var rows=ids.Select(Find).ToArray();
            if(rows.Any(r=>Active(r)||r.Refreshing))throw new InvalidOperationException("Pause selected tasks before assigning a queue");
            foreach(var row in rows)Patch(row,J.Obj("queueId",queue,"priority",priority,"queueHeld",false));
            Save();
          }
          Schedule();return J.Obj("updated",ids.Length);
        }
        case "portablePreferencesExport": return PortablePreferences.Export(Store.Settings);
        case "portablePreferencesPreview": return PortablePreferences.Parse(J.Get(input,"document"));
        case "portablePreferencesImport": {
          var patch=PortablePreferences.Parse(J.Get(input,"document"));
          if(!J.Bool(input,"confirmed"))throw new ArgumentException("Confirm preferences import after preview");
          await Invoke("updateSettings",new object[]{patch}).ConfigureAwait(false);
          return J.Obj("applied",patch.Count);
        }
        case "destinationRulesSave": {
          var rules=DestinationRule.ParseAll(J.Get(input,"rules")).Select(r=>r.Export()).ToArray();
          lock(gate){Store.Patch(J.Obj("destinationRules",rules));Save();}
          Emit(J.Obj("type","settings","settings",Store.Settings));return rules;
        }
        case "destinationPreview": {
          var rule=DestinationRule.Match(Store.Settings,J.Str(input,"url"),J.SafeName(J.Str(input,"fileName")));
          return rule==null?null:rule.Export();
        }
        case "replaceFromInbox": {
          var link=Inbox.Find(J.Str(input,"linkId"));
          await Replace(J.Str(input,"taskId"),J.Str(link,"url"),J.Get(link,"headers",J.Obj())).ConfigureAwait(false);
          return J.Obj("replaced",true);
        }
        case "linksPackageImport": return Inbox.ImportPackage(J.Get(input,"document"));
        case "linksPackageExport": return Inbox.ExportPackage(J.List(J.Get(input,"ids")),J.Str(input,"name"));
        case "rpcStatus": return rpc.Status(true);
        case "rpcConfigure": return await ConfigureRpc(input).ConfigureAwait(false);
        case "subscriptionStatus": return subscriptions.Status();
        case "subscriptionScan": return await subscriptions.ScanNow().ConfigureAwait(false);
        case "feedPreview": return await subscriptions.Preview(J.Str(input,"url"),CancellationToken.None).ConfigureAwait(false);
        case "feedRulesSave": {
          var rules=FeedRule.ParseAll(J.Get(input,"rules"));
          lock(gate){if(rules.Any(r=>!QueueRule.Book(Store.Settings).ContainsKey(r.QueueId)))throw new ArgumentException("Select an existing queue");Store.Patch(J.Obj("feedRules",rules.Select(r=>r.Export()).ToArray()));Save();}
          Emit(J.Obj("type","settings","settings",Store.Settings));return null;
        }
        case "torrentWatchSave": {
          var watch=TorrentWatch.Parse(input);if(watch.Enabled)watch.CheckFolder();
          lock(gate){if(!QueueRule.Book(Store.Settings).ContainsKey(watch.QueueId))throw new ArgumentException("Select an existing queue");Store.Patch(J.Obj("torrentWatch",watch.Export()));Save();}
          Emit(J.Obj("type","settings","settings",Store.Settings));return null;
        }
        case "zipPreview": case "zipExtract": {
          string id=J.Str(input,"taskId");object local=id.Length==0?null:Find(id).Data;
          return await zip.Run(input,local,action=="zipExtract").ConfigureAwait(false);
        }
        case "zipRepair": {
          object local;lock(gate){var row=Find(J.Str(input,"taskId"));if(row.Work!=null&&!row.Work.IsCompleted)throw new InvalidOperationException("Wait for the ZIP download to stop");local=row.Data;}
          return await zip.Repair(input,local).ConfigureAwait(false);
        }
        case "zipCancel": zip.Cancel();return null;
        case "dataBudget": return Network.Usage.Snapshot();
        case "siteRulesSave": {
          var rules=SiteRule.ParseAll(J.Get(input,"rules")).Select(r=>r.Export()).ToArray();
          lock(gate){Store.Patch(J.Obj("siteRules",rules));Save();}
          Emit(J.Obj("type","settings","settings",Store.Settings));return rules;
        }
        case "fusionStats": return Network.Fusion.Snapshot();
        case "fusion": {
          var profiles=FusionProfile.Parse(J.Get(input,"routes"));
          if(profiles.Length>0&&Network.Vpn.Enabled)throw new InvalidOperationException("Disable exclusive VPN binding before enabling multiple interfaces.");
          var available=VpnBinding.Interfaces().Select(value=>J.Str(value,"id")).ToArray();
          if(profiles.Any(p=>!available.Contains(p.Id,StringComparer.OrdinalIgnoreCase)))throw new ArgumentException("Select installed interfaces only.");
          lock(gate){if(routingChanging)throw new InvalidOperationException("Routing change already in progress");routingChanging=true;}
          try {
            string[] ids;lock(gate)ids=records.Values.Where(row=>row.Work!=null&&!row.Work.IsCompleted).Select(row=>J.Str(row.Data,"id")).ToArray();
            foreach(string id in ids)await Pause(id).ConfigureAwait(false);
            await ResetTorrentRouting().ConfigureAwait(false);
            Inbox.CancelScan();await zip.Stop().ConfigureAwait(false);
            Media.ConfigureRouting(()=>Network.Configure(()=>Store.Patch(J.Obj("fusionRoutes",profiles.Select(p=>p.Export()).ToArray(),"proxyMode","direct"))));
            Emit(J.Obj("type","settings","settings",Store.Settings));return ConnectedStatus();
          } finally {lock(gate)routingChanging=false;Schedule();}
        }
        case "vpn": {
          string id = J.Str(input, "id");
          if(id.Length>0&&Network.Fusion.Enabled)throw new InvalidOperationException("Disable multiple interfaces before selecting an exclusive VPN.");
          if (id.Length > 0 && !VpnBinding.Interfaces().Any(value => J.Str(value, "id") == id)) throw new Exception("Select an installed network interface");
          lock(gate){if(routingChanging)throw new InvalidOperationException("Routing change already in progress");routingChanging=true;}
          try{
            string[] ids; lock (gate) ids = records.Values.Where(row => row.Work != null && !row.Work.IsCompleted).Select(row => J.Str(row.Data, "id")).ToArray();
            foreach (string value in ids) await Pause(value).ConfigureAwait(false);
            await ResetTorrentRouting().ConfigureAwait(false);
            Inbox.CancelScan();await zip.Stop().ConfigureAwait(false); Media.ConfigureRouting(() => Network.Configure(() => Store.Patch(J.Obj("vpnInterfaceId", id, "proxyMode", "direct"))));
            Emit(J.Obj("type", "settings", "settings", Store.Settings)); return ConnectedStatus();
          }finally{lock(gate)routingChanging=false;Schedule();}
        }
        default: throw new Exception("Unsupported connected service action");
      }
    }
    static Dictionary<string, object> MapRepo(object repo) {
      string name = J.Str(repo, "full_name"), branch = J.Str(repo, "default_branch", "main");
      return J.Obj("id", J.Get(repo, "id"), "fullName", name, "name", J.Str(repo, "name"), "owner", J.Str(J.Get(repo, "owner"), "login"), "ownerAvatar", J.Get(J.Get(repo, "owner"), "avatar_url"), "description", J.Get(repo, "description"), "htmlUrl", J.Get(repo, "html_url"), "stars", J.Num(repo, "stargazers_count"), "forks", J.Num(repo, "forks_count"), "openIssues", J.Num(repo, "open_issues_count"), "language", J.Get(repo, "language"), "license", J.Get(J.Get(repo, "license"), "spdx_id"), "updatedAt", J.Get(repo, "updated_at"), "defaultBranch", branch, "topics", J.List(J.Get(repo, "topics")).Take(8).ToArray(), "archived", J.Bool(repo, "archived"), "private", J.Bool(repo, "private"), "zipUrl", "https://github.com/" + name + "/archive/refs/heads/" + Uri.EscapeDataString(branch) + ".zip");
    }
    public async Task Stop() {
      if (closed) return; closed = true; SyncAutomation(); timer.Dispose(); Mobile.Dispose(); Inbox.CancelScan();
      await rpcSettings.WaitAsync().ConfigureAwait(false);try{await rpc.Stop().ConfigureAwait(false);}finally{rpcSettings.Release();}
      await subscriptions.Stop().ConfigureAwait(false);
      await galleries.Stop().ConfigureAwait(false);
      repositoryFiles.Dispose();
      await zip.Stop().ConfigureAwait(false);
      Task checking; lock(archiveGate){archiveStop.Cancel();checking=archiveWork;}
      if(checking!=null)await checking.ConfigureAwait(false);
      DownloadRecord[] values; lock (gate) values = records.Values.ToArray();
      foreach (var row in values) if (row.Cancel != null) row.Cancel.Cancel();
      await Task.WhenAll(values.Where(row => row.Work != null).Select(row => row.Work)).ConfigureAwait(false);
      Save(); Inbox.Dispose(); Torrent.Dispose(); Network.Dispose(); archiveStop.Dispose();
      Events.Log("app","stopped","info",null);Events.Dispose();
    }
    public void Dispose() { Stop().GetAwaiter().GetResult(); }
  }
}
