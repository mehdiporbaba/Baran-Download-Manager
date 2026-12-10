using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class DownloadRecord {
    public Dictionary<string, object> Data;
    public CancellationTokenSource Cancel;
    public Task Work;
    public bool Refreshing;
    public long LastEmit;
    public readonly TransferMetrics Metrics=new TransferMetrics();
    public readonly RateLimiter Limiter = new RateLimiter();
    public DownloadRecord(Dictionary<string, object> data) { Data = data; }
  }
  public sealed class RateLimiter {
    readonly object gate = new object(); double available, updated = Clock; long limit;
    static double Clock { get { return 1000.0 * Stopwatch.GetTimestamp() / Stopwatch.Frequency; } }
    public void Set(long bytes) { lock (gate) { if (limit == bytes) return; limit = bytes; available = 0; updated = Clock; } }
    public void Reset(long bytes) { lock (gate) { limit = bytes; available = 0; updated = Clock; } }
    public async Task Consume(int bytes, CancellationToken token) {
      // Spend accrued tokens, never reserve time in the future. A canceled
      // worker therefore leaves no throttle debt for other tasks or resume.
      while (bytes > 0) {
        token.ThrowIfCancellationRequested(); int wait;
        lock (gate) {
          if (limit <= 0) return;
          double now = Clock;
          available = Math.Min(Math.Max(65536.0, limit / 5.0), available + Math.Max(0, now - updated) * limit / 1000.0); updated = now;
          int chunk = Math.Min(65536, bytes);
          if (available >= chunk) { available -= chunk; bytes -= chunk; continue; }
          wait = (int)Math.Min(200, Math.Max(1, Math.Ceiling((chunk - available) * 1000.0 / limit)));
        }
        await Task.Delay(wait, token).ConfigureAwait(false);
      }
    }
  }
  public sealed class HttpDownload {
    internal static readonly object paths = new object();
    readonly NativeNetwork network; readonly StateStore store; readonly RateLimiter throttle;
    readonly Action<DownloadRecord, Dictionary<string, object>> patch;
    public HttpDownload(NativeNetwork net, StateStore state, RateLimiter limiter, Action<DownloadRecord, Dictionary<string, object>> update) { network = net; store = state; throttle = limiter; patch = update; }
    static bool StrongETag(string value) { return System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^\\\"[^\\\"\\r\\n]*\\\"$"); }
    static string HttpDate(string value){
      DateTimeOffset date;
      if(!DateTimeOffset.TryParseExact(value??"","r",System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AssumeUniversal|System.Globalization.DateTimeStyles.AdjustToUniversal,out date)||date>DateTimeOffset.UtcNow.AddMinutes(5))return "";
      return date.ToString("r",System.Globalization.CultureInfo.InvariantCulture);
    }
    static bool ValidSha(string value){return System.Text.RegularExpressions.Regex.IsMatch(value??"","^[0-9a-fA-F]{64}$");}
    static bool DateBound(object meta){return HttpDate(J.Str(meta,"lastModified")).Length>0&&ValidSha(J.Str(meta,"dateSha256"));}
    static bool IsWrongHtml(string type, string file) {
      string mime = (type ?? "").Split(';')[0].Trim().ToLowerInvariant(), ext = Path.GetExtension(file).ToLowerInvariant();
      return (mime == "text/html" || mime == "application/xhtml+xml") && ext.Length > 0 && !new [] { ".html", ".htm", ".xhtml", ".txt" }.Contains(ext);
    }
    // A second GET is bounded to the last received bytes plus one extra byte.
    // It is a size check, not a proof of the whole file's authenticity.
    async Task<bool> ConfirmUnknownEnd(string url, Uri served, string etag, string modified, IDictionary<string,string> headers, string part, long got, CancellationToken token,string routeId=null) {
      // Do not replay a redirected/session-dependent request to another origin.
      if (served != J.Url(url) || BrowserSessionPolicy.RequiresBrowser(url)) return false;
      long from = Math.Max(0, got - 4096);
      using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token)) {
        limit.CancelAfter(15000);
        try {
          using (var response = await network.Open(url, headers, limit.Token, from, got, false,routeId).ConfigureAwait(false))
          using (limit.Token.Register(response.Close)) {
            var nextTag = response.Headers["ETag"] ?? "";
            var nextModified = response.Headers["Last-Modified"] ?? "";
            if ((!String.IsNullOrEmpty(etag) && nextTag.Length > 0 && etag != nextTag) ||
                (!String.IsNullOrEmpty(modified) && nextModified.Length > 0 && modified != nextModified)) return false;
            string encoding = response.Headers["Content-Encoding"] ?? "";
            if (encoding.Length > 0 && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) return false;
            bool sameTag = StrongETag(etag) && etag == nextTag;
            int status = (int)response.StatusCode;
            if (status == 200) {
              if (!sameTag || response.ContentLength < 0) return false;
              if (response.ContentLength > got) throw new InvalidDataException("The response ended before the file's confirmed size. The partial file was kept.");
              return response.ContentLength == got;
            }
            if (status == 416 && got == 0 && response.Headers["Content-Range"] == "bytes */0") return true;
            if (status != 206 || got == 0) return false;
            var match = System.Text.RegularExpressions.Regex.Match(response.Headers["Content-Range"] ?? "", @"^bytes (\d+)-(\d+)/(\d+|\*)$");
            long first, last, total = -1;
            if (!match.Success || !Int64.TryParse(match.Groups[1].Value, out first) || !Int64.TryParse(match.Groups[2].Value, out last) || first != from || last < got - 1 || last > got) return false;
            if (match.Groups[3].Value != "*" && (!Int64.TryParse(match.Groups[3].Value, out total) || total <= last)) return false;
            if (response.ContentLength >= 0 && response.ContentLength != last - first + 1) return false;
            int overlap = checked((int)(got - from)), wanted = checked((int)(last - first + 1));
            var remote = new byte[wanted]; var local = new byte[overlap];
            using (var stream = response.GetResponseStream()) {
              int read = 0; while (read < wanted) { int n = await stream.ReadAsync(remote, read, wanted-read, limit.Token).ConfigureAwait(false); if (n == 0) return false; read += n; }
            }
            using (var file = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read)) {
              file.Position = from; int read = 0; while (read < overlap) { int n = await file.ReadAsync(local, read, overlap-read, limit.Token).ConfigureAwait(false); if (n == 0) return false; read += n; }
            }
            if (!local.SequenceEqual(remote.Take(overlap))) return false;
            if (last >= got || total > got) throw new InvalidDataException("The response ended before the file's confirmed size. The partial file was kept.");
            return total == got;
          }
        } catch (InvalidDataException) { throw; }
        catch (Exception error) {
          token.ThrowIfCancellationRequested();
          if (error is IOException || error is WebException || error is OperationCanceledException || error is ObjectDisposedException || error is InvalidOperationException) return false;
          throw;
        }
      }
    }
    async Task<string[]> VerifyRoutes(DownloadRecord task,object meta,CancellationToken token) {
      if(!network.Fusion.Enabled)return null;
      var ids=network.Fusion.AvailableIds();
      if(ids.Length==0)throw new IOException("No selected interface is connected");
      if(!J.Bool(meta,"resumable")||!StrongETag(J.Str(meta,"etag")))return new[]{ids[0]};
      string url=J.Str(meta,"finalUrl"),tag=J.Str(meta,"etag"),digest=J.Str(meta,"serverSha256");
      long total=J.Num(meta,"size");
      int count=(int)Math.Min(4096,total);
      byte[] reference=null;var accepted=new List<string>();
      foreach(string id in ids){
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
          limit.CancelAfter(20000);
          try {
            var headers=NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),url,NativeNetwork.Headers(J.Get(task.Data,"headers")));
            foreach(string key in headers.Keys.Where(k=>k.Equals("If-Range",StringComparison.OrdinalIgnoreCase)).ToArray())headers.Remove(key);
            headers["If-Range"]=tag;
            using(await network.Budget.Enter(url,limit.Token).ConfigureAwait(false))
            using(var response=await network.Open(url,headers,limit.Token,0,count-1,false,id).ConfigureAwait(false))
            using(limit.Token.Register(response.Close)){
              string encoding=response.Headers["Content-Encoding"]??"";
              if((int)response.StatusCode!=206||response.Headers["ETag"]!=tag||response.Headers["Content-Range"]!="bytes 0-"+(count-1)+"/"+total||(encoding.Length>0&&!encoding.Equals("identity",StringComparison.OrdinalIgnoreCase)))continue;
              string hash=IntegrityDigest.WholeSha256(206,response.Headers);
              if(hash.Length>0&&digest.Length>0&&hash!=digest)continue;
              byte[] sample=await NativeNetwork.Read(response.GetResponseStream(),count,limit.Token).ConfigureAwait(false);
              if(sample.Length!=count||(reference!=null&&!reference.SequenceEqual(sample)))continue;
              if(reference==null)reference=sample;
              if(digest.Length==0&&hash.Length>0)digest=hash;
              accepted.Add(id);
            }
          }catch(Exception error){
            token.ThrowIfCancellationRequested();
            if(!(error is IOException)&&!(error is WebException)&&!(error is OperationCanceledException)&&!(error is InvalidOperationException))throw;
          }
        }
      }
      if(accepted.Count==0)throw new InvalidDataException("None of the selected interfaces confirmed the same file version; partial data kept.");
      return accepted.ToArray();
    }
    sealed class SliceResult {
      public byte[] Bytes;public int Read;public Exception Error;public string Digest="";
    }
    async Task<SliceResult> ReadSlice(DownloadRecord task,object meta,long start,int count,string[] routes,CancellationToken token){
      var result=new SliceResult();
      try{
        string url=J.Str(meta,"finalUrl"),tag=J.Str(meta,"etag");
        var headers=NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),url,NativeNetwork.Headers(J.Get(task.Data,"headers")));
        foreach(string key in headers.Keys.Where(k=>k.Equals("If-Range",StringComparison.OrdinalIgnoreCase)).ToArray())headers.Remove(key);
        headers["If-Range"]=tag;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
          limit.CancelAfter(20000);
          using(await network.Budget.Enter(url,limit.Token).ConfigureAwait(false))
          using(var route=await network.Fusion.Acquire(routes,limit.Token).ConfigureAwait(false))
          using(var response=await network.Open(url,headers,limit.Token,start,start+count-1,false,route.Id).ConfigureAwait(false))
          using(limit.Token.Register(response.Close)){
            int status=(int)response.StatusCode;
            if(status==429||status==503){network.Budget.Refused(url,response.Headers["Retry-After"]);throw new IOException("Hedged server is busy");}
            if(status>=500)throw new IOException("Hedged server failed");
            BrowserSessionPolicy.ValidateResponse(response.ResponseUri,response.ContentType);
            string encoding=response.Headers["Content-Encoding"]??"";
            if(status!=206||response.Headers["ETag"]!=tag||response.Headers["Content-Range"]!="bytes "+start+"-"+(start+count-1)+"/"+J.Num(meta,"size")||response.ContentLength!=count||(encoding.Length>0&&!encoding.Equals("identity",StringComparison.OrdinalIgnoreCase))||IsWrongHtml(response.ContentType,J.Str(task.Data,"fileName")))throw new InvalidDataException("Hedged range identity differs; partial data was kept");
            string digest=IntegrityDigest.WholeSha256(status,response.Headers),pinned=J.Str(meta,"serverSha256"),expected=J.Str(task.Data,"expectedSha256");
            if(digest.Length>0&&((pinned.Length>0&&!digest.Equals(pinned,StringComparison.OrdinalIgnoreCase))||(expected.Length>0&&!digest.Equals(expected,StringComparison.OrdinalIgnoreCase))))throw new InvalidDataException("Hedged range digest differs");
            byte[] data=new byte[count];
            using(var stream=response.GetResponseStream()){
              while(result.Read<count){
                int n;
                using(var allowance=await network.Usage.Reserve(Math.Min(65536,count-result.Read),limit.Token).ConfigureAwait(false)){
                  n=await stream.ReadAsync(data,result.Read,allowance.Length,limit.Token).ConfigureAwait(false);allowance.Commit(n);
                }
                if(n==0)throw new EndOfStreamException("Short hedged range");
                result.Read+=n;await route.Receive(n,limit.Token).ConfigureAwait(false);
                await task.Limiter.Consume(n,limit.Token).ConfigureAwait(false);await throttle.Consume(n,limit.Token).ConfigureAwait(false);
              }
            }
            result.Digest=digest;result.Bytes=data;
          }
        }
      }catch(Exception error){result.Error=error;result.Bytes=null;}
      return result;
    }
    // At most one bounded prefix race for this task, before regular workers.
    // Competing requests own private buffers. Only a validated winner writes.
    async Task HedgePrefix(DownloadRecord task,Dictionary<string,object> meta,string part,string[] routes,Action<bool> save,CancellationToken token){
      var segment=J.List(J.Get(meta,"segments")).Select(J.Map).FirstOrDefault(s=>J.Num(s,"end")-J.Num(s,"position")>=128*1024);
      if(segment==null)return;
      long start=J.Num(segment,"position");const int count=128*1024;
      meta["hedgeUsed"]=true;save(true);
      SliceResult first=null,second=null,winner=null;bool raced=false;
      using(var a=CancellationTokenSource.CreateLinkedTokenSource(token))
      using(var b=CancellationTokenSource.CreateLinkedTokenSource(token)){
        var left=ReadSlice(task,meta,start,count,routes,a.Token);
        if(await Task.WhenAny(left,Task.Delay(750,token)).ConfigureAwait(false)==left){
          first=await left.ConfigureAwait(false);winner=first.Bytes!=null?first:null;
        }else{
          raced=true;
          var right=ReadSlice(task,meta,start,count,routes,b.Token);
          if(await Task.WhenAny(left,right).ConfigureAwait(false)==left){
            first=await left.ConfigureAwait(false);
            if(first.Bytes!=null){winner=first;b.Cancel();}
            second=await right.ConfigureAwait(false);
            if(winner==null&&second.Bytes!=null)winner=second;
          }else{
            second=await right.ConfigureAwait(false);
            if(second.Bytes!=null){winner=second;a.Cancel();}
            first=await left.ConfigureAwait(false);
            if(winner==null&&first.Bytes!=null)winner=first;
          }
        }
      }
      token.ThrowIfCancellationRequested();
      var outcomes=new[]{first,second}.Where(x=>x!=null).ToArray();
      var invalid=outcomes.Select(x=>x.Error).FirstOrDefault(x=>x is InvalidDataException);
      if(invalid!=null)throw invalid;
      if(winner==null&&outcomes.Any(x=>x.Error is DataBudgetReached))throw new DataBudgetReached();
      if(winner!=null){
        using(var output=new FileStream(part,FileMode.Open,FileAccess.Write,FileShare.ReadWrite,1,true)){
          output.Position=start;await output.WriteAsync(winner.Bytes,0,winner.Bytes.Length,token).ConfigureAwait(false);output.Flush(true);
        }
        segment["position"]=start+winner.Bytes.Length;
        if(winner.Digest.Length>0)meta["serverSha256"]=winner.Digest;
      }
      meta["hedgeRaces"]=raced?1:0;meta["hedgeExtraBytes"]=outcomes.Sum(x=>(long)x.Read)-(winner==null?0:winner.Bytes.Length);
      save(true);
    }
    static long Saved(object meta) { return J.List(J.Get(meta, "segments")).Sum(s => Math.Max(0, J.Num(s, "position") - J.Num(s, "start"))); }
    public async Task Start(DownloadRecord task, CancellationToken token) {
      network.Trace("storage","prepare","info",J.Obj("phase","destination","downloaded",J.Num(task.Data,"downloaded")));
      string final = J.Str(task.Data, "filePath");
      if (String.IsNullOrEmpty(final)) final = Path.Combine(J.Str(task.Data, "dir"), J.SafeName(J.Str(task.Data, "fileName")));
      Directory.CreateDirectory(Path.GetDirectoryName(final));
      network.Trace("storage","ready","info",J.Obj("phase","destination"));
      string part = final + ".pulse-part", sidecar = final + ".pulse-meta";
      Dictionary<string, object> meta = null;
      if (!String.IsNullOrEmpty(J.Str(task.Data, "filePath")) && File.Exists(part) && File.Exists(sidecar)) meta = ProtectedRequestState.LoadPart(J.Decode(File.ReadAllText(sidecar)),J.Str(task.Data,"id"));
      if (meta == null && J.Num(task.Data, "downloaded") > 0) throw new Exception("Partial metadata is missing. Your saved files were kept.");
      if (meta == null) {
        network.Trace("download","probe","info",J.Obj("phase","probe","url",J.Str(task.Data,"url")));
        var probe = await network.Probe(J.Str(task.Data, "url"), J.Get(task.Data, "headers"), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (IsWrongHtml(J.Str(probe, "contentType"), J.Str(task.Data, "fileName")))
          throw new InvalidDataException("The link returned an HTML page instead of the requested file. Open its source page and obtain an authorized direct download link; a login or challenge page was not saved as your file.");
        string guessed = J.SafeName(Uri.UnescapeDataString(Path.GetFileName(new Uri(J.Str(task.Data, "url")).AbsolutePath)));
        if (J.Str(task.Data, "fileName") == guessed && J.Str(probe, "fileName").Length > 0) final = Path.Combine(J.Str(task.Data, "dir"), J.SafeName(J.Str(probe, "fileName")));
        lock (paths) {
        if (File.Exists(final) || File.Exists(final + ".pulse-part") || File.Exists(final + ".pulse-meta")) {
          string stem = Path.GetFileNameWithoutExtension(final), extension = Path.GetExtension(final); int n = 1;
          while (File.Exists(final) || File.Exists(final + ".pulse-part") || File.Exists(final + ".pulse-meta")) final = Path.Combine(J.Str(task.Data, "dir"), stem + " (" + n++ + ")" + extension);
          part = final + ".pulse-part"; sidecar = final + ".pulse-meta";
        }
        long size = J.Num(probe, "size");
        string volume = Path.GetPathRoot(final);
        if (size>0 && !String.IsNullOrEmpty(volume) && !volume.StartsWith(@"\\")) {
          try { var drive=new DriveInfo(volume); if(drive.IsReady && drive.AvailableFreeSpace<size) throw new InvalidDataException("Insufficient destination disk space"); }
          catch(InvalidDataException) { throw; } catch(IOException) { } catch(UnauthorizedAccessException) { } catch(ArgumentException) { }
        }
        int connections = (int)J.Num(task.Data, "maxConnections", J.Num(store.Settings, "connections", 8));
        // A date alone is not sufficient. In the absence of a strong ETag,
        // pin a whole-file SHA-256 before any disjoint range is accepted.
        string dateDigest=J.Str(task.Data,"expectedSha256");
        if(!ValidSha(dateDigest))dateDigest=J.Str(probe,"serverSha256");
        bool dateMode=!StrongETag(J.Str(probe,"etag"))&&ValidSha(dateDigest)&&HttpDate(J.Str(probe,"lastModified")).Length>0;
        bool resumable = J.Bool(probe, "resumable") && size > 0 && (StrongETag(J.Str(probe, "etag"))||dateMode);
        connections = resumable && size >= 2 * 1024 * 1024 ? Math.Min(32, Math.Max(1, connections)) : 1;
        network.Trace("download","plan","info",J.Obj("size",size,"connections",connections,"resumable",resumable,"phase","allocation"));
        var segments = BlockPlan.Create(size,connections,resumable,J.Bool(store.Settings,"adaptiveBlocks",true));
        meta = J.Obj("version", 1, "finalUrl", J.Str(probe, "finalUrl"), "size", size, "etag", J.Get(probe, "etag"), "lastModified", J.Get(probe, "lastModified"), "dateSha256",resumable&&dateMode?dateDigest.ToLowerInvariant():"", "resumable", resumable, "sizeVerified", size > 0, "serverSha256", J.Str(probe,"serverSha256"), "segments", segments, "blockPlan", 1, "downloaded", 0, "savedAt", J.Now());
        part = final + ".pulse-part"; sidecar = final + ".pulse-meta";
        using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite)) { if (size > 0) output.SetLength(size); }
        network.Trace("storage","allocated","info",J.Obj("size",size));
        J.Atomic(sidecar, ProtectedRequestState.SavePart(meta,J.Str(task.Data,"id")));
        }
      }
      if (J.Num(meta, "version") != 1) throw new Exception("Unsupported partial metadata format");
      long savedSize = J.Num(meta, "size"), previousEnd = 0;
      var savedSegments = J.List(J.Get(meta, "segments"));
      if (savedSize < 0 || savedSegments.Length == 0 || savedSegments.Length > (J.Num(meta,"blockPlan")==1?BlockPlan.MaxBlocks:32)) throw new InvalidDataException("Invalid partial metadata; saved files were kept");
      foreach (var segment in savedSegments) {
        long start = J.Num(segment, "start", -1), position = J.Num(segment, "position", -1), end = J.Num(segment, "end", -1);
        if (start != previousEnd || position < start || position > end || end > savedSize) throw new InvalidDataException("Partial ranges are not contiguous or valid; saved files were kept");
        previousEnd = end;
      }
      if (previousEnd != savedSize || new FileInfo(part).Length != savedSize) throw new InvalidDataException("Partial file length or ranges do not match metadata; saved files were kept");
      bool dateBound=DateBound(meta);
      bool canResume = savedSize > 0 && J.Bool(meta, "resumable") && (StrongETag(J.Str(meta, "etag"))||dateBound);
      bool finishedTransfer = J.Bool(meta, "transferComplete") && Saved(meta) == savedSize;
      if (!canResume && !finishedTransfer && (Saved(meta) > 0 || savedSegments.Length > 1)) throw new InvalidDataException("Safe continuation requires known size and a strong ETag or a pinned SHA-256 with Last-Modified. The partial file was kept; start a new download.");
      meta["resumable"] = canResume;
      var location = J.Obj("filePath", final, "fileName", Path.GetFileName(final), "category", Core.Category(Path.GetFileName(final)), "size", J.Num(meta, "size"), "downloaded", Saved(meta), "resumable", J.Bool(meta, "resumable"), "status", "downloading", "error", null);
      location["validatorMode"]=StrongETag(J.Str(meta,"etag"))?"etag":dateBound?"date-sha256":"whole-file";
      if(dateBound)location["pinnedSha256"]=J.Str(meta,"dateSha256");
      if (J.Str(task.Data, "name") == J.Str(task.Data, "fileName")) location["name"] = Path.GetFileName(final);
      patch(task, location);
      string[] verifiedRoutes=finishedTransfer?null:await VerifyRoutes(task,meta,token).ConfigureAwait(false);
      var mirrors=finishedTransfer?new MirrorSources(J.Str(meta,"finalUrl"),J.Str(meta,"etag")):await MirrorSources.Prepare(network,task,meta,token).ConfigureAwait(false);
      patch(task,J.Obj("verifiedMirrors",mirrors.Accepted));
      object gate = new object(); long lastSave = 0,lastSnapshot=0;
      Action<bool> save = force => { lock (gate) {
        long now=J.Now();if(!force&&now-lastSnapshot<120&&now-lastSave<2000)return;
        lastSnapshot=now;meta["downloaded"] = Saved(meta); meta["savedAt"] = now;
        // UI snapshots must not retain dictionaries that workers mutate while
        // another window serializes them on a different thread.
        patch(task, J.Obj("downloaded", J.Num(meta, "downloaded"), "segments", J.List(J.Get(meta, "segments")).Select(segment => new Dictionary<string, object>(J.Map(segment))).ToArray(),"blockCount",J.List(J.Get(meta,"segments")).Length,"tailSplits",J.Num(meta,"tailSplits"),"hedgeRaces",J.Num(meta,"hedgeRaces"),"hedgeExtraBytes",J.Num(meta,"hedgeExtraBytes")));
        if (force || J.Now() - lastSave > 2000) {
          // No writer has a managed buffer. Positions captured under gate only
          // describe completed writes. Flush the file before committing offsets.
          using(var synced=new FileStream(part,FileMode.Open,FileAccess.Write,FileShare.ReadWrite,1)) synced.Flush(true);
          J.Atomic(sidecar, ProtectedRequestState.SavePart(meta,J.Str(task.Data,"id"))); lastSave = J.Now();
        }
      } };
      using (var transfer = CancellationTokenSource.CreateLinkedTokenSource(token)) {
        var segments = J.List(J.Get(meta, "segments"));
        int unfinished=segments.Count(s=>J.Num(s,"position")<J.Num(s,"end"));
        int workersMax=J.Bool(meta,"resumable")?Math.Min(32,Math.Max(1,(int)J.Num(task.Data,"maxConnections",J.Num(store.Settings,"connections",8)))):1;
        bool stable=J.Bool(meta,"resumable")&&StrongETag(J.Str(meta,"etag"))&&mirrors.Accepted==0&&J.Num(meta,"size")>=8L*1024*1024;
        bool splitEnabled=stable&&workersMax>1&&J.Bool(store.Settings,"adaptiveTailSplit");
        if(!finishedTransfer&&stable&&workersMax>1&&J.Bool(store.Settings,"hedgedPrefix")&&!J.Bool(meta,"hedgeUsed")&&(ValidSha(J.Str(task.Data,"expectedSha256"))||ValidSha(J.Str(meta,"serverSha256"))))
          await HedgePrefix(task,meta,part,verifiedRoutes,save,transfer.Token).ConfigureAwait(false);
        int desired=unfinished;
        if(splitEnabled){
          long remaining=J.Num(meta,"size")-Saved(meta);
          desired=Math.Max(unfinished,(int)Math.Min(workersMax,Math.Max(1,remaining/(2L*1024*1024))));
        }
        int workerCount=finishedTransfer?0:Math.Min(workersMax,Math.Max(1,desired));
        var queue=new AdaptiveBlockQueue(gate,meta,splitEnabled);
        patch(task,J.Obj("connections",workerCount,"blockCount",J.List(J.Get(meta,"segments")).Length,"networkMode",verifiedRoutes==null?"default":"fusion","networkRoutes",verifiedRoutes??new string[0]));
        Func<object, Task> download = async item => {
          var segment = J.Map(item); int attempt = 0;
          while (J.Num(meta, "size") == 0 || J.Num(segment, "position") < J.Num(segment, "end")) {
            transfer.Token.ThrowIfCancellationRequested();
            queue.Split(segment,()=>save(true));
            long start = J.Num(segment, "position"), end = J.Num(segment, "end");
            bool ranged = J.Num(meta, "size") > 0 && J.Bool(meta, "resumable");
            // Never append the beginning of a whole-file retry at an existing offset.
            if (!ranged && start > 0) throw new InvalidDataException("A whole-file transfer was interrupted. The partial file was kept; safe resume is unavailable.");
            bool retry = false,splitBoundary=false;string routeId=null;MirrorSources.Source source=null;
            try {
              using(var chosen=mirrors.Acquire()){
              source=chosen.Value;
              var headers=source.Primary?NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),source.Url,NativeNetwork.Headers(J.Get(task.Data,"headers"))):new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
              foreach(string key in headers.Keys.Where(k=>k.Equals("If-Range",StringComparison.OrdinalIgnoreCase)).ToArray())headers.Remove(key);
              string etag=source.Tag;bool dateRange=ranged&&source.Primary&&!StrongETag(etag)&&dateBound;
              if(ranged)headers["If-Range"]=dateRange?HttpDate(J.Str(meta,"lastModified")):etag;
              using (await network.Budget.Enter(source.Url,transfer.Token).ConfigureAwait(false))
              using (var route=await network.Fusion.Acquire(verifiedRoutes,transfer.Token).ConfigureAwait(false)) {
              routeId=route.Id;
              using (var response = await network.Open(source.Url, headers, transfer.Token, ranged ? (long?)start : null, ranged ? (long?)(end - 1) : null, !ranged,routeId).ConfigureAwait(false))
              using (transfer.Token.Register(response.Close)) {
                int status = (int)response.StatusCode;
                if(status==429||status==503) {
                  network.Budget.Refused(source.Url,response.Headers["Retry-After"]);
                  throw new IOException("Server temporarily busy (HTTP "+status+")");
                }
                if(status>=400&&status<500&&status!=401&&status!=403&&status!=408) throw new InvalidDataException("Server rejected download (HTTP "+status+"); partial file kept.");
                if (status == 401 || status == 403) throw new InvalidDataException("The link expired or access was refused (HTTP 401/403). The partial file was kept. Use Replace expired link.");
                if (status < 200 || status >= 300) throw new IOException("HTTP " + status);
                BrowserSessionPolicy.ValidateResponse(response.ResponseUri, response.ContentType);
                if (IsWrongHtml(response.ContentType, final)) throw new InvalidDataException("The server returned an HTML page instead of the requested file. The partial file was kept.");
                string encoding = response.Headers["Content-Encoding"] ?? "";
                if (encoding.Length > 0 && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The server returned an encoded representation; byte ranges cannot be verified. The partial file was kept.");
                bool validatorOk=dateRange?HttpDate(response.Headers["Last-Modified"])==HttpDate(J.Str(meta,"lastModified")):response.Headers["ETag"]==etag;
                if ((ranged && (status != 206 || response.Headers["Content-Range"] != "bytes " + start + "-" + (end-1) + "/" + J.Num(meta, "size") || !validatorOk)) || (!ranged && status != 200) || (!dateRange&&!String.IsNullOrEmpty(etag) && !String.IsNullOrEmpty(response.Headers["ETag"]) && etag != response.Headers["ETag"])) throw new InvalidDataException("The server changed the file, omitted its validator or rejected its range. The partial file was kept.");
                if (J.Num(meta, "size") > 0 && response.ContentLength >= 0 && response.ContentLength != end - start) throw new InvalidDataException("Response length differs from the requested bytes. The partial file was kept.");
                string announced = IntegrityDigest.WholeSha256(status,response.Headers);
                if(!source.Primary&&announced.Length>0&&!announced.Equals(J.Str(task.Data,"expectedSha256"),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Mirror representation checksum differs");
                if(source.Primary&&announced.Length>0) lock(gate) {
                  string previous=J.Str(meta,"serverSha256");
                  if(previous.Length>0&&previous!=announced) throw new InvalidDataException("Server's whole-file SHA-256 changed; partial file kept.");
                  meta["serverSha256"]=announced;
                }
                using (var output = new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, true))
                using (var input = response.GetResponseStream())
                using (var idle=CancellationTokenSource.CreateLinkedTokenSource(transfer.Token))
                using (idle.Token.Register(response.Close)) {
                  output.Position = start; var buffer = new byte[65536];
                  while (true) {
                    int count;
                    using(var allowance=await network.Usage.Reserve(buffer.Length,transfer.Token).ConfigureAwait(false)){
                      idle.CancelAfter(TimeSpan.FromSeconds(J.Num(store.Settings,"bodyIdleSeconds",30)));
                      try { count=await input.ReadAsync(buffer,0,allowance.Length,idle.Token).ConfigureAwait(false); allowance.Commit(count); }
                      finally { if(!idle.IsCancellationRequested)idle.CancelAfter(Timeout.Infinite); }
                    }
                    if(idle.IsCancellationRequested){transfer.Token.ThrowIfCancellationRequested();throw new IOException("Server response stalled; retrying saved range");}
                    if (count == 0) break;
                    if (J.Num(meta, "size") > 0 && J.Num(segment, "position") + count > end) throw new InvalidDataException("The server sent bytes outside the requested range");
                    await route.Receive(count,transfer.Token).ConfigureAwait(false);
                    await task.Limiter.Consume(count, transfer.Token).ConfigureAwait(false);
                    await throttle.Consume(count, transfer.Token).ConfigureAwait(false);
                    await output.WriteAsync(buffer, 0, count, transfer.Token).ConfigureAwait(false);
                    lock (gate) segment["position"] = J.Num(segment, "position") + count;
                    save(false);
                    if(ranged&&queue.CanSplit(segment)){splitBoundary=true;break;}
                    // A declared exact-length response needs no extra read for EOF.
                    if(J.Num(meta,"size")>0&&response.ContentLength==end-start&&J.Num(segment,"position")==end)break;
                  }
                  await output.FlushAsync(transfer.Token).ConfigureAwait(false);
                }
                if (J.Num(meta, "size") == 0) {
                  long got = J.Num(segment, "position");
                  bool known = response.ContentLength >= 0;
                  if (known && response.ContentLength != got) throw new InvalidDataException("The response ended before the declared size. The partial file was kept.");
                  if (!known) {
                    patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
                    known = await ConfirmUnknownEnd(J.Str(meta, "finalUrl"), response.ResponseUri, response.Headers["ETag"] ?? "", response.Headers["Last-Modified"] ?? "", headers, part, got, transfer.Token,routeId).ConfigureAwait(false);
                  }
                  lock (gate) { meta["size"] = got; segment["end"] = got; meta["sizeVerified"] = known; }
                  break;
                }
                if (!splitBoundary&&J.Num(segment, "position") < end) throw new IOException("Incomplete range response");
              }
              }
              }
              if(splitBoundary)queue.Split(segment,()=>save(true));
              attempt = 0;
            } catch (Exception error) {
              network.TraceError("download","segment_failed",error,J.Obj("attempt",attempt,"rangeStart",start,"rangeEnd",end,"downloaded",Saved(meta)));
              transfer.Token.ThrowIfCancellationRequested();
              if(error is DataBudgetReached)throw;
              if(source!=null&&!source.Primary&&(error is IOException||error is InvalidDataException||error is WebException||error is InvalidOperationException||error is OperationCanceledException)){
                // Discard progress from this failed mirror attempt. The exclusive
                // owner will overwrite only its own bytes from the prior cursor.
                mirrors.Drop(source);
                lock(gate)segment["position"]=start;
                save(true);patch(task,J.Obj("verifiedMirrors",mirrors.Accepted));
                retry=true;
              }else{
                if(error is InvalidDataException)throw;
                if(error is WebException||error is IOException)network.Fusion.Failed(routeId);
                if(++attempt>5)throw;
                retry=true;
              }
            }
            if (retry) {
              int delay=Math.Min(5000,350*(1<<attempt));
              network.Trace("download","retry","warning",J.Obj("attempt",attempt,"retryDelayMs",delay,"rangeStart",start,"rangeEnd",end));
              await Task.Delay(delay,transfer.Token).ConfigureAwait(false);
            }
          }
        };
        Exception failure = null;
        var workers=Enumerable.Range(0,workerCount).Select(_=>Task.Run(async()=>{
          try {
            while(true){
              transfer.Token.ThrowIfCancellationRequested();
              var segment=await queue.Take(transfer.Token).ConfigureAwait(false);if(segment==null)return;
              try{await download(segment).ConfigureAwait(false);}finally{queue.Done(segment);}
            }
          } catch(Exception error){Interlocked.CompareExchange(ref failure,error,null);transfer.Cancel();throw;}
        })).ToArray();
        try { await Task.WhenAll(workers).ConfigureAwait(false); }
        catch { if (token.IsCancellationRequested) throw new OperationCanceledException(token); throw failure ?? new IOException("Download failed"); }
        finally { save(true); }
      }
      token.ThrowIfCancellationRequested();
      if (new FileInfo(part).Length != J.Num(meta, "size") || Saved(meta) != J.Num(meta, "size")) throw new IOException("Downloaded file length does not match its source");
      network.Trace("download","body_complete","info",J.Obj("size",J.Num(meta,"size"),"downloaded",Saved(meta)));
      // Only a drained, exact-length transfer may be retried at verification without
      // issuing a new whole-file request. Force durable file bytes before marking it.
      if (!finishedTransfer) {
        using (var synced = new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.Read)) synced.Flush(true);
        meta["transferComplete"] = true;
        J.Atomic(sidecar, ProtectedRequestState.SavePart(meta,J.Str(task.Data,"id")));
      }
      bool sizeVerified = J.Bool(meta, "sizeVerified", J.Bool(meta, "resumable"));
      patch(task, J.Obj("sizeVerified", sizeVerified));
      string expected = J.Str(task.Data, "expectedSha256"), serverDigest = J.Str(meta,"serverSha256");
      string dateDigestPinned=J.Str(meta,"dateSha256");
      if(dateBound&&expected.Length==0)expected=dateDigestPinned;
      if (expected.Length > 0 || serverDigest.Length > 0) {
        network.Trace("integrity","hash_begin","info");
        patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
        using (var sha = SHA256.Create()) using (var file = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true)) {
          var bytes = new byte[65536]; int count;
          while ((count = await file.ReadAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false)) > 0) { token.ThrowIfCancellationRequested(); sha.TransformBlock(bytes, 0, count, bytes, 0); }
          sha.TransformFinalBlock(new byte[0], 0, 0);
          string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
          patch(task, J.Obj("checksum", actual));
          if(serverDigest.Length>0) patch(task,J.Obj("sourceSha256",serverDigest,"sourceChecksumVerified",String.Equals(actual,serverDigest,StringComparison.OrdinalIgnoreCase)));
          if ((expected.Length>0&&!String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))||(dateBound&&!String.Equals(actual,dateDigestPinned,StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("SHA-256 mismatch. The partial file was preserved and was not published as a completed download.");
          if(serverDigest.Length>0&&!String.Equals(actual,serverDigest,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Server SHA-256 mismatch. The partial file was preserved and was not published as a completed download.");
        }
      }
      if (ArchiveIntegrity.IsArchive(final)) {
        network.Trace("integrity","archive_begin","info");
        patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
        string verdict = await ArchiveIntegrity.Test(part, final, store.Settings, token).ConfigureAwait(false);
        patch(task, J.Obj("archiveVerification", verdict));
        network.Trace("integrity","archive_result","info",J.Obj("reason",verdict));
        if (verdict == "damaged") throw new InvalidDataException("Archive integrity test failed. The partial file was kept; download a fresh copy or replace its source after review.");
      }
      token.ThrowIfCancellationRequested();
      if (File.Exists(final)) throw new IOException("A file with this destination already exists; the partial download was preserved");
      string mark=InternetMark.Apply(part);
      network.Trace("storage","publish_begin","info",J.Obj("size",J.Num(meta,"size")));
      File.Move(part, final); File.Delete(sidecar);
      network.Trace("storage","published","info",J.Obj("size",J.Num(meta,"size")));
      patch(task,J.Obj("webMarkStatus",mark));
      patch(task, J.Obj("status", "completed", "downloaded", J.Num(meta, "size"), "size", J.Num(meta, "size"), "speed", 0, "eta", 0, "connections", 0, "completedAt", J.Now()));
    }
    public async Task<Dictionary<string, object>> Replace(DownloadRecord task, string input,object newHeaders=null) {
      string url = J.Url(input).AbsoluteUri, path = J.Str(task.Data, "filePath");
      string sidecar = path + ".pulse-meta", part = path + ".pulse-part";
      var meta = ProtectedRequestState.LoadPart(J.Decode(File.ReadAllText(sidecar)),J.Str(task.Data,"id")); string etag = J.Str(meta, "etag");
      if (!J.Bool(meta, "resumable") || Saved(meta) <= 0 || !System.Text.RegularExpressions.Regex.IsMatch(etag, "^\"[^\"\\r\\n]*\"$")) throw new Exception("Safe replacement requires a saved partial file and the original server's strong ETag");
      var headers = newHeaders==null?NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),url,NativeNetwork.Headers(J.Get(task.Data,"headers"))):NativeNetwork.ScopedHeaders(url,url,NativeNetwork.Headers(newHeaders));
      foreach(string key in headers.Keys.ToArray()) if(System.Text.RegularExpressions.Regex.IsMatch(key,"^(range|if-range|host)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) headers.Remove(key);
      var probe = await network.Probe(url, headers.ToDictionary(p => p.Key, p => (object)p.Value)).ConfigureAwait(false);
      if (J.Num(probe, "size") != J.Num(meta, "size") || J.Str(probe, "etag") != etag || !J.Bool(probe, "resumable")) throw new Exception("The new URL is not the same resumable file. The old partial file was kept.");
      if(J.Str(meta,"serverSha256").Length>0&&J.Str(probe,"serverSha256").Length>0&&J.Str(meta,"serverSha256")!=J.Str(probe,"serverSha256")) throw new InvalidDataException("Replacement source digest differs; old partial kept.");
      using (var file = File.OpenRead(part))
      using (var cancel = new CancellationTokenSource(45000)) {
        foreach (object segment in J.List(J.Get(meta, "segments"))) {
          long start = J.Num(segment, "start"), position = J.Num(segment, "position"), end = J.Num(segment, "end");
          if (start < 0 || position < start || position > end || end > J.Num(meta, "size")) throw new Exception("Invalid saved segment");
          int count = (int)Math.Min(8192, position - start); if (count == 0) continue;
          foreach (long offset in new [] { start, position - count }.Distinct()) {
            using (await network.Budget.Enter(J.Str(probe,"finalUrl"),cancel.Token).ConfigureAwait(false))
            using (var response = await network.Open(J.Str(probe, "finalUrl"), NativeNetwork.ScopedHeaders(url,J.Str(probe,"finalUrl"),headers), cancel.Token, offset, offset + count - 1, false).ConfigureAwait(false))
            using (cancel.Token.Register(response.Close)) {
              if ((int)response.StatusCode != 206 || response.Headers["ETag"] != etag || response.Headers["Content-Range"] != "bytes " + offset + "-" + (offset + count - 1) + "/" + J.Num(meta, "size")) throw new Exception("The server did not confirm the requested range");
              byte[] remote = await NativeNetwork.Read(response.GetResponseStream(), count, cancel.Token).ConfigureAwait(false);
              var local = new byte[count]; file.Position = offset; int read = 0;
              while (read < count) { int n = file.Read(local, read, count - read); if (n == 0) break; read += n; }
              if (read != count || remote.Length != count || !local.SequenceEqual(remote)) throw new Exception("Replacement file contents differ; the original partial download was kept");
            }
          }
        }
      }
      meta["finalUrl"] = J.Str(probe, "finalUrl"); meta["savedAt"] = J.Now(); J.Atomic(sidecar, ProtectedRequestState.SavePart(meta,J.Str(task.Data,"id")));
      return J.Obj("url", url, "headers", headers);
    }
  }
}
