using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Baran {
  public static class BrowserSessionPolicy {
    public const string ScopeKey="X-Baran-Session-Url", ExpiryKey="X-Baran-Session-Expires";
    public static Dictionary<string,object> SessionHeaders(string raw,string cookie,long expires,long now){
      Uri uri;
      if(!Uri.TryCreate(raw,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0||uri.Fragment.Length!=0||raw.Length>8192||RequiresBrowser(raw))throw new ArgumentException("Session review requires a supported exact HTTPS file URL");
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
    public static bool RequiresBrowser(string value) {
      Uri url;
      return Uri.TryCreate(value, UriKind.Absolute, out url) &&
        url.Host.Equals("search.google.com", StringComparison.OrdinalIgnoreCase) &&
        url.AbsolutePath.IndexOf("/search-console/verification-download", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    public static bool IsSignIn(Uri url) {
      return url.Host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase) &&
        (url.AbsolutePath.StartsWith("/v3/signin", StringComparison.OrdinalIgnoreCase) ||
         url.AbsolutePath.StartsWith("/signin", StringComparison.OrdinalIgnoreCase) ||
         url.AbsolutePath.StartsWith("/ServiceLogin", StringComparison.OrdinalIgnoreCase));
    }
    public static void ValidateResponse(Uri url, string contentType) {
      string type = (contentType ?? "").Split(';')[0].Trim();
      if ((type.Equals("text/html", StringComparison.OrdinalIgnoreCase) || type.Equals("application/xhtml+xml", StringComparison.OrdinalIgnoreCase)) && IsSignIn(url))
        throw new System.IO.InvalidDataException("Google returned a sign-in page, not the requested file. Download this file in your signed-in browser. / گوگل صفحهٔ ورود برگرداند؛ این فایل را در مرورگر واردشده دانلود کنید.");
    }
  }
}
