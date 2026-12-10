using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Baran;

// Uses the packaged native network and HttpDownload classes. The only test
// injection is a shorter internal header deadline; HTTP traffic is real.
class NetworkProbeFixture {
  static int Main(string[] args) {
    try { Run(args[0],args[1]).GetAwaiter().GetResult();return 0; }
    catch(Exception error) { Console.Error.WriteLine(error);return 1; }
  }
  static async Task Run(string root,string configPath) {
    var config=J.Map(J.Decode(File.ReadAllText(configPath)));
    var store=new StateStore(root);
    string proxy=J.Str(config,"proxy");
    store.Settings["proxyMode"]=proxy.Length==0?"direct":"manual";
    store.Settings["proxy"]=proxy;store.Settings["archiveTestEnabled"]=false;
    if(J.Get(config,"siteRules")!=null)store.Settings["siteRules"]=J.Get(config,"siteRules");
    var constructor=typeof(NativeNetwork).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,
      new[]{typeof(StateStore),typeof(Diagnostics),typeof(int)},null);
    if(constructor==null)throw new Exception("Missing internal deadline injection boundary");
    Dictionary<string,object> result;
    using(var diagnostics=new Diagnostics(root))
    using(var scope=diagnostics.Scope("network-probe-fixture"))
    using(var network=(NativeNetwork)constructor.Invoke(new object[]{store,diagnostics,(int)J.Num(config,"headerTimeout",1500)}))
    using(var cancellation=new CancellationTokenSource()) {
      int cancelAfter=(int)J.Num(config,"cancelAfter");if(cancelAfter>0)cancellation.CancelAfter(cancelAfter);
      var elapsed=Stopwatch.StartNew();
      try {
        string url=J.Str(config,"url"),mode=J.Str(config,"mode","probe");
        if(mode=="download") {
          string downloads=Path.Combine(root,"downloads");Directory.CreateDirectory(downloads);
          var record=new DownloadRecord(J.Obj("id","network-probe-fixture","kind","http","url",url,"dir",downloads,
            "fileName","output.bin","name","output.bin","headers",J.Get(config,"headers"),"expectedSha256",J.Str(config,"sha256"),"maxConnections",8));
          var download=new HttpDownload(network,store,new RateLimiter(),(item,patch)=>{lock(item.Data){foreach(var pair in patch)item.Data[pair.Key]=pair.Value;}});
          await download.Start(record,cancellation.Token);
          string path=J.Str(record.Data,"filePath");
          string hash;using(var sha=SHA256.Create())using(var file=File.OpenRead(path))hash=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant();
          result=J.Obj("ok",true,"status",J.Str(record.Data,"status"),"size",new FileInfo(path).Length,"sha256",hash,
            "resumable",J.Bool(record.Data,"resumable"),"sizeVerified",J.Bool(record.Data,"sizeVerified"));
        } else if(mode=="open") {
          using(var response=await network.Open(url,NativeNetwork.Headers(J.Get(config,"headers")),cancellation.Token))
            result=J.Obj("ok",true,"status",(int)response.StatusCode);
        } else {
          var meta=await network.Probe(url,J.Get(config,"headers"),cancellation.Token);
          result=J.Obj("ok",true,"metadata",meta);
        }
      } catch(Exception error) {
        var web=error as WebException;
        result=J.Obj("ok",false,"type",error.GetType().FullName,"webStatus",web==null?"":web.Status.ToString(),
          "message",error.Message,"canceled",cancellation.IsCancellationRequested);
      }
      result["elapsedMs"]=elapsed.ElapsedMilliseconds;
      diagnostics.Export(Path.Combine(root,"diagnostics.jsonl"),"fixture",store.Settings);
    }
    Console.WriteLine(J.Encode(result));
  }
}
