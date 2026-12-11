using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Baran;

public static class DiagnosticsFixture {
  static int checks;
  static void Check(bool value,string message){Interlocked.Increment(ref checks);if(!value)throw new Exception(message);}
  static string Text(string file){
    // The logger still owns its write handle after Flush. The reader must
    // permit that existing writer, as the production exporter does.
    using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
    using(var reader=new StreamReader(stream,Encoding.UTF8))return reader.ReadToEnd();
  }
  static string[] Lines(string file){return Text(file).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);}
  static object[] Read(string file){return Lines(file).Select(J.Decode).ToArray();}
  static async Task Concurrent(Diagnostics log,int group){
    using(log.Scope("task-"+group)){
      await Task.Yield();
      for(int n=0;n<64;n++)log.Log("http","progress","debug",null,J.Obj("attempt",n,"phase","concurrent"));
      Check(log.CurrentTaskId=="task-"+group,"async task scope survives continuation");
    }
  }
  static void Privacy(string root){
    string profile=Path.Combine(root,"privacy"), exported=Path.Combine(root,"download-diagnostics.jsonl");
    using(var log=new Diagnostics(profile)){
      using(log.Scope("outer")){
        log.Log("http","request","info",null,J.Obj("requestId","req-1","status",400,"rangeStart",0L,"rangeEnd",0L,
          "contentRange","bytes 0-0/1234","contentLength",1234L,"contentType","application/zip","method","GET","hasCookie",true,
          "received",3,"added",1,"duplicates",1,"rejected",1,
          "browserStream",false,"requiresBrowser",true,"proxyEnabled",true,"proxyLoopback",true,
          "networkMode","system","transport","http","port",18081,"proxyEndpoint","http://fixture-private-proxy.example:18081",
          "url","https://fixture_user:fixture_password@public.example/cpsess1234567890/admin?nonce=fixture_nonce#fixture_fragment",
          "reason","https://public.example/private/export?token=fixture_reason C:\\Users\\FixtureUser\\secret.txt cpsess1234567890 token=fixture_token",
          "cookie","fixture_cookie","authorization","fixture_auth","headers",J.Obj("Cookie","fixture_cookie"),
          "payload","fixture_payload","routeId","fixture_private_route","filePath",profile));
        using(log.Scope("inner"))log.Log("core","inner","info",null);
        Check(log.CurrentTaskId=="outer","nested scope restores outer task");
        log.Error("http","failure",null,new WebException("fixture_exception_message Cookie: fixture_cookie",
          new SocketException(10061),WebExceptionStatus.ConnectFailure,null),J.Obj("phase","response"));
      }
      Check(log.CurrentTaskId==null,"scope restores empty context");
      Task.WaitAll(Enumerable.Range(0,8).Select(i=>Task.Run(()=>Concurrent(log,i))).ToArray());
      Check(log.Flush(),"queued events flush");
      string active=Path.Combine(profile,"diagnostics","events.jsonl");
      string text=Text(active);object[] rows=Read(active);
      foreach(string secret in new[]{"fixture_user","fixture_password","fixture_nonce","fixture_fragment","fixture_reason","FixtureUser","fixture_token","fixture_cookie","fixture_auth","fixture_payload","fixture_private_route","fixture_exception_message","fixture-private-proxy.example","cpsess1234567890",profile})
        Check(!text.Contains(secret),"secret excluded "+secret);
      Check(rows.Length==515,"all concurrent events recorded exactly once");
      foreach(object row in rows){
        Check(J.Num(row,"schema")==1&&J.Str(row,"utc").EndsWith("Z"),"UTC structured event");
        Check(J.Str(row,"sessionId")==log.SessionId,"session correlation");
      }
      var first=J.Get(rows[0],"fields");var target=J.Get(first,"url");
      Check(J.Str(target,"origin")=="https://public.example","public origin retained without userinfo");
      Check(J.Bool(target,"hasQuery")&&J.Str(target,"pathHash").Length==20&&J.Str(target,"urlHash").Length==20,"private path and query represented by fingerprints");
      Check(J.Num(first,"status")==400&&J.Num(first,"contentLength")==1234&&J.Str(first,"contentRange")=="bytes 0-0/1234","HTTP evidence retained");
      Check(J.Num(first,"received")==3&&J.Num(first,"added")==1&&J.Num(first,"duplicates")==1&&J.Num(first,"rejected")==1,"browser import counters retained without URL lists");
      Check(!J.Bool(first,"browserStream")&&J.Bool(first,"requiresBrowser"),"session-bound URL provenance differs from an active browser transfer");
      Check(J.Bool(first,"proxyEnabled")&&J.Bool(first,"proxyLoopback")&&J.Num(first,"port")==18081&&J.Str(first,"transport")=="http"&&J.Str(first,"networkMode")=="system","effective proxy route metadata retained");
      Check(J.Str(first,"proxyEndpointHash").Length==20&&!J.Map(first).ContainsKey("proxyEndpoint"),"proxy endpoint represented only by a fingerprint");
      Check(J.Bool(first,"hasCookie")&&!J.Map(first).ContainsKey("cookie")&&!J.Map(first).ContainsKey("headers"),"credential presence without values");
      Check(J.Str(rows[1],"taskId")=="inner"&&J.Str(rows[2],"taskId")=="outer","nested events correlated");
      var errors=J.List(J.Get(J.Get(rows[2],"fields"),"exceptions"));
      Check(errors.Length==2&&J.Str(errors[0],"webStatus")=="ConnectFailure"&&J.Str(errors[1],"socketCode")=="ConnectionRefused","typed inner exception chain retained");
      for(int n=0;n<8;n++)Check(rows.Count(row=>J.Str(row,"taskId")=="task-"+n)==64,"parallel task scopes isolated");
      object settings=J.Obj("connections",8,"maxConcurrent",3,"proxyMode","manual","proxyPassword","fixture_export_password",
        "downloadDir",profile,"githubToken","fixture_export_token","vpnInterfaceId","fixture_adapter","siteRules",new object[]{J.Obj("Cookie","fixture_export_cookie")});
      var result=log.Export(exported,"2.2.1",settings,"outer");
      Check(J.Num(result,"events")==2&&J.Num(result,"dropped")==0&&J.Num(result,"writeFailures")==0,"task export contains only its events");
      var exportedRows=Read(exported);var manifest=exportedRows[0];Guid id;
      Check(J.Str(manifest,"kind")=="manifest"&&J.Str(manifest,"appVersion")=="2.2.1"&&Guid.TryParse(J.Str(manifest,"buildId"),out id),"manifest identifies app and assembly build");
      Check(J.Str(manifest,"selectedTaskId")=="outer"&&J.Bool(J.Get(manifest,"settings"),"vpnConfigured"),"manifest preserves useful context");
      Check(exportedRows.Skip(1).All(row=>J.Str(row,"taskId")=="outer"),"task export never includes other tasks");
      text=Text(exported);
      foreach(string secret in new[]{"fixture_export_password","fixture_export_token","fixture_adapter","fixture_export_cookie",profile})Check(!text.Contains(secret),"private settings excluded");
      log.Export(exported,"2.2.1",settings);
      Check(Read(exported).Length==rows.Length+1,"general export includes all retained tasks");
      bool blocked=false;try{log.Export(active,"2.2.1",settings);}catch(InvalidOperationException){blocked=true;}
      Check(blocked,"export cannot replace active diagnostic file");
    }
    Check(Diagnostics.SanitizeText("Cookie: fixture_cookie; private=fixture_other\r\nAuthorization: Bearer fixture_bearer").IndexOf("fixture_",StringComparison.Ordinal)<0,"credential header tails removed");
    foreach(string message in new[]{
      "Access denied to C:\\Users\\Jane Doe\\Private Files\\fixture_document.zip",
      "Could not find a part of path 'C:\\Users\\Jane Doe\\Private Files\\fixture_document.zip'",
      "Write failed at \\\\server\\Jane Doe\\Private Files\\fixture_document.zip",
      "Write failed at '/home/Jane Doe/Private Files/fixture_document.zip'",
      "{\"password\":\"short-secret\",\"Cookie\":\"sid=abc123\"}",
      "{\"Authorization\":\"Basic dTpw\"}",
      "{\"password\":\n \"short-secret\"}"
    }){
      string safe=Diagnostics.SanitizeText(message);
      foreach(string fragment in new[]{"Jane","Doe","Private Files","fixture_document","short-secret","abc123","dTpw"})Check(!safe.Contains(fragment),"multiword paths and JSON credentials removed");
    }
    Check(J.Str(Diagnostics.Url("http://127.0.0.1:8000/private?key=fixture"),"origin")=="http://[address]:8000","IP address hidden while port remains");
    Console.WriteLine("PASS diagnostics: typed HTTP evidence, exception causes, UTC, async correlation, secret removal and export");
  }
  static void Rotation(string root){
    string profile=Path.Combine(root,"rotation");
    string padding=String.Join(" ",Enumerable.Repeat("bounded event detail",25));
    using(var log=new Diagnostics(profile)){
      var data=J.Obj("phase",padding,"status",padding,"contentType",padding,"reason",padding,"state",padding,"kind",padding,"action",padding,"decision",padding,"stage",padding);
      for(int wave=0;wave<20;wave++){
        for(int n=0;n<200;n++)log.Log("http","sample","debug","rotation-task",data);
        Check(log.Flush(),"rotation wave flushed");
      }
      string folder=Path.Combine(profile,"diagnostics");var files=Directory.GetFiles(folder,"*.jsonl");
      Check(files.Length==Diagnostics.MaxFiles,"retains exactly five files after overflow");
      foreach(string file in files){
        Check(new FileInfo(file).Length<=Diagnostics.MaxFileBytes,"each file remains within 2 MiB");
        foreach(string line in Lines(file))Check(J.Num(J.Decode(line),"schema")==1&&Encoding.UTF8.GetByteCount(line)<Diagnostics.MaxLineBytes,"rotation never splits a JSON event");
      }
      string target=Path.Combine(root,"rotated-export.jsonl");var result=log.Export(target,"2.2.1",J.Obj());
      Check(J.Num(result,"bytes")<=Diagnostics.MaxFiles*(long)Diagnostics.MaxFileBytes+8192,"export bounded by retained history");
      var rows=Read(target).Skip(1).ToArray();
      Check(J.Num(rows[0],"sequence")>1&&J.Num(rows.Last(),"sequence")==4000,"rotation preserves newest events in chronological order");
      Check(J.Num(result,"dropped")==0&&J.Num(result,"writeFailures")==0,"rotation has no hidden writer failure");
    }
    Console.WriteLine("PASS diagnostics: bounded rotation retains valid complete recent events");
  }
  static void Unwritable(string root){
    string profile=Path.Combine(root,"unwritable");Directory.CreateDirectory(profile);File.WriteAllText(Path.Combine(profile,"diagnostics"),"fixture");
    using(var log=new Diagnostics(profile)){
      for(int n=0;n<16;n++)log.Log("http","request","info",null,J.Obj("status",200));
      Check(log.Flush(),"failed writes do not strand flush");
      var result=log.Export(Path.Combine(root,"failure-export.jsonl"),"2.2.1",J.Obj());
      Check(J.Num(result,"writeFailures")>0&&J.Num(result,"events")==0,"disk failure is reported without breaking download caller");
    }
    Console.WriteLine("PASS diagnostics: unavailable log folder does not interrupt callers");
  }
  public static int Main(){
    string root=Path.Combine(Path.GetTempPath(),"baran-diagnostics-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
    try{Privacy(root);Rotation(root);Unwritable(root);Console.WriteLine("PASS "+checks+" diagnostic assertions");return 0;}
    catch(Exception error){Console.Error.WriteLine(error);return 1;}
    finally{Directory.Delete(root,true);}
  }
}
