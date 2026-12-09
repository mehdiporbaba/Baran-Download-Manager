using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Provider credentials never enter ordinary settings, returned jobs or URLs in the Inbox.
  public sealed class DebridProviders {
    public static readonly string[] Ids = { "real-debrid", "alldebrid", "premiumize", "torbox", "mega-debrid" };
    readonly Dictionary<string, UserSecrets> vaults = new Dictionary<string, UserSecrets>();
    readonly NativeNetwork network; readonly RealDebrid real;
    readonly RealDebridDevice oauth;
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    readonly Dictionary<string, string> endpoints;
    readonly string jobsPath;
    readonly Dictionary<string, object> jobs;
    public DebridProviders(string root, NativeNetwork net, Dictionary<string, string> api = null) {
      network = net; jobsPath = Path.Combine(root, "debrid-jobs.json");
      jobs = File.Exists(jobsPath) ? J.Map(J.Decode(File.ReadAllText(jobsPath))) : J.Obj();
      foreach (string id in Ids) vaults[id] = new UserSecrets(root, id == "real-debrid" ? "connected-secrets" : "debrid-" + id);
      endpoints = api ?? new Dictionary<string, string> { {"real-debrid", "https://api.real-debrid.com/rest/1.0/"}, {"alldebrid", "https://api.alldebrid.com/v4/"}, {"premiumize", "https://www.premiumize.me/api/"}, {"torbox", "https://api.torbox.app/v1/api/"}, {"mega-debrid","https://www.mega-debrid.eu/api.php"} };
      real = new RealDebrid(vaults["real-debrid"], net, endpoints["real-debrid"]);
      oauth=new RealDebridDevice(root,net,vaults["real-debrid"]);
    }
    static string Id(string id) { if (!Ids.Contains(id)) throw new Exception("Unsupported Debrid provider"); return id; }
    public object[] Status() { lock (jobs) return Ids.Select(id => (object)J.Obj("id", id, "configured", vaults[id].Exists, "pending", jobs.ContainsKey(id) ? jobs[id] : null)).ToArray(); }
    public bool Configured { get { return vaults["real-debrid"].Exists; } }
    public void Save(string id, string token) {
      Id(id); gate.Wait(); try { bool changed = vaults[id].Read() != token; vaults[id].Write(token); if (id=="real-debrid")oauth.Forget();if (changed || token.Length == 0) Pending(id, null); } finally { gate.Release(); }
    }
    public async Task<object> OAuth(string action){await gate.WaitAsync().ConfigureAwait(false);try{string previous=vaults["real-debrid"].Read();var result=await oauth.Command(action).ConfigureAwait(false);if(J.Str(result,"state")=="connected"&&previous!=vaults["real-debrid"].Read())Pending("real-debrid",null);return result;}finally{gate.Release();}}
    public void Complete(string id) { Pending(Id(id), null); }
    void Pending(string id, object value) { lock (jobs) { if (value == null) jobs.Remove(id); else jobs[id] = value; J.Atomic(jobsPath, jobs); } }
    async Task<object> Call(string id, string route, string form = null) {
      string token = vaults[id].Read(); if (token.Length == 0) throw new Exception("Connect your " + id + " account first");
      var data = J.Decode(await network.Api(endpoints[id] + route, J.Obj("Authorization", "Bearer " + token), form).ConfigureAwait(false));
      bool ok = id == "torbox" ? J.Bool(data, "success") : J.Str(data, "status") == "success";
      if (!ok) {
        // Provider messages may echo submitted URLs or credentials. Return stable codes only.
        string code = id == "alldebrid" ? J.Str(J.Get(data, "error"), "code") : id == "torbox" ? J.Str(data, "error") : J.Str(data, "error", "request_failed");
        code = System.Text.RegularExpressions.Regex.IsMatch(code, "^[A-Za-z0-9_-]{1,80}$") ? code : "request_failed";
        throw new Exception(id + ": " + code + ". Check the account, quota and supported host.");
      }
      return id == "premiumize" ? data : J.Get(data, "data");
    }
    async Task<object> Mega(string action,string form=null,string query=""){
      string token=vaults["mega-debrid"].Read();if(token.Length==0)throw new InvalidOperationException("Connect your Mega-Debrid API token first");
      var result=J.Decode(await network.Api(endpoints["mega-debrid"]+"?action="+action+"&token="+Uri.EscapeDataString(token)+query,J.Obj(),form).ConfigureAwait(false));
      if(J.Str(result,"response_code")!="ok"){
        string code=J.Str(result,"response_code");
        if(!System.Text.RegularExpressions.Regex.IsMatch(code,"^[A-Za-z0-9_-]{1,60}$"))code="request_failed";
        throw new InvalidOperationException("Mega-Debrid: "+code+". Check the API token, premium access and quota.");
      }
      return result;
    }
    public static object Link(string url, string name, long size, string token = "") {
      var parsed = J.Url(url);
      if (token.Length > 0 && (url.Contains(token) || url.Contains(Uri.EscapeDataString(token)))) throw new Exception("Provider returned a credential-bearing URL; it was not saved");
      return J.Obj("url", parsed.AbsoluteUri, "fileName", J.SafeName(name.Length > 0 ? name : Path.GetFileName(parsed.AbsolutePath)), "size", Math.Max(0, size));
    }
    public async Task<object> Account(string id) {
      Id(id); if (id == "real-debrid") {await oauth.EnsureFresh().ConfigureAwait(false);return await real.Request("user", "").ConfigureAwait(false);}
      if(id=="mega-debrid"){
        // The documented API has no account-profile method. Validate its token
        // with a one-entry history request; never return or store the history.
        await Mega("getUserHistory",null,"&limit=1").ConfigureAwait(false);return J.Obj("username","Mega-Debrid","type","API token accepted");
      }
      var data = await Call(id, id == "alldebrid" ? "user" : id == "premiumize" ? "account/info" : "user/me").ConfigureAwait(false);
      if (id == "alldebrid") { var user = J.Get(data, "user"); return J.Obj("username", J.Str(user, "username"), "type", J.Bool(user, "isPremium") ? "premium" : "free"); }
      return J.Obj("username", id == "premiumize" ? J.Str(data, "customer_id") : "TorBox", "type", id == "premiumize" ? (J.Num(data, "premium_until") > J.Now()/1000 ? "premium" : "standard") : J.Str(data, "plan"));
    }
    static string CloudId(object job){
      string id=J.Str(job,"id");
      if(J.Str(job,"kind")!="cloud-torrent"||!System.Text.RegularExpressions.Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,80}$"))throw new InvalidOperationException("No valid Real-Debrid cloud torrent job");
      return id;
    }
    object CloudJob(){lock(jobs)return jobs.ContainsKey("real-debrid")?jobs["real-debrid"]:null;}
    async Task<object> CloudApi(string route,string form=null){
      await oauth.EnsureFresh().ConfigureAwait(false);
      string token=vaults["real-debrid"].Read();if(token.Length==0)throw new InvalidOperationException("Connect your Real-Debrid account first");
      string raw=await network.Api(endpoints["real-debrid"]+route,J.Obj("Authorization","Bearer "+token),form).ConfigureAwait(false);
      if(String.IsNullOrWhiteSpace(raw))return J.Obj();
      object result=J.Decode(raw);if(J.Get(result,"error")!=null)throw new InvalidOperationException("Real-Debrid cloud request failed; inspect your account");return result;
    }
    public async Task<object> Cloud(string action,object input,Func<object[],int> collect=null){
      await gate.WaitAsync().ConfigureAwait(false);
      try{
        object job=CloudJob();
        if(action=="start"){
          if(job!=null)throw new InvalidOperationException("A provider job already exists");
          string magnet=J.Str(input,"magnet");
          if(!J.Bool(input,"confirm")||magnet.Length>8192||!System.Text.RegularExpressions.Regex.IsMatch(magnet,@"^magnet:\?")||!System.Text.RegularExpressions.Regex.IsMatch(magnet,@"(?:\?|&)xt=urn:btih:(?:[a-fA-F0-9]{40}|[A-Z2-7]{32})(?:&|$)",System.Text.RegularExpressions.RegexOptions.IgnoreCase)||magnet.Any(Char.IsControl))throw new ArgumentException("Confirm authorized magnet submission and quota use");
          var created=await CloudApi("torrents/addMagnet","magnet="+Uri.EscapeDataString(magnet)).ConfigureAwait(false);
          string id=J.Str(created,"id");CloudId(J.Obj("kind","cloud-torrent","id",id));
          Pending("real-debrid",J.Obj("kind","cloud-torrent","id",id));
          return J.Obj("id",id,"status","submitted");
        }
        string jobId=CloudId(job);
        var info=await CloudApi("torrents/info/"+Uri.EscapeDataString(jobId)).ConfigureAwait(false);
        var files=J.List(J.Get(info,"files"));
        if(files.Length>1000)throw new InvalidOperationException("Cloud torrent exceeds file listing limit");
        if(action=="select"){
          if(!J.Bool(input,"confirm")||J.Str(info,"status")!="waiting_files_selection")throw new InvalidOperationException("Confirm selection for a waiting cloud torrent");
          var ids=J.List(J.Get(input,"ids")).Select(x=>Convert.ToInt32(x)).Distinct().ToArray();
          if(ids.Length==0||ids.Length>1000||ids.Any(x=>x<=0||!files.Any(file=>J.Num(file,"id")==x)))throw new ArgumentException("Select valid torrent files");
          await CloudApi("torrents/selectFiles/"+Uri.EscapeDataString(jobId),"files="+Uri.EscapeDataString(String.Join(",",ids))).ConfigureAwait(false);
          return J.Obj("id",jobId,"status","selection-submitted");
        }
        if(action=="collect"){
          if(!J.Bool(input,"confirm")||J.Str(info,"status")!="downloaded"||collect==null)throw new InvalidOperationException("Cloud torrent is not ready or collection not confirmed");
          var links=J.List(J.Get(info,"links"));if(links.Length==0||links.Length>1000)throw new InvalidOperationException("Unexpected cloud link count");
          var result=new List<object>();string token=vaults["real-debrid"].Read();
          foreach(var link in links){
            var resolved=await real.Request("unrestrict/link",J.Url(Convert.ToString(link)).AbsoluteUri).ConfigureAwait(false);
            result.Add(Link(J.Str(resolved,"url"),J.Str(resolved,"fileName"),J.Num(resolved,"size"),token));
          }
          int count=collect(result.ToArray());Pending("real-debrid",null);return J.Obj("added",count,"status","collected");
        }
        if(action!="inspect")throw new ArgumentException("Unknown cloud operation");
        return J.Obj("id",jobId,"status",J.Str(info,"status"),"progress",J.Num(info,"progress"),"files",files.Select(file=>J.Obj("id",J.Num(file,"id"),"name",J.SafeName(Path.GetFileName(J.Str(file,"path"))),"size",J.Num(file,"bytes"),"selected",J.Num(file,"selected")==1)).ToArray());
      }finally{gate.Release();}
    }
    public async Task<object> Resolve(string id, string input, bool checkPending = false) {
      Id(id); await gate.WaitAsync().ConfigureAwait(false);
      try {
        if(id=="real-debrid")await oauth.EnsureFresh().ConfigureAwait(false);
        string token = vaults[id].Read(); if (token.Length == 0) throw new Exception("Connect your " + id + " account first");
        string url = checkPending ? "" : J.Url(input).AbsoluteUri;
        object job; lock (jobs) job = jobs.ContainsKey(id) ? jobs[id] : null;
        if(J.Str(job,"kind")=="cloud-torrent")throw new InvalidOperationException("Use the cloud torrent controls for this job");
        if (!checkPending && job != null) throw new Exception("Check or forget the existing pending provider job before creating another");
        if (checkPending && job == null) throw new Exception("No pending provider job");
        var links = new List<object>();
        if (id == "real-debrid") links.Add(await real.Request("unrestrict/link", url).ConfigureAwait(false));
        else if(id=="mega-debrid"){
          if(checkPending)throw new InvalidOperationException("Mega-Debrid HTTP links do not use pending jobs");
          var result=await Mega("getLink","link="+Uri.EscapeDataString(url)).ConfigureAwait(false);
          links.Add(Link(J.Str(result,"debridLink"),J.Str(result,"filename"),J.Num(result,"filesize"),token));
        }else if (id == "premiumize") {
          var result = await Call(id, "transfer/directdl", "src=" + Uri.EscapeDataString(url)).ConfigureAwait(false);
          foreach (var item in J.List(J.Get(result, "content"))) links.Add(Link(J.Str(item, "link"), Path.GetFileName(J.Str(item, "path")), J.Num(item, "size"), token));
        } else if (id == "alldebrid") {
          var result = await Call(id, checkPending ? "link/delayed" : "link/unlock", checkPending ? "id=" + Uri.EscapeDataString(J.Str(job, "id")) : "link=" + Uri.EscapeDataString(url)).ConfigureAwait(false);
          if (J.Str(result, "link").Length == 0) {
            string delayed = checkPending ? J.Str(job, "id") : J.Str(result, "delayed");
            if (delayed.Length == 0) throw new Exception("AllDebrid requires a stream/quality selection; use its website for this link");
            if (checkPending && J.Num(result, "status") == 3) { Pending(id, null); throw new Exception("AllDebrid delayed job failed"); }
            Pending(id, J.Obj("id", delayed)); return J.Obj("pending", true, "links", new object[0]);
          }
          links.Add(Link(J.Str(result, "link"), J.Str(result, "filename"), J.Num(result, "filesize"), token));
        } else {
          string jobId;
          if (!checkPending) {
            var created = await Call(id, "webdl/createwebdownload", "link=" + Uri.EscapeDataString(url)).ConfigureAwait(false);
            jobId = J.Str(created, "webdownload_id"); if (jobId.Length == 0) throw new Exception("TorBox did not return a web-download ID");
            Pending(id, J.Obj("id", jobId));
          } else jobId = J.Str(job, "id");
          var listing = await Call(id, "webdl/mylist?id=" + Uri.EscapeDataString(jobId)).ConfigureAwait(false);
          var items = listing is Dictionary<string, object> ? new [] { listing } : J.List(listing);
          var ready = items.FirstOrDefault(item => J.Str(item, "id") == jobId && J.Bool(item, "download_finished"));
          if (ready == null) return J.Obj("pending", true, "links", new object[0]);
          foreach (var file in J.List(J.Get(ready, "files"))) {
            var result = await Call(id, "webdl/requestdl?token=" + Uri.EscapeDataString(token) + "&web_id=" + Uri.EscapeDataString(jobId) + "&file_id=" + Uri.EscapeDataString(J.Str(file, "id")) + "&redirect=false").ConfigureAwait(false);
            links.Add(Link(Convert.ToString(result), J.Str(file, "short_name", J.Str(file, "name")), J.Num(file, "size"), token));
            if (links.Count > 1000) throw new Exception("Provider result exceeds 1000 files");
          }
        }
        if (links.Count == 0 || links.Count > 1000) throw new Exception("Provider returned no usable files or too many files");
        var checkedLinks = links.Select(link => Link(J.Str(link, "url"), J.Str(link, "fileName"), J.Num(link, "size"), token)).ToArray();
        return J.Obj("pending", false, "links", checkedLinks);
      } finally { gate.Release(); }
    }
  }
}
