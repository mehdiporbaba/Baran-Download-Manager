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
    static readonly object paths = new object();
    readonly NativeNetwork network; readonly StateStore store; readonly RateLimiter throttle;
    readonly Action<DownloadRecord, Dictionary<string, object>> patch;
    public HttpDownload(NativeNetwork net, StateStore state, RateLimiter limiter, Action<DownloadRecord, Dictionary<string, object>> update) { network = net; store = state; throttle = limiter; patch = update; }
    static bool StrongETag(string value) { return System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^\\\"[^\\\"\\r\\n]*\\\"$"); }
    static bool IsWrongHtml(string type, string file) {
      string mime = (type ?? "").Split(';')[0].Trim().ToLowerInvariant(), ext = Path.GetExtension(file).ToLowerInvariant();
      return (mime == "text/html" || mime == "application/xhtml+xml") && ext.Length > 0 && !new [] { ".html", ".htm", ".xhtml", ".txt" }.Contains(ext);
    }
    // A second GET is bounded to the last received bytes plus one extra byte.
    // It is a size check, not a proof of the whole file's authenticity.
    async Task<bool> ConfirmUnknownEnd(string url, Uri served, string etag, string modified, IDictionary<string,string> headers, string part, long got, CancellationToken token,string route) {
      // Do not replay a redirected/session-dependent request to another origin.
      if (served != J.Url(url) || BrowserSessionPolicy.RequiresBrowser(url)) return false;
      long from = Math.Max(0, got - 4096);
      using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token)) {
        limit.CancelAfter(15000);
        try {
          using (var response = await network.Open(url, headers, limit.Token, from, got, false,route).ConfigureAwait(false))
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
    static long Saved(object meta) { return J.List(J.Get(meta, "segments")).Sum(s => Math.Max(0, J.Num(s, "position") - J.Num(s, "start"))); }
    public async Task Start(DownloadRecord task, CancellationToken token) {
      string final = J.Str(task.Data, "filePath");
      if (String.IsNullOrEmpty(final)) final = Path.Combine(J.Str(task.Data, "dir"), J.SafeName(J.Str(task.Data, "fileName")));
      Directory.CreateDirectory(Path.GetDirectoryName(final));
      string part = final + ".pulse-part", sidecar = final + ".pulse-meta";
      Dictionary<string, object> meta = null;
      if (!String.IsNullOrEmpty(J.Str(task.Data, "filePath")) && File.Exists(part) && File.Exists(sidecar)) meta = PrivateState.ReadMeta(sidecar);
      if (meta == null && J.Num(task.Data, "downloaded") > 0) throw new Exception("Partial metadata is missing. Your saved files were kept.");
      if (meta == null) {
        var probe = await network.ProbeTransfer(J.Str(task.Data, "url"), J.Get(task.Data, "headers"), token).ConfigureAwait(false);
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
        // A server without a strong version validator cannot safely supply disjoint
        // ranges across reconnects. Start it as a single whole-file stream instead.
        bool resumable = J.Bool(probe, "resumable") && size > 0 && StrongETag(J.Str(probe, "etag"));
        connections = resumable && size >= 2 * 1024 * 1024 ? Math.Min(32, Math.Max(1, connections)) : 1;
        var segments = ParallelPlan.Create(size,connections,resumable);
        meta = J.Obj("version", 2, "finalUrl", J.Str(probe, "finalUrl"), "size", size, "etag", J.Get(probe, "etag"), "lastModified", J.Get(probe, "lastModified"), "resumable", resumable, "sizeVerified", size > 0, "serverSha256", J.Str(probe,"serverSha256"), "segments", segments, "downloaded", 0, "savedAt", J.Now());
        part = final + ".pulse-part"; sidecar = final + ".pulse-meta";
        using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite)) { if (size > 0) output.SetLength(size); }
        PrivateState.WriteMeta(sidecar,meta);
        }
      }
      long version=J.Num(meta,"version");
      if(version!=1&&version!=2)throw new InvalidDataException("Unsupported partial metadata format; saved files were kept");
      long savedSize=J.Num(meta,"size");
      var savedSegments=J.List(J.Get(meta,"segments"));
      if(!ParallelPlan.Valid(savedSize,savedSegments,version==1?32:ParallelPlan.MaxBlocks)||new FileInfo(part).Length!=savedSize)throw new InvalidDataException("Partial file length or ranges do not match metadata; saved files were kept");
      bool canResume = savedSize > 0 && J.Bool(meta, "resumable") && StrongETag(J.Str(meta, "etag"));
      bool finishedTransfer = J.Bool(meta, "transferComplete") && Saved(meta) == savedSize;
      if (!canResume && !finishedTransfer && (Saved(meta) > 0 || savedSegments.Length > 1)) throw new InvalidDataException("Safe continuation requires known size and a strong ETag. The partial file was kept; start a new download.");
      meta["resumable"] = canResume;
      var location = J.Obj("filePath", final, "fileName", Path.GetFileName(final), "category", Core.Category(Path.GetFileName(final)), "size", J.Num(meta, "size"), "downloaded", Saved(meta), "resumable", J.Bool(meta, "resumable"), "status", "downloading", "error", null);
      if (J.Str(task.Data, "name") == J.Str(task.Data, "fileName")) location["name"] = Path.GetFileName(final);
      patch(task, location);
      object gate = new object(); long lastSave = 0,lastUi=0;
      var routeBytes=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
      var routePrevious=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
      var routeNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
      patch(task,J.Obj("networkRoutes",new object[0]));
      Action<bool> save = force => { lock (gate) {
        meta["downloaded"] = Saved(meta); meta["savedAt"] = J.Now();
        // UI snapshots must not retain dictionaries that workers mutate while
        // another window serializes them on a different thread.
        long now=J.Now();
        if(force||now-lastUi>=200) {
          var routes=routeBytes.Select(p=>J.Obj("id",p.Key,"name",routeNames[p.Key],"bytes",p.Value,"speed",lastUi==0||force?0:(p.Value-(routePrevious.ContainsKey(p.Key)?routePrevious[p.Key]:0))*1000/Math.Max(1,now-lastUi))).ToArray();
          foreach(var p in routeBytes)routePrevious[p.Key]=p.Value;
          patch(task, J.Obj("downloaded", J.Num(meta, "downloaded"), "networkRoutes",routes,"segments", J.List(J.Get(meta, "segments")).Select(segment => new Dictionary<string, object>(J.Map(segment))).ToArray()));
          lastUi=now;
        }
        if (force || J.Now() - lastSave > 2000) {
          // No writer has a managed buffer. Positions captured under gate only
          // describe completed writes. Flush the file before committing offsets.
          using(var synced=new FileStream(part,FileMode.Open,FileAccess.Write,FileShare.ReadWrite,1)) synced.Flush(true);
          PrivateState.WriteMeta(sidecar,meta); lastSave = J.Now();
        }
      } };
      using (var transfer = CancellationTokenSource.CreateLinkedTokenSource(token)) {
        var segments = J.List(J.Get(meta, "segments"));
        var pending=new Queue<object>(segments.Where(s=>J.Num(meta,"size")==0||J.Num(s,"position")<J.Num(s,"end")));
        int requested=(int)Math.Max(1,Math.Min(32,J.Num(task.Data,"maxConnections",J.Num(store.Settings,"connections",8))));
        int workerCount=finishedTransfer?0:Math.Min(pending.Count,J.Bool(meta,"resumable")?requested:1);
        var active=new Dictionary<object,long>();
        bool dynamic=version==2&&canResume&&workerCount>1;
        bool adaptive=dynamic&&savedSize>=16L*1024*1024&&J.Bool(store.Settings,"adaptiveHttpWorkers",true);
        int target=adaptive?Math.Min(4,workerCount):workerCount,slowWrites=0;
        long recoverAt=0;
        Func<long> clock=()=> (long)(Stopwatch.GetTimestamp()*1000.0/Stopwatch.Frequency);
        patch(task,J.Obj("connections",0));
        Func<object, Task> download = async item => {
          var segment = J.Map(item); int attempt = 0;
          while (true) {
            transfer.Token.ThrowIfCancellationRequested();
            long start,end;bool ranged;
            lock(gate) {
              start=J.Num(segment,"position");end=J.Num(segment,"end");
              if(J.Num(meta,"size")>0&&start>=end)return;
              ranged=J.Num(meta,"size")>0&&J.Bool(meta,"resumable");
              active[item]=start;
            }
            // Never append the beginning of a whole-file retry at an existing offset.
            if (!ranged && start > 0) throw new InvalidDataException("A whole-file transfer was interrupted. The partial file was kept; safe resume is unavailable.");
            var headers = NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),J.Str(meta,"finalUrl"),NativeNetwork.Headers(J.Get(task.Data,"headers")));
            foreach (string key in headers.Keys.Where(key => key.Equals("If-Range", StringComparison.OrdinalIgnoreCase)).ToArray()) headers.Remove(key);
            string etag = J.Str(meta, "etag"); if (ranged) headers["If-Range"] = etag;
            bool retry = false;
            using(var route=await network.Routes.Enter(transfer.Token).ConfigureAwait(false)) {
            try {
              using (await network.Budget.Enter(J.Str(meta,"finalUrl"),transfer.Token).ConfigureAwait(false))
              using (var response = await network.Open(J.Str(meta, "finalUrl"), headers, transfer.Token, ranged ? (long?)start : null, ranged ? (long?)(end - 1) : null, !ranged,route.Id).ConfigureAwait(false))
              using (transfer.Token.Register(response.Close)) {
                int status = (int)response.StatusCode;
                if(status==429||status==503) {
                  network.Budget.Refused(J.Str(meta,"finalUrl"),response.Headers["Retry-After"]);
                  throw new IOException("Server temporarily busy (HTTP "+status+")");
                }
                if(status>=400&&status<500&&status!=401&&status!=403&&status!=408) throw new InvalidDataException("Server rejected download (HTTP "+status+"); partial file kept.");
                if (status == 401 || status == 403) throw new InvalidDataException("The link expired or access was refused (HTTP 401/403). The partial file was kept. Use Replace expired link.");
                if (status < 200 || status >= 300) throw new IOException("HTTP " + status);
                BrowserSessionPolicy.ValidateResponse(response.ResponseUri, response.ContentType);
                if (IsWrongHtml(response.ContentType, final)) throw new InvalidDataException("The server returned an HTML page instead of the requested file. The partial file was kept.");
                string encoding = response.Headers["Content-Encoding"] ?? "";
                if (encoding.Length > 0 && !encoding.Equals("identity", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The server returned an encoded representation; byte ranges cannot be verified. The partial file was kept.");
                if ((ranged && (status != 206 || response.Headers["Content-Range"] != "bytes " + start + "-" + (end-1) + "/" + J.Num(meta, "size") || response.Headers["ETag"] != etag)) || (!ranged && status != 200) || (!String.IsNullOrEmpty(etag) && !String.IsNullOrEmpty(response.Headers["ETag"]) && etag != response.Headers["ETag"])) throw new InvalidDataException("The server changed the file, omitted its validator or rejected its range. The partial file was kept.");
                if (J.Num(meta, "size") > 0 && response.ContentLength >= 0 && response.ContentLength != end - start) throw new InvalidDataException("Response length differs from the requested bytes. The partial file was kept.");
                string announced = IntegrityDigest.WholeSha256(status,response.Headers);
                if(announced.Length>0) lock(gate) {
                  string previous=J.Str(meta,"serverSha256");
                  if(previous.Length>0&&previous!=announced) throw new InvalidDataException("Server's whole-file SHA-256 changed; partial file kept.");
                  meta["serverSha256"]=announced;
                }
                using (var output = new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1, true))
                using (var input = response.GetResponseStream())
                using(var idle=CancellationTokenSource.CreateLinkedTokenSource(transfer.Token))
                using(idle.Token.Register(response.Close)) {
                  output.Position = start; var buffer = new byte[65536];
                  while (true) {
                    lock(gate){if(ranged&&J.Num(segment,"end")<end&&J.Num(segment,"position")>=J.Num(segment,"end"))break;}
                    int count;
                    idle.CancelAfter((int)Math.Max(1,Math.Min(120,J.Num(store.Settings,"bodyIdleSeconds",30)))*1000);
                    try { count=await input.ReadAsync(buffer,0,buffer.Length,idle.Token).ConfigureAwait(false); }
                    catch(Exception) { transfer.Token.ThrowIfCancellationRequested();if(idle.IsCancellationRequested)throw new IOException("Download response body stalled");throw; }
                    finally { if(!idle.IsCancellationRequested)idle.CancelAfter(Timeout.Infinite); }
                    transfer.Token.ThrowIfCancellationRequested();if(idle.IsCancellationRequested)throw new IOException("Download response body stalled");
                    if (count == 0) break;
                    long position;int useful;
                    lock(gate) {
                      position=J.Num(segment,"position");
                      if(J.Num(meta,"size")>0&&count>end-position)throw new InvalidDataException("The server sent bytes outside the requested range");
                      useful=ranged?(int)Math.Min(count,Math.Max(0,J.Num(segment,"end")-position)):count;
                      active[item]=position+useful;
                    }
                    // Charge all body bytes read, including an unused tail from
                    // a response whose owned range was split while it streamed.
                    await route.Consume(count,transfer.Token).ConfigureAwait(false);
                    await task.Limiter.Consume(count, transfer.Token).ConfigureAwait(false);
                    await throttle.Consume(count, transfer.Token).ConfigureAwait(false);
                    long began=clock();
                    if(useful>0)await output.WriteAsync(buffer,0,useful,transfer.Token).ConfigureAwait(false);
                    long writeMs=clock()-began;bool stopAtSplit;
                    lock(gate) {
                      segment["position"]=position+useful;active[item]=position+useful;
                      if(route.Id.Length>0) {
                        routeNames[route.Id]=route.Name;long bytes;routeBytes.TryGetValue(route.Id,out bytes);routeBytes[route.Id]=bytes+useful;
                      }
                      if(adaptive&&useful>0) {
                        slowWrites=writeMs>200?slowWrites+1:Math.Max(0,slowWrites-1);
                        if(slowWrites>=3){target=Math.Max(1,target/2);recoverAt=clock()+10000;slowWrites=0;}
                      }
                      stopAtSplit=ranged&&J.Num(segment,"end")<end&&J.Num(segment,"position")>=J.Num(segment,"end");
                    }
                    save(false);
                    if(stopAtSplit)break;
                  }
                  await output.FlushAsync(transfer.Token).ConfigureAwait(false);
                }
                if (J.Num(meta, "size") == 0) {
                  long got = J.Num(segment, "position");
                  bool known = response.ContentLength >= 0;
                  if (known && response.ContentLength != got) throw new InvalidDataException("The response ended before the declared size. The partial file was kept.");
                  if (!known) {
                    patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
                    known = await ConfirmUnknownEnd(J.Str(meta, "finalUrl"), response.ResponseUri, response.Headers["ETag"] ?? "", response.Headers["Last-Modified"] ?? "", headers, part, got, transfer.Token,route.Id).ConfigureAwait(false);
                  }
                  lock (gate) { meta["size"] = got; segment["end"] = got; meta["sizeVerified"] = known; }
                  route.Succeeded();break;
                }
                lock(gate){if(J.Num(segment,"position")<J.Num(segment,"end"))throw new IOException("Incomplete range response");}
              }
              attempt = 0;route.Succeeded();
            } catch (InvalidDataException) { throw; }
            catch (Exception) { transfer.Token.ThrowIfCancellationRequested();lock(gate)active[item]=J.Num(segment,"position");route.Failed(); if (++attempt > 5) throw; retry = true; }
            }
            if (retry) await Task.Delay(Math.Min(5000, 350 * (1 << attempt)), transfer.Token).ConfigureAwait(false);
          }
        };
        Exception failure = null;
        var workers=Enumerable.Range(0,workerCount).Select(_=>Task.Run(async()=>{
          try {
            while(true){
              transfer.Token.ThrowIfCancellationRequested();object block=null;
              lock(gate) {
                if(active.Count<target) {
                  if(pending.Count>0)block=pending.Dequeue();
                  else if(dynamic) {
                    object[] revised;
                    block=ParallelPlan.SplitTail(J.List(J.Get(meta,"segments")),active,out revised);
                    if(block!=null)meta["segments"]=revised;
                  }
                  if(block==null)return;
                  active.Add(block,J.Num(block,"position"));patch(task,J.Obj("connections",active.Count));
                }
              }
              if(block==null){await Task.Delay(80,transfer.Token).ConfigureAwait(false);continue;}
              bool success=false;
              try {await download(block).ConfigureAwait(false);success=true;}
              finally {
                lock(gate) {
                  active.Remove(block);
                  if(success&&adaptive&&clock()>=recoverAt&&target<workerCount&&slowWrites==0)target++;
                  patch(task,J.Obj("connections",active.Count));
                }
              }
            }
          }catch(Exception error){Interlocked.CompareExchange(ref failure,error,null);transfer.Cancel();throw;}
        })).ToArray();
        try { await Task.WhenAll(workers).ConfigureAwait(false); }
        catch { if (token.IsCancellationRequested) throw new OperationCanceledException(token); throw failure ?? new IOException("Download failed"); }
        finally { save(true); }
      }
      token.ThrowIfCancellationRequested();
      if (new FileInfo(part).Length != J.Num(meta, "size") || Saved(meta) != J.Num(meta, "size")) throw new IOException("Downloaded file length does not match its source");
      // Only a drained, exact-length transfer may be retried at verification without
      // issuing a new whole-file request. Force durable file bytes before marking it.
      if (!finishedTransfer) {
        using (var synced = new FileStream(part, FileMode.Open, FileAccess.Write, FileShare.Read)) synced.Flush(true);
        meta["transferComplete"] = true;
        PrivateState.WriteMeta(sidecar,meta);
      }
      bool sizeVerified = J.Bool(meta, "sizeVerified", J.Bool(meta, "resumable"));
      patch(task, J.Obj("sizeVerified", sizeVerified));
      string expected = J.Str(task.Data, "expectedSha256"), serverDigest = J.Str(meta,"serverSha256");
      if (expected.Length > 0 || serverDigest.Length > 0) {
        patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
        using (var sha = SHA256.Create()) using (var file = new FileStream(part, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true)) {
          var bytes = new byte[65536]; int count;
          while ((count = await file.ReadAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false)) > 0) { token.ThrowIfCancellationRequested(); sha.TransformBlock(bytes, 0, count, bytes, 0); }
          sha.TransformFinalBlock(new byte[0], 0, 0);
          string actual = BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
          patch(task, J.Obj("checksum", actual));
          if(serverDigest.Length>0) patch(task,J.Obj("sourceSha256",serverDigest,"sourceChecksumVerified",String.Equals(actual,serverDigest,StringComparison.OrdinalIgnoreCase)));
          if (expected.Length>0&&!String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("SHA-256 mismatch. The partial file was preserved and was not published as a completed download.");
          if(serverDigest.Length>0&&!String.Equals(actual,serverDigest,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Server SHA-256 mismatch. The partial file was preserved and was not published as a completed download.");
        }
      }
      if (ArchiveIntegrity.IsArchive(final)) {
        patch(task, J.Obj("status", "verifying", "speed", 0, "eta", 0, "connections", 0));
        string verdict = await ArchiveIntegrity.Test(part, final, store.Settings, token).ConfigureAwait(false);
        patch(task, J.Obj("archiveVerification", verdict));
        if (verdict == "damaged") throw new InvalidDataException("Archive integrity test failed. The partial file was kept; download a fresh copy or replace its source after review.");
      }
      token.ThrowIfCancellationRequested();
      if (File.Exists(final)) throw new IOException("A file with this destination already exists; the partial download was preserved");
      string mark=InternetMark.Apply(part);
      File.Move(part, final); File.Delete(sidecar);
      patch(task,J.Obj("webMarkStatus",mark));
      patch(task, J.Obj("status", "completed", "downloaded", J.Num(meta, "size"), "size", J.Num(meta, "size"), "speed", 0, "eta", 0, "connections", 0, "completedAt", J.Now()));
    }
    public async Task<Dictionary<string, object>> Replace(DownloadRecord task, string input) {
      string url = J.Url(input).AbsoluteUri, path = J.Str(task.Data, "filePath");
      string sidecar = path + ".pulse-meta", part = path + ".pulse-part";
      var meta = PrivateState.ReadMeta(sidecar); string etag = J.Str(meta, "etag");
      if (!J.Bool(meta, "resumable") || Saved(meta) <= 0 || !System.Text.RegularExpressions.Regex.IsMatch(etag, "^\"[^\"\\r\\n]*\"$")) throw new Exception("Safe replacement requires a saved partial file and the original server's strong ETag");
      var headers = NativeNetwork.ScopedHeaders(J.Str(task.Data,"url"),url,NativeNetwork.Headers(J.Get(task.Data,"headers")));
      foreach(string key in headers.Keys.ToArray()) if(System.Text.RegularExpressions.Regex.IsMatch(key,"^(range|if-range|host)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) headers.Remove(key);
      using(var replacementDeadline=new CancellationTokenSource(45000)) {
      var probe = await network.ProbeTransfer(url, headers.ToDictionary(p => p.Key, p => (object)p.Value),replacementDeadline.Token).ConfigureAwait(false);
      if (J.Num(probe, "size") != J.Num(meta, "size") || J.Str(probe, "etag") != etag || !J.Bool(probe, "resumable")) throw new Exception("The new URL is not the same resumable file. The old partial file was kept.");
      if(J.Str(meta,"serverSha256").Length>0&&J.Str(probe,"serverSha256").Length>0&&J.Str(meta,"serverSha256")!=J.Str(probe,"serverSha256")) throw new InvalidDataException("Replacement source digest differs; old partial kept.");
      using (var file = File.OpenRead(part))
      using (var cancel = new CancellationTokenSource(45000)) {
        foreach (object segment in J.List(J.Get(meta, "segments"))) {
          long start = J.Num(segment, "start"), position = J.Num(segment, "position"), end = J.Num(segment, "end");
          if (start < 0 || position < start || position > end || end > J.Num(meta, "size")) throw new Exception("Invalid saved segment");
          int count = (int)Math.Min(8192, position - start); if (count == 0) continue;
          foreach (long offset in new [] { start, position - count }.Distinct()) {
            using (var route=await network.Routes.Enter(cancel.Token).ConfigureAwait(false))
            using (await network.Budget.Enter(J.Str(probe,"finalUrl"),cancel.Token).ConfigureAwait(false))
            using (var response = await network.Open(J.Str(probe, "finalUrl"), NativeNetwork.ScopedHeaders(url,J.Str(probe,"finalUrl"),headers), cancel.Token, offset, offset + count - 1, false,route.Id).ConfigureAwait(false))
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
      meta["finalUrl"] = J.Str(probe, "finalUrl"); meta["savedAt"] = J.Now(); PrivateState.WriteMeta(sidecar,meta);
      return J.Obj("url", url, "headers", headers);
      }
    }
  }
}
