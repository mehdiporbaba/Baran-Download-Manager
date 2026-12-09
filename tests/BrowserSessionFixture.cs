using System;
using Baran;
class BrowserSessionFixture {
  static void Check(bool value) { if (!value) throw new Exception("Session policy regression"); }
  public static void Main() {
    Check(BrowserSessionPolicy.RequiresBrowser("https://search.google.com/u/2/search-console/verification-download?resource_id=example"));
    Check(!BrowserSessionPolicy.RequiresBrowser("https://search.google.com.evil.example/search-console/verification-download"));
    Check(!BrowserSessionPolicy.RequiresBrowser("https://example.com/google-verification.html"));
    bool rejected=false;
    try { BrowserSessionPolicy.ValidateResponse(new Uri("https://accounts.google.com/v3/signin/identifier"), "text/html; charset=utf-8"); } catch (System.IO.InvalidDataException) { rejected=true; }
    Check(rejected);
    BrowserSessionPolicy.ValidateResponse(new Uri("https://example.com/google-verification.html"), "text/html");
    var headers=BrowserSessionPolicy.SessionHeaders("https://example.com/files/a.zip","test=fixture",600000,0);
    var strings=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    foreach(var item in headers)strings[item.Key]=Convert.ToString(item.Value);
    BrowserSessionPolicy.CheckScope("https://example.com/files/a.zip",strings,1);
    rejected=false;try{BrowserSessionPolicy.CheckScope("https://example.com/other.zip",strings,1);}catch(System.IO.InvalidDataException){rejected=true;}Check(rejected);
    rejected=false;try{BrowserSessionPolicy.CheckScope("https://example.com/files/a.zip",strings,600000);}catch(System.IO.InvalidDataException){rejected=true;}Check(rejected);
    Console.WriteLine("PASS session scope: exact HTTPS link and expiration enforced");
    Console.WriteLine("PASS session policy: Google browser-only verification, exact hostname, sign-in rejection and ordinary HTML preserved");
  }
}
