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
    Check(!BrowserSessionPolicy.ScrubExpired(headers,1));
    Check(BrowserSessionPolicy.ScrubExpired(headers,600000));
    Check(!headers.ContainsKey("Cookie")&&Convert.ToString(headers[BrowserSessionPolicy.ExpiryKey])=="0");
    Check(!BrowserSessionPolicy.ScrubExpired(headers,600001));
    var incomplete=new System.Collections.Generic.Dictionary<string,object>{{BrowserSessionPolicy.ScopeKey,"https://example.com/a"},{"Cookie","secret"},{"Authorization","secret"}};
    Check(BrowserSessionPolicy.ScrubExpired(incomplete,10)&&!incomplete.ContainsKey("Cookie")&&!incomplete.ContainsKey("Authorization"));
    var ticket=BrowserRecapture.Begin("task-one","Archive","https://example.com/a?old-token=private",1000);
    string token=Convert.ToString(ticket["ticket"]);
    Check(Convert.ToString(ticket["origin"])=="https://example.com"&&!ticket.ContainsKey("url")&&!ticket.ContainsKey("taskId"));
    Check(BrowserRecapture.List(1001).Length==1);
    rejected=false;try{BrowserRecapture.Claim(token,"https://evil-example.com/a",1002);}catch(InvalidOperationException){rejected=true;}Check(rejected);
    rejected=false;try{BrowserRecapture.Claim(token,"http://example.com/a",1002);}catch(InvalidOperationException){rejected=true;}Check(rejected);
    Check(BrowserRecapture.Claim(token,"https://example.com/new?fresh=1",1002)=="task-one");
    Check(BrowserRecapture.List(1003).Length==0);
    rejected=false;try{BrowserRecapture.Claim(token,"https://example.com/a",1003);}catch(InvalidOperationException){rejected=true;}Check(rejected);
    BrowserRecapture.Release(token);Check(BrowserRecapture.Claim(token,"https://example.com/a",1004)=="task-one");
    BrowserRecapture.Complete(token);
    rejected=false;try{BrowserRecapture.Claim(token,"https://example.com/a",1005);}catch(InvalidOperationException){rejected=true;}Check(rejected);
    var expired=BrowserRecapture.Begin("task-two","File","https://example.com/a",1000);
    rejected=false;try{BrowserRecapture.Claim(Convert.ToString(expired["ticket"]),"https://example.com/a",301000);}catch(InvalidOperationException){rejected=true;}Check(rejected);
    Console.WriteLine("PASS browser recapture: origin-bound expiring single-use tickets, no task duplication, concurrent claims rejected");
    Console.WriteLine("PASS session scope: exact HTTPS link and expiration enforced; expired credentials removed and reject sentinel retained");
    Console.WriteLine("PASS session policy: Google browser-only verification, exact hostname, sign-in rejection and ordinary HTML preserved");
  }
}
