using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Baran {
  public static class BrowserSessionPolicy {
    public const string ScopeKey="X-Baran-Session-Url", ExpiryKey="X-Baran-Session-Expires";
    public static Dictionary<string,object> SessionHeaders(string raw,string cookie,long expires,long now){
      Uri uri;
      if(!Uri.TryCreate(raw,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0||uri.Fragment.Length!=0||raw.Length>8192||GoogleVerification(uri)||IsSignIn(uri))throw new ArgumentException("Session review requires a supported exact HTTPS file URL");
      if(expires<=now||expires-now>10*60*1000L||String.IsNullOrEmpty(cookie)||cookie.Length>8192||cookie.Any(c=>c<32||c>126))throw new ArgumentException("Invalid or expired session");
      foreach(string part in cookie.Split(';'))if(!Regex.IsMatch(part.Trim(),@"^[!#$%&'*+\-.^_|~0-9A-Za-z]+=[\x21\x23-\x2b\x2d-\x3a\x3c-\x5b\x5d-\x7e]*$"))throw new ArgumentException("Invalid session cookie");
      return new Dictionary<string,object>{{"Cookie",cookie},{ScopeKey,uri.AbsoluteUri},{ExpiryKey,expires.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
    }
    public static void CheckScope(string url,IDictionary<string,string> headers,long now){
      if(headers==null)return;
      string scope,expiry;bool scoped=headers.TryGetValue(ScopeKey,out scope),timed=headers.TryGetValue(ExpiryKey,out expiry);long expires;
      if(!scoped&&!timed)return;
      if(!scoped||!timed||!Int64.TryParse(expiry,out expires)||expires<=now||expires-now>10*60*1000L||!String.Equals(scope,url,StringComparison.Ordinal)||!url.StartsWith("https://",StringComparison.OrdinalIgnoreCase))throw new System.IO.InvalidDataException("Browser session expired or URL changed; recapture this exact link in the browser");
    }
    // Remove expired browser credentials without making the task look like an
    // ordinary unauthenticated request. The scope sentinel continues to reject
    // retries until the user deliberately captures a fresh session.
    public static bool ScrubExpired(IDictionary<string,object> headers,long now){
      if(headers==null)return false;
      string scopeKey=headers.Keys.FirstOrDefault(k=>k.Equals(ScopeKey,StringComparison.OrdinalIgnoreCase));
      string expiryKey=headers.Keys.FirstOrDefault(k=>k.Equals(ExpiryKey,StringComparison.OrdinalIgnoreCase));
      if(scopeKey==null&&expiryKey==null)return false;
      long expires;Uri target;
      bool valid=scopeKey!=null&&expiryKey!=null&&Int64.TryParse(Convert.ToString(headers[expiryKey]),out expires)&&expires>now&&expires-now<=10*60*1000L&&Uri.TryCreate(Convert.ToString(headers[scopeKey]),UriKind.Absolute,out target)&&target.Scheme=="https"&&target.UserInfo.Length==0;
      if(valid)return false;
      bool changed=false;
      foreach(string key in headers.Keys.Where(k=>!k.Equals(ScopeKey,StringComparison.OrdinalIgnoreCase)&&!k.Equals(ExpiryKey,StringComparison.OrdinalIgnoreCase)).ToArray()){headers.Remove(key);changed=true;}
      if(expiryKey==null||Convert.ToString(headers[expiryKey])!="0"){if(expiryKey!=null)headers.Remove(expiryKey);headers[ExpiryKey]="0";changed=true;}
      if(scopeKey==null){headers[ScopeKey]="expired";changed=true;}
      return changed;
    }
    public const string BrowserMessage = "The site returned a sign-in or admin page instead of a file. Check the browser session. / سایت به‌جای فایل، صفحهٔ ورود یا مدیریت را فرستاد. وضعیت ورود را بررسی کنید.";
    public static bool GoogleVerification(Uri url) {
      return url.Host.Equals("search.google.com", StringComparison.OrdinalIgnoreCase) &&
        Uri.UnescapeDataString(url.AbsolutePath).IndexOf("/search-console/verification-download", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    static bool PanelPort(int port) {
      return port==2082 || port==2083 || port==2086 || port==2087 || port==2095 || port==2096;
    }
    // Keep aligned with browser-extension/background.js. Check the actual path and
    // parameter names, never a substring in another URL, a filename or a fragment.
    public static bool RequiresBrowser(string value) {
      Uri url;
      if(!Uri.TryCreate(value, UriKind.Absolute, out url) || (url.Scheme!="http" && url.Scheme!="https"))return false;
      if(PanelPort(url.Port) || GoogleVerification(url))return true;
      string path=Uri.UnescapeDataString(url.AbsolutePath).ToLowerInvariant();
      if(Regex.IsMatch(path,@"/(?:cpsess[0-9]+|wp-login\.php)(?:/|$)|/wp-admin(?:/?$|/.*\.php(?:/|$))"))return true;
      if(url.Query.Length==0)return false;
      foreach(string pair in url.Query.Substring(1).Split('&')){
        int at=pair.IndexOf('=');
        string key=Uri.UnescapeDataString(at<0?pair:pair.Substring(0,at)).ToLowerInvariant();
        if(key=="_wpnonce" || key=="_ajax_nonce")return true;
        if(key=="_wp_http_referer" && at>=0 && Regex.IsMatch(Uri.UnescapeDataString(pair.Substring(at+1)).ToLowerInvariant(),@"/wp-admin(?:/|$|\?)"))return true;
      }
      return false;
    }
    public static bool IsSignIn(Uri url) {
      string path=Uri.UnescapeDataString(url.AbsolutePath).ToLowerInvariant();
      if(Regex.IsMatch(path,@"/wp-login\.php(?:/|$)") || (PanelPort(url.Port) && Regex.IsMatch(path,@"/login(?:/|$)")))return true;
      return url.Host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase) &&
        (url.AbsolutePath.StartsWith("/v3/signin", StringComparison.OrdinalIgnoreCase) ||
         url.AbsolutePath.StartsWith("/signin", StringComparison.OrdinalIgnoreCase) ||
         url.AbsolutePath.StartsWith("/ServiceLogin", StringComparison.OrdinalIgnoreCase));
    }
    public static void ValidateResponse(Uri url, string contentType) {
      string type = (contentType ?? "").Split(';')[0].Trim();
      if ((type.Equals("text/html", StringComparison.OrdinalIgnoreCase) || type.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)) && (IsSignIn(url) || RequiresBrowser(url.AbsoluteUri)))
        throw new System.IO.InvalidDataException(BrowserMessage);
    }
  }
  // Tickets are created by the desktop only after the user selects a paused
  // task. They are never persisted or inferred from a similar filename.
  public static class BrowserRecapture {
    sealed class Pending { public string Token,TaskId,Name,Origin;public long Expires;public bool Busy; }
    static readonly object Gate=new object();
    static readonly List<Pending> Tickets=new List<Pending>();
    static void Prune(long now){Tickets.RemoveAll(t=>t.Expires<=now);}
    public static Dictionary<string,object> Begin(string taskId,string name,string sourceUrl,long now){
      Uri source;if(String.IsNullOrEmpty(taskId)||!Uri.TryCreate(sourceUrl,UriKind.Absolute,out source)||!(source.Scheme=="https"||source.Scheme=="http")||source.UserInfo.Length!=0)throw new ArgumentException("Select a direct HTTP download");
      lock(Gate){
        Prune(now);
        if(Tickets.Any(t=>t.TaskId==taskId&&t.Busy))throw new InvalidOperationException("Link verification is already running");
        Tickets.RemoveAll(t=>t.TaskId==taskId);
        if(Tickets.Count>=8)throw new InvalidOperationException("At most eight browser recaptures can be pending");
        var ticket=new Pending{Token=Guid.NewGuid().ToString("N"),TaskId=taskId,Name=(name??"").Length>180?name.Substring(0,180):name??"",Origin=source.GetLeftPart(UriPartial.Authority),Expires=now+5*60*1000L};
        Tickets.Add(ticket);return Public(ticket);
      }
    }
    static Dictionary<string,object> Public(Pending t){return new Dictionary<string,object>{{"ticket",t.Token},{"name",t.Name},{"origin",t.Origin},{"expiresAt",t.Expires}};}
    public static object[] List(long now){lock(Gate){Prune(now);return Tickets.Where(t=>!t.Busy).Select(t=>(object)Public(t)).ToArray();}}
    public static string Claim(string token,string url,long now){
      Uri target;if(!Uri.TryCreate(url,UriKind.Absolute,out target)||!(target.Scheme=="https"||target.Scheme=="http")||target.UserInfo.Length!=0||target.Fragment.Length!=0)throw new ArgumentException("Unsupported recapture URL");
      lock(Gate){
        Prune(now);var ticket=Tickets.FirstOrDefault(t=>t.Token==token);
        if(ticket==null||ticket.Busy||!String.Equals(ticket.Origin,target.GetLeftPart(UriPartial.Authority),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Recapture expired, already used, or belongs to a different site");
        ticket.Busy=true;return ticket.TaskId;
      }
    }
    public static void Complete(string token){lock(Gate)Tickets.RemoveAll(t=>t.Token==token);}
    public static void Release(string token){lock(Gate){var ticket=Tickets.FirstOrDefault(t=>t.Token==token);if(ticket!=null)ticket.Busy=false;}}
  }
}
