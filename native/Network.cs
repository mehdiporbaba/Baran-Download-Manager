using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class FixedProxy : IWebProxy {
    readonly Uri address;
    public ICredentials Credentials { get; set; }
    public FixedProxy(Uri proxy, ICredentials credentials = null) { address = proxy; Credentials = credentials; }
    public bool IsBypassed(Uri destination) { return false; }
    public Uri GetProxy(Uri destination) { return address; }
  }
  public sealed class NativeNetwork : IDisposable {
    readonly StateStore store;
    readonly Dictionary<string, ProxyTunnel> tunnels = new Dictionary<string, ProxyTunnel>();
    public readonly VpnBinding Vpn;
    public readonly FusionRoutes Fusion;
    public readonly HostBudget Budget;
    public readonly DataBudget Usage;
    public readonly Diagnostics Events;
    public void Trace(string component,string eventName,string level,object fields=null) {
      try { if(Events!=null)Events.Log(component,eventName,level,null,fields); } catch { }
    }
    public void TraceError(string component,string eventName,Exception error,object fields=null) {
      try { if(Events!=null)Events.Error(component,eventName,null,error,fields); } catch { }
    }
    readonly object routing = new object();
    readonly List<WeakReference> requests = new List<WeakReference>();
    readonly int headerTimeoutMilliseconds;
    public NativeNetwork(StateStore state,Diagnostics diagnostics=null):this(state,diagnostics,30000) { }
    // The production deadline is fixed. An internal seam lets the transport
    // fixture exercise the real abort/recovery path without a 30-second wait.
    internal NativeNetwork(StateStore state,Diagnostics diagnostics,int headerTimeout) {
      if(headerTimeout<1||headerTimeout>30000)throw new ArgumentOutOfRangeException("headerTimeout");
      headerTimeoutMilliseconds=headerTimeout;
      Events=diagnostics; store = state; Vpn = new VpnBinding(state); Fusion=new FusionRoutes(state); Budget = new HostBudget(url=>SiteRule.Cap(store.Settings,url)); Usage=new DataBudget(state);
      ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
      ServicePointManager.DefaultConnectionLimit = 64;
    }
    public IWebProxy Proxy(string url) {
      if (Vpn.Enabled) {
        Vpn.Ensure();
        Trace("http","proxy.resolved","info",J.Obj("url",url,"networkMode","vpn","proxyEnabled",true,"proxyLoopback",true,"transport","http"));
        lock (tunnels) { ProxyTunnel bound; if (!tunnels.TryGetValue("vpn", out bound)) { bound = new ProxyTunnel(null, Vpn); tunnels["vpn"] = bound; } return bound.Proxy; }
      }
      var site=SiteRule.For(store.Settings,url);
      string address=site!=null&&site.Proxy.Length>0?site.Proxy:store.Proxy(url);
      string mode=site!=null&&site.Proxy.Length>0?"site":J.Str(store.Settings,"proxyMode");
      if (String.IsNullOrEmpty(address)) {
        Trace("http","proxy.resolved","info",J.Obj("url",url,"networkMode",mode,"proxyEnabled",false));
        return null;
      }
      var uri = new Uri(address);
      // Reuse the resolved route; querying Windows proxy discovery again can
      // select a different PAC result. Log only a hashed, credential-free
      // endpoint, never the owner's proxy host, userinfo or PAC location.
      string endpoint=new UriBuilder(uri.Scheme,uri.Host,uri.Port).Uri.AbsoluteUri;
      Trace("http","proxy.resolved","info",J.Obj("url",url,"networkMode",mode,"proxyEnabled",true,"proxyLoopback",uri.IsLoopback,
        "transport",uri.Scheme,"port",uri.Port,"proxyEndpoint",endpoint));
      if (uri.Scheme == "http") return new FixedProxy(uri);
      lock (tunnels) {
        ProxyTunnel tunnel;
        if (!tunnels.TryGetValue(address, out tunnel)) { tunnel = new ProxyTunnel(uri); tunnels[address] = tunnel; }
        return tunnel.Proxy;
      }
    }
    public string MediaProxy(string url) {
      if(Fusion.Enabled)throw new InvalidOperationException("Media helpers are unavailable in multi-interface HTTP mode.");
      if (!Vpn.Enabled) return store.Proxy(url);
      var proxy = Proxy(url); var address = proxy.GetProxy(J.Url(url));
      var credentials = proxy.Credentials.GetCredential(address, "Basic");
      return new UriBuilder(address) { UserName = credentials.UserName, Password = credentials.Password }.Uri.AbsoluteUri;
    }
    public void Configure(Action change) {
      lock (routing) {
        foreach (var entry in requests) { var request = entry.Target as WebRequest; if (request != null) request.Abort(); }
        requests.Clear(); change(); Fusion.Reset();
      }
    }
    public bool FtpAllowed {get{return !Vpn.Enabled&&!Fusion.Enabled&&J.Str(store.Settings,"proxyMode")=="direct";}}
    public FtpWebRequest CreateFtpRequest(Uri uri){
      lock(routing){
        if(!FtpAllowed)throw new InvalidOperationException("FTP/FTPS requires direct mode without VPN or selected adapters; no route fallback");
        var request=(FtpWebRequest)WebRequest.Create(uri);request.Proxy=null;
        requests.RemoveAll(entry=>!entry.IsAlive);requests.Add(new WeakReference(request));return request;
      }
    }
    public void ApplySettings(Action change){
      lock(routing){
        change();
        if(!FtpAllowed)foreach(var entry in requests){var request=entry.Target as FtpWebRequest;if(request!=null)request.Abort();}
      }
    }
    HttpWebRequest Request(string url,string routeId=null,string requestId=null) {
      lock (routing) {
        var request = (HttpWebRequest)WebRequest.Create(J.Url(url));
        if(Fusion.Enabled) {
          if(Vpn.Enabled)throw new InvalidOperationException("VPN and multiple interfaces cannot be combined");
          routeId=routeId??Fusion.SelectId();request.Proxy=Fusion.ProxyFor(routeId);
        } else {
          if(routeId!=null)throw new IOException("Selected download route was disabled");
          request.Proxy=Proxy(url);
        }
        request.ConnectionGroupName = "Baran-" + (routeId??J.Str(store.Settings, "vpnInterfaceId"));
        Trace("http","route.selected","info",J.Obj("requestId",requestId,"url",url,"proxyMode",J.Str(store.Settings,"proxyMode"),
          "proxyEnabled",request.Proxy!=null,"vpnEnabled",Vpn.Enabled,"fusionEnabled",Fusion.Enabled,
          "routeId",routeId??(Vpn.Enabled?J.Str(store.Settings,"vpnInterfaceId"):null)));
        requests.RemoveAll(entry => !entry.IsAlive); requests.Add(new WeakReference(request)); return request;
      }
    }
    public static IDictionary<string,string> ScopedHeaders(string from,string to,IDictionary<string,string> headers) {
      var safe = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
      if(headers==null) return safe;
      var normalized=new Dictionary<string,string>(headers,StringComparer.OrdinalIgnoreCase);
      BrowserSessionPolicy.CheckScope(J.Url(to).AbsoluteUri,normalized,J.Now());
      bool same = HostBudget.Origin(from).Equals(HostBudget.Origin(to),StringComparison.OrdinalIgnoreCase);
      foreach(var entry in headers)
        if(same || new [] {"user-agent","accept","accept-language"}.Contains(entry.Key.ToLowerInvariant())) safe[entry.Key]=entry.Value;
      return safe;
    }
    public async Task<HttpWebResponse> Open(string input, IDictionary<string, string> headers, CancellationToken token, long? start = null, long? end = null, bool redirects = true,string routeId=null) {
      string requestId=Guid.NewGuid().ToString("N"),current=input,phase="route",reason="route_selection";
      string parentId=requestId;
      try {
        if(Fusion.Enabled&&routeId==null)routeId=Fusion.SelectId();
        reason="url_validation";
        current=J.Url(input).AbsoluteUri;
        phase="scope";reason="session_scope";
        var scoped=ScopedHeaders(current,current,headers);
        for(int hops=0;;hops++) {
          token.ThrowIfCancellationRequested();
          if(hops>0)requestId=Guid.NewGuid().ToString("N");
          phase="request";
          var response=await OpenOnce(current,scoped,token,start,end,routeId,requestId,parentId).ConfigureAwait(false);
          int status=(int)response.StatusCode;
          if(!redirects || !new [] {301,302,303,307,308}.Contains(status)) return response;
          phase="redirect";
          using(response) {
            reason="redirect_limit";
            if(hops>=8) throw new InvalidDataException("Too many HTTP redirects");
            reason="redirect_location";
            string location=response.Headers["Location"];
            Uri next;
            if(String.IsNullOrEmpty(location)||!Uri.TryCreate(J.Url(current),location,out next)) throw new InvalidDataException("Invalid redirect address");
            next=J.Url(next.AbsoluteUri);
            bool same=HostBudget.Origin(current).Equals(HostBudget.Origin(next.AbsoluteUri),StringComparison.OrdinalIgnoreCase);
            Trace("http","redirect","info",J.Obj("requestId",requestId,"parentId",parentId,"fromUrl",current,"toUrl",next.AbsoluteUri,
              "status",status,"redirectHop",hops+1,"sameOrigin",same,"headersPreserved",same));
            reason="redirect_downgrade";
            if(J.Url(current).Scheme=="https"&&next.Scheme!="https") throw new InvalidDataException("HTTPS redirect downgrade refused");
            // Never forward cookies, authorization, custom API keys, referers or
            // origin-specific validators to a different origin, including a port change.
            reason="redirect_scope";
            scoped=ScopedHeaders(current,next.AbsoluteUri,scoped); current=next.AbsoluteUri;
          }
        }
      } catch(Exception error) {
        // Request-level errors already carry timing and transport detail below.
        if(phase!="request")TraceError("http","open.error",error,J.Obj("requestId",requestId,"parentId",parentId,"url",current,"phase",phase,
          "reason",token.IsCancellationRequested?"caller_canceled":reason));
        throw;
      }
    }
    static Dictionary<string,object> ResponseFields(HttpWebResponse response,string requestId,long elapsed) {
      string range=response.Headers["Content-Range"]??"",type=(response.ContentType??"").Split(';')[0].Trim(),encoding=response.Headers["Content-Encoding"]??"";
      if(range.Length>120||!System.Text.RegularExpressions.Regex.IsMatch(range,@"^(?:bytes (?:[0-9]+-[0-9]+|\*)/(?:[0-9]+|\*)|)$"))range="invalid";
      if(type.Length>160||!System.Text.RegularExpressions.Regex.IsMatch(type,@"^[A-Za-z0-9!#$&^_.+-]+/[A-Za-z0-9!#$&^_.+-]+$"))type=type.Length==0?"absent":"invalid";
      if(encoding.Length>64||!System.Text.RegularExpressions.Regex.IsMatch(encoding,@"^[A-Za-z0-9, -]*$"))encoding="invalid";
      string etag=response.Headers["ETag"];
      return J.Obj("requestId",requestId,"url",response.ResponseUri.AbsoluteUri,"elapsedMs",elapsed,"status",(int)response.StatusCode,
        "contentLength",response.ContentLength,"contentRange",range,"contentType",type,"contentEncoding",encoding,
        "hasETag",!String.IsNullOrEmpty(etag),"strongETag",System.Text.RegularExpressions.Regex.IsMatch(etag??"", "^\\\"[^\\\"\\r\\n]*\\\"$"),
        "hasLastModified",!String.IsNullOrEmpty(response.Headers["Last-Modified"]));
    }
    void TraceResponse(HttpWebResponse response,string requestId,long elapsed) {
      try { Trace("http","response",(int)response.StatusCode>=400?"warn":"info",ResponseFields(response,requestId,elapsed)); } catch { }
    }
    async Task<HttpWebResponse> OpenOnce(string input, IDictionary<string,string> headers, CancellationToken token,long? start,long? end,string routeId,string requestId,string parentId) {
      var stopwatch=System.Diagnostics.Stopwatch.StartNew();string phase="prepare";bool timedOut=false;
      Trace("http","request.begin","info",J.Obj("requestId",requestId,"parentId",parentId,"url",input,"method","GET","rangeStart",start,"rangeEnd",end,
        "proxyMode",J.Str(store.Settings,"proxyMode"),"vpnEnabled",Vpn.Enabled,"fusionEnabled",Fusion.Enabled,"routeId",routeId));
      try {
        var uri=J.Url(input);
        var request = Request(uri.AbsoluteUri,routeId,requestId);
        request.Method = "GET"; request.AllowAutoRedirect = false;
        request.AutomaticDecompression = DecompressionMethods.None;
        request.UserAgent = J.Str(store.Settings, "userAgent");
        request.Accept = "*/*"; request.Headers["Accept-Encoding"] = "identity";
        request.Timeout = headerTimeoutMilliseconds; request.ReadWriteTimeout = 30000;
        var site=SiteRule.For(store.Settings,uri.AbsoluteUri);if(site!=null)headers=site.Headers(headers);
        if (headers != null) foreach (var entry in headers) {
          string key = entry.Key.ToLowerInvariant();
          if(key==BrowserSessionPolicy.ScopeKey.ToLowerInvariant()||key==BrowserSessionPolicy.ExpiryKey.ToLowerInvariant())continue;
          if (key == "range" || key == "host" || key == "content-length" || key == "connection" || key == "accept-encoding" || key == "proxy-authorization" || key == "proxy-connection" || key == "ftpuser" || key == "ftppassword") continue;
          if (key == "user-agent") request.UserAgent = entry.Value;
          else if (key == "accept") request.Accept = entry.Value;
          else if (key == "referer") request.Referer = entry.Value;
          else if (key == "content-type") request.ContentType = entry.Value;
          else request.Headers[entry.Key] = entry.Value;
        }
        Trace("http","request.configured","info",J.Obj("requestId",requestId,"siteRule",site==null?null:site.Origin,
          "hasCookie",headers!=null&&headers.Keys.Any(k=>k.Equals("Cookie",StringComparison.OrdinalIgnoreCase)),
          "hasAuthorization",headers!=null&&headers.Keys.Any(k=>k.Equals("Authorization",StringComparison.OrdinalIgnoreCase)),
          "hasReferer",!String.IsNullOrEmpty(request.Referer),"hasUserAgent",!String.IsNullOrEmpty(request.UserAgent)));
        if (start.HasValue) { if (end.HasValue) request.AddRange(start.Value, end.Value); else request.AddRange(start.Value); }
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(token); timeout.CancelAfter(headerTimeoutMilliseconds);
        var registration = timeout.Token.Register(request.Abort);
        phase="headers";
        try {
          HttpWebResponse response;
          try { response=(HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false); }
          catch (WebException error) { if (error.Response is HttpWebResponse) response=(HttpWebResponse)error.Response; else throw; }
          if(timeout.IsCancellationRequested) {
            response.Close();token.ThrowIfCancellationRequested();
            throw new WebException("Timed out waiting for server response headers.",WebExceptionStatus.Timeout);
          }
          TraceResponse(response,requestId,stopwatch.ElapsedMilliseconds);
          return response;
        } finally { timedOut=timeout.IsCancellationRequested&&!token.IsCancellationRequested;registration.Dispose(); timeout.Dispose(); }
      } catch(Exception error) {
        var web=error as WebException;
        bool headerTimedOut=phase=="headers"&&(timedOut||(web!=null&&web.Status==WebExceptionStatus.Timeout));
        Exception reported=error;
        // Abort is how HttpWebRequest's asynchronous deadline is enforced; it
        // must not masquerade as a user cancellation or skip probe recovery.
        if(token.IsCancellationRequested&&!(error is OperationCanceledException))
          reported=new OperationCanceledException("Download request canceled.",error,token);
        else if(headerTimedOut&&(web==null||web.Status!=WebExceptionStatus.Timeout))
          reported=new WebException("Timed out waiting for server response headers.",error,WebExceptionStatus.Timeout,null);
        TraceError("http","request.error",reported,J.Obj("requestId",requestId,"url",input,"phase",phase,"elapsedMs",stopwatch.ElapsedMilliseconds,
          "timeout",headerTimeoutMilliseconds,"reason",token.IsCancellationRequested?"caller_canceled":headerTimedOut?"header_timeout":"request_failure","canceled",token.IsCancellationRequested));
        if(!Object.ReferenceEquals(reported,error))throw reported;
        throw;
      }
    }
    public static Dictionary<string, string> Headers(object value) { var strings = value as IDictionary<string, string>; return strings == null ? J.Map(value).ToDictionary(p => p.Key, p => Convert.ToString(p.Value)) : new Dictionary<string, string>(strings); }
    public static async Task<byte[]> Read(Stream stream, int maximum, CancellationToken token) {
      var buffer = new byte[16384];
      using (var output = new MemoryStream()) {
        while (true) {
          int count = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
          if (count == 0) break;
          if (output.Length + count > maximum) throw new Exception("Response exceeds the allowed size");
          output.Write(buffer, 0, count);
        }
        return output.ToArray();
      }
    }
    public async Task<Dictionary<string, object>> Probe(string url, object headers = null, CancellationToken token = default(CancellationToken)) {
      var stopwatch=System.Diagnostics.Stopwatch.StartNew();
      int attempt=0,status=0;string phase="budget",reason="";bool rangeProbe=true;
      Trace("http","probe.begin","info",J.Obj("url",url,"rangeStart",0,"rangeEnd",0));
      try {
        // A compatibility retry keeps an explicitly selected interface too.
        // If that route disappears, Open fails closed instead of selecting a
        // different interface for the ordinary GET.
        phase="route";string probeRouteId=Fusion.Enabled?Fusion.SelectId():null;
        for(;;attempt++) {
          phase="budget";reason="";status=0;
          Trace("http","probe.attempt","info",J.Obj("url",url,"attempt",attempt+1,"rangeRequested",rangeProbe));
          using (await Budget.Enter(url,token).ConfigureAwait(false)) {
          phase="request";
          HttpWebResponse opened;
          try { opened=await Open(url,Headers(headers),token,rangeProbe?(long?)0:null,rangeProbe?(long?)0:null,true,probeRouteId).ConfigureAwait(false); }
          catch(WebException error) {
            token.ThrowIfCancellationRequested();
            if(!rangeProbe||error.Status!=WebExceptionStatus.Timeout)throw;
            // Some origins/proxies never answer tiny range probes although a
            // normal GET works. Retry once without Range on the same route;
            // do not infer range support or switch to a direct connection.
            rangeProbe=false;
            Trace("http","probe.retry","warn",J.Obj("url",url,"attempt",attempt+1,"reason","range_header_timeout","decision","plain_get","rangeRequested",false));
            continue;
          }
          using (var response = opened) {
            phase="status";status = (int)response.StatusCode;
            if(status==429||status==503) {
              reason="server_busy";
              Budget.Refused(url,response.Headers["Retry-After"]);
              if(attempt<2) {
                Trace("http","probe.retry","warn",J.Obj("url",url,"status",status,"attempt",attempt+1,"reason",reason));
                continue;
              }
              throw new InvalidDataException("Server busy during probe (HTTP "+status+"); retry later");
            }
            if(rangeProbe&&new[]{400,405,416,501}.Contains(status)) {
              rangeProbe=false;
              Trace("http","probe.retry","warn",J.Obj("url",url,"status",status,"attempt",attempt+1,"reason","range_refused","decision","plain_get","rangeRequested",false));
              continue;
            }
            if (status != 200 && status != 206) {
              reason=status==416?"range_refused":"http_status";
              throw new InvalidDataException("HTTP " + status);
            }
            if(!rangeProbe&&status==206) {
              reason="unexpected_partial";throw new InvalidDataException("Unexpected partial response to a whole-file request");
            }
            phase="response_policy";
            BrowserSessionPolicy.ValidateResponse(response.ResponseUri, response.ContentType);
            long size = response.ContentLength;
            string range = response.Headers["Content-Range"] ?? "";
            phase="range";
            if (status == 206) {
              // A probe requested exactly byte 0; never infer a total from an arbitrary Content-Range.
              var match = System.Text.RegularExpressions.Regex.Match(range, @"^bytes 0-0/([1-9][0-9]*|\*)$");
              if (!match.Success || (response.ContentLength >= 0 && response.ContentLength != 1)) {
                reason="invalid_range";throw new InvalidDataException("Invalid range probe response");
              }
              if (match.Groups[1].Value == "*") size = 0;
              else if (!Int64.TryParse(match.Groups[1].Value, out size)) {
                reason="invalid_range_total";throw new InvalidDataException("Invalid range total");
              }
            } else Trace("http","probe.range_ignored","info",J.Obj("url",url,"status",status,"resumable",false,"decision","single_stream"));
            phase="metadata";
            string name = Path.GetFileName(response.ResponseUri.AbsolutePath);
            var disposition = response.Headers["Content-Disposition"] ?? "";
            var encoded = System.Text.RegularExpressions.Regex.Match(disposition, "filename\\*=UTF-8''([^;]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var plain = System.Text.RegularExpressions.Regex.Match(disposition, "filename=\"?([^\";]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (encoded.Success) name = Uri.UnescapeDataString(encoded.Groups[1].Value);
            else if (plain.Success) name = plain.Groups[1].Value;
            var result=J.Obj("url", url, "finalUrl", response.ResponseUri.AbsoluteUri, "fileName", J.SafeName(Uri.UnescapeDataString(name)),
              "size", Math.Max(0, size), "resumable", status == 206, "contentType", response.ContentType, "probeElapsedMs",stopwatch.ElapsedMilliseconds,
              "etag", response.Headers["ETag"], "lastModified", response.Headers["Last-Modified"], "serverSha256", IntegrityDigest.WholeSha256(status,response.Headers),
              "headers", J.Obj("content-type", response.ContentType));
            Trace("http","probe.complete","info",J.Obj("url",url,"finalUrl",response.ResponseUri.AbsoluteUri,"elapsedMs",stopwatch.ElapsedMilliseconds,
              "status",status,"attempt",attempt+1,"size",Math.Max(0,size),"resumable",status==206,"rangeRequested",rangeProbe));
            return result;
          }
          }
        }
      } catch(Exception error) {
        var web=error as WebException;
        if(web!=null&&web.Status==WebExceptionStatus.Timeout)reason="header_timeout";
        TraceError("http","probe.error",error,J.Obj("url",url,"status",status,"phase",phase,"reason",reason.Length==0?phase:reason,
          "attempt",attempt+1,"elapsedMs",stopwatch.ElapsedMilliseconds,"canceled",token.IsCancellationRequested,"rangeRequested",rangeProbe));
        throw;
      }
    }
    public async Task<string> GithubText(string url, object headers) {
      for (int attempt = 0; ; attempt++) {
        try {
          using (var timeout = new CancellationTokenSource(30000))
          using (var response = await Open(url, Headers(headers), timeout.Token).ConfigureAwait(false))
          using (timeout.Token.Register(response.Close)) {
            int status = (int)response.StatusCode;
            if ((status == 403 || status == 429) && response.Headers["X-RateLimit-Remaining"] == "0") throw new Exception("GitHub API rate limit reached. Add a personal access token in Settings > Tools, or wait for the limit to reset.");
            if (status == 404) throw new Exception("Repository not found or not accessible to this account.");
            if (status < 200 || status >= 300) throw new Exception("GitHub API HTTP " + status);
            return Encoding.UTF8.GetString(await Read(response.GetResponseStream(), 8 * 1024 * 1024, timeout.Token).ConfigureAwait(false));
          }
        } catch (WebException error) {
          // Retry transport failures only, preserving HTTP and security errors.
          if (attempt >= 2 || error.Status == WebExceptionStatus.TrustFailure || error.Status == WebExceptionStatus.SecureChannelFailure) throw new Exception("Could not reach GitHub. Check your connection or proxy.");
        }
        await Task.Delay(400 * (attempt + 1)).ConfigureAwait(false);
      }
    }
    public async Task<string> Text(string url, int maximum, object headers = null, CancellationToken token = default(CancellationToken)) {
      using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
      timeout.CancelAfter(90000);
      using (var response = await Open(url, Headers(headers), timeout.Token).ConfigureAwait(false))
      using (timeout.Token.Register(response.Close)) {
        if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300) throw new Exception("HTTP " + (int)response.StatusCode);
        return System.Text.Encoding.UTF8.GetString(await Read(response.GetResponseStream(), maximum, timeout.Token).ConfigureAwait(false));
      }
      }
    }
    public async Task<string> Api(string url, object headers, string form) {
      var request = Request(url);
      request.AllowAutoRedirect = false;
      request.UserAgent = J.Str(store.Settings, "userAgent"); request.Method = form == null ? "GET" : "POST";
      foreach (var entry in Headers(headers)) request.Headers[entry.Key] = entry.Value;
      using (var timeout = new CancellationTokenSource(30000))
      using (timeout.Token.Register(request.Abort)) {
        if (form != null) {
          byte[] bytes = System.Text.Encoding.UTF8.GetBytes(form); request.ContentType = "application/x-www-form-urlencoded"; request.ContentLength = bytes.Length;
          using (var output = await request.GetRequestStreamAsync().ConfigureAwait(false)) await output.WriteAsync(bytes, 0, bytes.Length, timeout.Token).ConfigureAwait(false);
        }
        HttpWebResponse response;
        try { response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false); }
        catch (WebException error) { if (!(error.Response is HttpWebResponse)) throw new Exception("Provider connection failed"); response = (HttpWebResponse)error.Response; }
        using (response) {
          if ((int)response.StatusCode < 200 || (int)response.StatusCode >= 300) throw new Exception("Provider HTTP " + (int)response.StatusCode + ". Check your token, account and host availability.");
          return System.Text.Encoding.UTF8.GetString(await Read(response.GetResponseStream(), 1024 * 1024, timeout.Token).ConfigureAwait(false));
        }
      }
    }
    public void Dispose() { Usage.Flush(); Fusion.Dispose(); Vpn.Dispose(); lock (tunnels) { foreach (var value in tunnels.Values) value.Dispose(); tunnels.Clear(); } }
  }
}
