using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Security.Principal;
using Baran;

class ConnectedFixture {
  static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
  static int Main(string[] args) { try { Run(args[0]).GetAwaiter().GetResult(); return 0; } catch (Exception error) { Console.Error.WriteLine(error); return 1; } }
  static async Task Run(string root) {
    foreach (var area in new [] { new System.Drawing.Rectangle(-1920,0,1920,1080), new System.Drawing.Rectangle(1600,-900,1280,900), new System.Drawing.Rectangle(0,0,480,320) }) {
      var bounds=ProgressPlacement.Fit(area); Assert(area.Contains(bounds), "Progress window stays inside the originating display work area");
    }
    Assert(ProgressAccess.Allows("own", "pauseTask", new object[]{"own"}), "Own task controls allowed");
    Assert(!ProgressAccess.Allows("own", "pauseTask", new object[]{"other"}), "Foreign task blocked");
    Assert(!ProgressAccess.Allows("own", "removeTask", new object[]{"own", true}), "Deleting files is not a progress-window command");
    Assert(!ProgressAccess.Allows("own", "updateSettings", new object[]{"own"}), "Global settings blocked");
    Console.WriteLine("PASS progress window: negative/small display placement and scoped task-control policy");
    // The fixture assembly is copied into an isolated directory; test the real bundled artifact explicitly.
    string packageRoot = Environment.GetEnvironmentVariable("BARAN_PACKAGE_TEST_ROOT");
    string package = BrowserInstallation.Package(packageRoot);
    Assert(BrowserInstallation.Arguments(package).StartsWith("-new-tab \"file:///"), "Open the signed local package in Firefox");
    string corruptRoot = Path.Combine(root, "corrupt-package"); Directory.CreateDirectory(Path.Combine(corruptRoot, "extensions"));
    File.WriteAllText(Path.Combine(corruptRoot, "extensions", BrowserInstallation.FileName), "tampered");
    bool corruptRejected = false; try { BrowserInstallation.Package(corruptRoot); } catch { corruptRejected = true; } Assert(corruptRejected, "Reject changed XPI before opening Firefox");
    Console.WriteLine("PASS browser installation: bundled Mozilla-signed XPI digest, local-file launch arguments and tamper rejection");
    var store = new StateStore(root); var vault = new UserSecrets(root); string token = "native-fixture-secret-123";
    vault.Write(token); Assert(vault.Read() == token, "DPAPI round trip");
    Assert(!Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(root, "connected-secrets.bin"))).Contains(token), "Token must be encrypted");
    store.Save(); Assert(!File.ReadAllText(Path.Combine(root, "pulse-state.json")).Contains(token), "No token in state");
    var uri = RealDebrid.Result(J.Obj("download", "https://example.com/file?sig=abc", "filename", "../x.zip", "filesize", 12)); Assert(J.Str(uri, "fileName") == ".._x.zip", "Safe debrid filename");
    bool rejected = false; try { RealDebrid.Result(J.Obj("download", "file:///C:/secret")); } catch { rejected = true; } Assert(rejected, "Reject non HTTP provider output");
    var xml = XDocument.Parse(WakeScheduler.Xml("C:\\Baran & Test\\Baran Download Manager.exe", DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeMilliseconds(), "S-1-5-21-123"));
    XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
    Assert(xml.Descendants(ns + "WakeToRun").Single().Value == "true", "Wake task enabled");
    Assert(xml.Descendants(ns + "Command").Single().Value.Contains("& Test"), "XML path escaping");
    Assert(xml.Descendants(ns + "LogonType").Single().Value == "InteractiveToken", "No stored Windows password");
    Console.WriteLine("PASS connected: DPAPI secret storage, provider output validation and least-privilege wake-task XML");
    string taskName = "Baran-Integration-Test-" + Guid.NewGuid().ToString("N");
    dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")); scheduler.Connect(); dynamic folder = scheduler.GetFolder("\\");
    bool created = false;
    try {
      string sid = WindowsIdentity.GetCurrent().User.Value;
      var taskXml = WakeScheduler.Xml(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Baran Download Manager.exe"), DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeMilliseconds(), sid);
      dynamic registered = folder.RegisterTask(taskName, taskXml, 6, sid, null, 3, null);
      created = true;
      Assert((bool)registered.Definition.Settings.WakeToRun, "Windows accepted WakeToRun");
      Assert((int)registered.Definition.Principal.LogonType == 3, "Interactive user registration");
    } finally { if (created) folder.DeleteTask(taskName, 0); }
    Console.WriteLine("PASS connected: Windows Task Scheduler accepts the wake definition; isolated future test task removed without running it");
    using (var network = new NativeNetwork(store)) {
      store.Settings["vpnInterfaceId"] = "missing-interface";
      rejected = false; try { await network.Probe("http://127.0.0.1:9/blocked"); } catch { rejected = true; } Assert(rejected, "Disconnected VPN must fail closed before opening a request");
      store.Settings["vpnInterfaceId"] = "";
      var github = new TcpListener(IPAddress.Loopback, 0); github.Start();
      string githubUrl = "http://127.0.0.1:" + ((IPEndPoint)github.LocalEndpoint).Port + "/repo";
      int calls = 0;
      var githubServer = Task.Run(async () => {
        foreach (string response in new [] { "", "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}", "HTTP/1.1 403 Forbidden\r\nX-RateLimit-Remaining: 0\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" }) {
          using (var client = await github.AcceptTcpClientAsync()) {
            calls++; var stream = client.GetStream(); var header = new StringBuilder(); byte[] one = new byte[1];
            while (!header.ToString().EndsWith("\r\n\r\n")) { if (await stream.ReadAsync(one, 0, 1) == 0) break; header.Append((char)one[0]); }
            if (response.Length > 0) { byte[] bytes = Encoding.UTF8.GetBytes(response); await stream.WriteAsync(bytes, 0, bytes.Length); }
          }
        }
      });
      try {
        Assert(await network.GithubText(githubUrl, null) == "{}", "Retry dropped GitHub transport");
        bool limited = false; try { await network.GithubText(githubUrl, null); } catch (Exception error) { limited = error.Message.Contains("rate limit"); } Assert(limited, "Explain GitHub rate limit without retry");
        bool missing = false; try { await network.GithubText(githubUrl, null); } catch (Exception error) { missing = error.Message.Contains("not found"); } Assert(missing, "Explain inaccessible repository without retry");
        await githubServer; Assert(calls == 4, "Bounded retries and no HTTP status retries");
      } finally { github.Stop(); }
      Console.WriteLine("PASS upstream: GitHub transport retry, rate-limit guidance and inaccessible repository errors against local HTTP fixtures");
      var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); int port = ((IPEndPoint)listener.LocalEndpoint).Port;
      var handle = Task.Run(async () => {
        using (var client = await listener.AcceptTcpClientAsync()) {
          var stream = client.GetStream(); var buffer = new byte[1]; var header = new StringBuilder();
          while (!header.ToString().EndsWith("\r\n\r\n")) { Assert(await stream.ReadAsync(buffer, 0, 1) == 1, "HTTP request header"); header.Append((char)buffer[0]); }
          Assert(header.ToString().Contains("Authorization: Bearer " + token), "Provider authentication header");
          Assert(header.ToString().StartsWith("POST /unrestrict/link "), "Provider route and verb");
          int length = Int32.Parse(header.ToString().Split(new [] { "\r\n" }, StringSplitOptions.None).First(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)).Split(':')[1]);
          byte[] body = new byte[length]; int offset = 0; while (offset < length) offset += await stream.ReadAsync(body, offset, length-offset);
          Assert(Encoding.UTF8.GetString(body).Contains("link=https%3A%2F%2Fexample.com%2Ffile%3Fsig%3Da%252Bb"), "Form escaping preserves signed link bytes");
          string json = "{\"download\":\"https://example.com/direct\",\"filename\":\"test.zip\",\"filesize\":123}";
          byte[] response = Encoding.UTF8.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + json.Length + "\r\nConnection: close\r\n\r\n" + json); await stream.WriteAsync(response, 0, response.Length);
        }
      });
      var provider = new RealDebrid(vault, network, "http://127.0.0.1:" + port + "/");
      var result = await provider.Request("unrestrict/link", "https://example.com/file?sig=a%2Bb"); Assert(J.Str(result, "url") == "https://example.com/direct", "Provider result mapping"); await handle; listener.Stop();
      Console.WriteLine("PASS connected: Real-Debrid HTTP contract against a local fixture; no live provider account used");
      var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork));
      if (nic == null) throw new Exception("An IPv4 test interface is required");
      IPAddress address = nic.GetIPProperties().UnicastAddresses.First(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Address;
      store.Settings["vpnInterfaceId"] = nic.Id;
      var server = new TcpListener(address, 0); server.Start();
      using (var bound = await network.Vpn.Connect(address.ToString(), ((IPEndPoint)server.LocalEndpoint).Port, CancellationToken.None))
      using (var peer = await server.AcceptTcpClientAsync()) {
        Assert(((IPEndPoint)bound.Client.LocalEndPoint).Address.Equals(address), "Bound socket source address");
        store.Settings["vpnInterfaceId"] = "missing-interface";
        var wait = peer.GetStream().ReadAsync(new byte[1], 0, 1);
        Assert(await Task.WhenAny(wait, Task.Delay(3000)) == wait && await wait == 0, "Interface loss closes existing sockets");
        network.Vpn.Release(bound);
      }
      server.Stop();
      Console.WriteLine("PASS connected: selected IPv4 interface binds a real socket and simulated loss closes it without fallback");
      store.Settings["vpnInterfaceId"]="";
      store.Settings["multiNetworkInterfaces"]=new object[]{nic.Id};
      var httpListener=new TcpListener(address,0);httpListener.Start();
      var listenerJob=Task.Run(async()=>{
        using(var incoming=await httpListener.AcceptTcpClientAsync()){
          var stream=incoming.GetStream();var request=new List<byte>();var one=new byte[1];
          while(request.Count<32768){if(await stream.ReadAsync(one,0,1)==0)throw new IOException("Closed fixture");request.Add(one[0]);int n=request.Count;if(n>=4&&request[n-4]==13&&request[n-3]==10&&request[n-2]==13&&request[n-1]==10)break;}
          byte[] response=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 1\r\nConnection: close\r\n\r\nx");await stream.WriteAsync(response,0,response.Length);
        }
      });
      try {
        using(var timeout=new CancellationTokenSource(10000))
        using(var route=await network.Routes.Enter(timeout.Token)){
          Assert(route.Id==nic.Id,"Selected route only");
          using(var response=await network.Open("http://"+address+":"+((IPEndPoint)httpListener.LocalEndpoint).Port+"/",null,timeout.Token,null,null,false,route.Id)){
            Assert((int)response.StatusCode==200,"HTTP through adapter-bound tunnel");
            var bytes=await NativeNetwork.Read(response.GetResponseStream(),16,timeout.Token);Assert(bytes.Length==1&&bytes[0]=='x',"Bound HTTP response");
          }
        }
        await listenerJob;
      }finally{httpListener.Stop();}
      store.Settings["routeSpeedLimits"]=J.Obj(nic.Id,32768);
      var limitStart=System.Diagnostics.Stopwatch.StartNew();
      using(var firstLease=await network.Routes.Enter(CancellationToken.None))
      using(var secondLease=await network.Routes.Enter(CancellationToken.None)){
        await Task.WhenAll(firstLease.Consume(32768,CancellationToken.None),secondLease.Consume(32768,CancellationToken.None));
      }
      Assert(limitStart.ElapsedMilliseconds>=1800,"Selected adapter cap shared across leases");
      store.Settings["routeSpeedLimits"]=J.Obj();
      store.Settings["multiNetworkInterfaces"]=new object[0];
      var planned=ParallelPlan.Create(20L*1024*1024,2,true);
      Assert(planned.Length>2&&ParallelPlan.Valid(20L*1024*1024,planned,ParallelPlan.MaxBlocks),"Block plan and bounded worker independence");
      Assert(ParallelPlan.Valid(Int64.MaxValue,ParallelPlan.Create(Int64.MaxValue,32,true),ParallelPlan.MaxBlocks),"Overflow-safe large-file plan");
      var active=new Dictionary<object,long>();active[planned[0]]=J.Num(planned[0],"start")+65536;
      object[] revised;var tail=ParallelPlan.SplitTail(planned,active,out revised);
      Assert(tail!=null&&J.Num(tail,"start")>=active[planned[0]]&&ParallelPlan.Valid(20L*1024*1024,revised,ParallelPlan.MaxBlocks),"Split avoids reserved in-flight writes and preserves coverage");
      var overnight=J.Obj("enabled",true,"daysMask",1,"startMinute",22*60,"endMinute",2*60);
      Assert(QueuePolicy.Allows(overnight,new DateTime(2026,12,6,23,0,0)),"Sunday start window");
      Assert(QueuePolicy.Allows(overnight,new DateTime(2026,12,7,1,0,0)),"Overnight window uses prior day");
      Assert(!QueuePolicy.Allows(overnight,new DateTime(2026,12,7,3,0,0)),"Outside overnight window");
      Console.WriteLine("PASS connected: real selected-adapter HTTP, shared speed cap, disjoint split and overnight queue invariants");
    }
    vault.Write(""); Assert(vault.Read() == "", "Token removal");
  }
}
