using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Baran;

class AdvancedFixture {
  static void Assert(bool value, string label) { if (!value) throw new Exception(label); }
  static int Main(string[] args) { try { Run(args[0]).GetAwaiter().GetResult(); return 0; } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
  sealed class Exchange { public string Path, Body, Reply;public bool Bearer;public int Status; public Exchange(string path, string body, string reply,bool bearer=true,int status=200) { Path = path; Body = body; Reply = reply;Bearer=bearer;Status=status; } }
  static async Task Serve(TcpListener listener, string token, params Exchange[] exchanges) {
    foreach (var exchange in exchanges) using (var client = await listener.AcceptTcpClientAsync()) {
      var stream = client.GetStream(); byte[] one = new byte[1]; var text = new StringBuilder();
      while (!text.ToString().EndsWith("\r\n\r\n")) { Assert(text.Length < 16000 && await stream.ReadAsync(one, 0, 1) == 1, "Provider request header"); text.Append((char)one[0]); }
      string header = text.ToString(); Assert(header.StartsWith(exchange.Path), "Provider route: " + exchange.Path);
      Assert(exchange.Bearer?header.Contains("Authorization: Bearer " + token):!header.Contains("Authorization:"), "Provider credential placement");
      int length = 0; var line = header.Split(new [] { "\r\n" }, StringSplitOptions.None).FirstOrDefault(row => row.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)); if (line != null) length = Int32.Parse(line.Split(':')[1]);
      byte[] body = new byte[length]; int offset = 0; while (offset < length) { int n = await stream.ReadAsync(body, offset, length-offset); Assert(n > 0, "Provider body"); offset += n; }
      if (exchange.Body != null) Assert(Encoding.UTF8.GetString(body) == exchange.Body, "Provider form preserves signed URL");
      byte[] bytes = Encoding.UTF8.GetBytes(exchange.Reply); byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 "+exchange.Status+" Fixture\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n"); await stream.WriteAsync(response, 0, response.Length); await stream.WriteAsync(bytes, 0, bytes.Length);
    }
  }
  static async Task CoreMediaVpn(string root,string interfaceId,IPAddress address,TcpListener origin){
    var response=Task.Run(async()=>{using(var peer=await origin.AcceptTcpClientAsync()){
      Assert(((IPEndPoint)peer.Client.RemoteEndPoint).Address.Equals(address),"Core media transfer uses the selected source IPv4");
      var stream=peer.GetStream();var head=new StringBuilder();byte[] one=new byte[1];
      while(!head.ToString().EndsWith("\r\n\r\n")){Assert(head.Length<16384&&await stream.ReadAsync(one,0,1)==1,"Core media request header");head.Append((char)one[0]);}
      Assert(!head.ToString().Contains("Proxy-Authorization"),"Core media proxy credentials never reach the origin");
      byte[] reply=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\nbound-media");await stream.WriteAsync(reply,0,reply.Length);
    }});
    string profile=Path.Combine(root,"core-media-vpn"),output=Path.Combine(profile,"output");Directory.CreateDirectory(output);
    using(var core=new Core(profile,root,value=>{},true)){
      core.Store.Settings["vpnInterfaceId"]=interfaceId;
      string url="http://"+address+":"+((IPEndPoint)origin.LocalEndpoint).Port+"/baran-vpn-proxy-test-core";
      var request=J.Obj("kind","youtube","url",url,"dir",output,"fileName","core-bound.mp4","youtube",J.Obj("selector","22"));
      var added=await core.Invoke("addDownload",new[]{(object)request});var row=core.Find(J.Str(added,"id"));
      Assert(row.Work!=null,"Core scheduler must start supported VPN media instead of silently holding it");
      Assert(await Task.WhenAny(row.Work,Task.Delay(10000))==row.Work,"Core VPN media transfer deadline");await row.Work;
      Assert(J.Str(row.Data,"status")=="completed","Core VPN media completion: "+J.Str(row.Data,"error"));
      Assert(File.ReadAllText(J.Str(row.Data,"filePath"))=="Baran native media fixture","Core publishes exact media fixture bytes");
      Assert(await Task.WhenAny(response,Task.Delay(3000))==response,"Core media origin response deadline");await response;
      core.Store.Settings["vpnInterfaceId"]="";core.Store.Settings["fusionRoutes"]=new object[]{J.Obj("id",interfaceId,"name","Fixture","color","#2563eb","speedLimit",0)};
      bool rejected=false;try{core.Add(request);}catch(InvalidOperationException){rejected=true;}catch(Exception error){rejected=error.Message.Contains("multiple-interface");}
      Assert(rejected&&J.List(J.Get(core.Snapshot(),"tasks")).Length==1,"Fusion media remains refused before task creation");
      core.Store.Settings["fusionRoutes"]=new object[0];await core.Stop();
    }
    Console.WriteLine("PASS advanced: actual Core add/scheduler/media helper completes through VPN-bound proxy; multiple-interface media rejected before queueing");
  }
  static async Task Run(string root) {
    var origins = BrowserRegistration.Origins(new string('a',32), new object[] { "chrome-extension://" + new string('b',32) + "/", "chrome-extension://" + new string('a',32) + "/", "https://untrusted.invalid/" });
    Assert(origins.Length == 2 && origins[1].Contains(new string('b',32)), "Repair preserves valid prior extension origins, removes duplicates and rejects web origins");
    Directory.CreateDirectory(root); var store = new StateStore(root);
    var server = new TcpListener(IPAddress.Loopback, 0); server.Start(); string endpoint = "http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port + "/";
    string token = "private-fixture-token", source = "https://example.com/a?sig=a%2Bb";
    var routes = DebridProviders.Ids.ToDictionary(id => id, id => endpoint);
    using (var network = new NativeNetwork(store)) try {
      var hub = new DebridProviders(root, network, routes);
      foreach (string id in DebridProviders.Ids) hub.Save(id, token);
      var work = Serve(server, token,
        new Exchange("POST /link/unlock ", "link=" + Uri.EscapeDataString(source), "{\"status\":\"success\",\"data\":{\"delayed\":42}}"),
        new Exchange("POST /link/delayed ", "id=42", "{\"status\":\"success\",\"data\":{\"status\":2,\"link\":\"https://cdn.example/a.zip\"}}"),
        new Exchange("POST /transfer/directdl ", "src=" + Uri.EscapeDataString(source), "{\"status\":\"success\",\"content\":[{\"link\":\"https://cdn.example/b.zip\",\"path\":\"folder/b.zip\",\"size\":99},{\"link\":\"https://cdn.example/c.zip\",\"path\":\"c.zip\",\"size\":100}]}"),
        new Exchange("POST /webdl/createwebdownload ", "link=" + Uri.EscapeDataString(source), "{\"success\":true,\"data\":{\"webdownload_id\":7}}"),
        new Exchange("GET /webdl/mylist?id=7 ", null, "{\"success\":true,\"data\":[{\"id\":7,\"download_finished\":false}]}"),
        new Exchange("GET /webdl/mylist?id=7 ", null, "{\"success\":true,\"data\":{\"id\":7,\"download_finished\":true,\"files\":[{\"id\":2,\"short_name\":\"d.zip\",\"size\":101}]}}"),
        new Exchange("GET /webdl/requestdl?token=" + token + "&web_id=7&file_id=2&redirect=false ", null, "{\"success\":true,\"data\":\"https://cdn.example/d.zip\"}")
      );
      Assert(J.Bool(await hub.Resolve("alldebrid", source), "pending"), "AllDebrid delayed status");
      hub = new DebridProviders(root, network, routes); Assert(J.Get(hub.Status().First(item => J.Str(item, "id") == "alldebrid"), "pending") != null, "Delayed job survives restart");
      Assert(J.List(J.Get(await hub.Resolve("alldebrid", "", true), "links")).Length == 1, "AllDebrid delayed ready");
      var files = J.List(J.Get(await hub.Resolve("premiumize", source), "links")); Assert(files.Length == 2 && J.Str(files[0], "fileName") == "b.zip", "Premiumize all files and safe names");
      Assert(J.Bool(await hub.Resolve("torbox", source), "pending"), "TorBox pending");
      hub = new DebridProviders(root, network, routes);
      Assert(J.List(J.Get(await hub.Resolve("torbox", "", true), "links")).Length == 1, "TorBox polls existing job without creating another");
      await work;
      string magnet="magnet:?xt=urn:btih:"+new string('a',40);
      var cloudWork=Serve(server,token,
        new Exchange("POST /torrents/addMagnet ","magnet="+Uri.EscapeDataString(magnet),"{\"id\":\"cloud-fixture\"}"),
        new Exchange("GET /torrents/info/cloud-fixture ",null,"{\"status\":\"waiting_files_selection\",\"files\":[{\"id\":1,\"path\":\"/legal.zip\",\"bytes\":100,\"selected\":0}]}"),
        new Exchange("GET /torrents/info/cloud-fixture ",null,"{\"status\":\"waiting_files_selection\",\"files\":[{\"id\":1,\"path\":\"/legal.zip\",\"bytes\":100,\"selected\":0}]}"),
        new Exchange("POST /torrents/selectFiles/cloud-fixture ","files=1",""),
        new Exchange("GET /torrents/info/cloud-fixture ",null,"{\"status\":\"downloaded\",\"links\":[\"https://example.com/cloud.zip\"]}"),
        new Exchange("POST /unrestrict/link ",null,"{\"download\":\"https://cdn.example/cloud.zip\",\"filename\":\"cloud.zip\",\"filesize\":100}")
      );
      Assert(J.Str(await hub.Cloud("start",J.Obj("magnet",magnet,"confirm",true)),"id")=="cloud-fixture","Cloud job created");
      hub=new DebridProviders(root,network,routes);
      Assert(J.List(J.Get(await hub.Cloud("inspect",J.Obj()),"files")).Length==1,"Cloud job recovered");
      await hub.Cloud("select",J.Obj("ids",new object[]{1},"confirm",true));
      Assert(J.Num(await hub.Cloud("collect",J.Obj("confirm",true),links=>{Assert(J.Str(links[0],"fileName")=="cloud.zip","Cloud link resolved");return links.Length;}),"added")==1,"Cloud links collected");
      await cloudWork;
      var megaWork=Serve(server,token,
        new Exchange("GET /?action=getUserHistory&token="+token+"&limit=1 ",null,"{\"response_code\":\"ok\",\"history\":[{\"private\":\"not-returned\"}]}",false),
        new Exchange("POST /?action=getLink&token="+token+" ","link="+Uri.EscapeDataString(source),"{\"response_code\":\"ok\",\"debridLink\":\"https://cdn.example/mega.zip\"}",false),
        new Exchange("POST /?action=getLink&token="+token+" ","link="+Uri.EscapeDataString(source),"{\"response_code\":\"bad_token\",\"response_text\":\"private-fixture-token\"}",false));
      Assert(!J.Encode(await hub.Account("mega-debrid")).Contains("not-returned"),"Mega account check does not expose history");
      Assert(J.Str(J.List(J.Get(await hub.Resolve("mega-debrid",source),"links"))[0],"fileName")=="mega.zip","Mega direct-link contract");
      bool megaError=false;try{await hub.Resolve("mega-debrid",source);}catch(Exception error){megaError=!error.Message.Contains(token)&&error.Message.Contains("bad_token");}Assert(megaError,"Mega errors do not echo private provider text");await megaWork;
      string oauthRoot=Path.Combine(root,"device-oauth");Directory.CreateDirectory(oauthRoot);var oauthToken=new UserSecrets(oauthRoot);long clock=1000000;
      var device=new RealDebridDevice(oauthRoot,network,oauthToken,endpoint,()=>clock);
      string grant=Uri.EscapeDataString("http://oauth.net/grant_type/device/1.0");
      var oauthWork=Serve(server,token,
        new Exchange("GET /device/code?client_id="+RealDebridDevice.PublicClientId+"&new_credentials=yes ",null,"{\"device_code\":\"private-device-code\",\"user_code\":\"ABCD12\",\"verification_url\":\"https://real-debrid.com/device\",\"expires_in\":1800,\"interval\":5}",false),
        new Exchange("GET /device/credentials?client_id="+RealDebridDevice.PublicClientId+"&code=private-device-code ",null,"{\"error\":\"authorization_pending\"}",false,403),
        new Exchange("GET /device/credentials?client_id="+RealDebridDevice.PublicClientId+"&code=private-device-code ",null,"{\"client_id\":\"bound-client\",\"client_secret\":\"private-client-secret\"}",false),
        new Exchange("POST /token ","client_id=bound-client&client_secret=private-client-secret&code=private-device-code&grant_type="+grant,"{\"access_token\":\"private-access-one\",\"refresh_token\":\"private-refresh-one\",\"expires_in\":120,\"token_type\":\"Bearer\"}",false),
        new Exchange("POST /token ","client_id=bound-client&client_secret=private-client-secret&code=private-refresh-one&grant_type="+grant,"{\"access_token\":\"private-access-two\",\"refresh_token\":\"private-refresh-two\",\"expires_in\":120,\"token_type\":\"Bearer\"}",false));
      var begin=await device.Command("begin");Assert(J.Str(begin,"userCode")=="ABCD12"&&!J.Encode(begin).Contains("private-device-code"),"Device code is private; user code displayed");
      Assert(J.Str(await device.Command("poll"),"state")=="waiting","Polling is rate limited before any request");clock+=5000;
      Assert(J.Str(await device.Command("poll"),"state")=="waiting","Pending device authorization");clock+=5000;
      Assert(J.Str(await device.Command("poll"),"state")=="connected"&&oauthToken.Read()=="private-access-one","Device authorization stores access token");
      Assert(!File.ReadAllText(Path.Combine(oauthRoot,"real-debrid-oauth.bin")).Contains("private-refresh-one"),"Refresh credentials use DPAPI");
      clock+=61000;await device.EnsureFresh();Assert(oauthToken.Read()=="private-access-two","Device refresh rotates token");await oauthWork;
      device=new RealDebridDevice(oauthRoot,network,oauthToken,endpoint,()=>clock);await device.EnsureFresh();
      Assert(J.Str(await device.Command("status"),"state")=="connected","Device authorization survives restart");device.Forget();
      Assert(!File.Exists(Path.Combine(oauthRoot,"real-debrid-oauth.bin")),"Forget deletes local refresh credentials");
      Console.WriteLine("PASS advanced: official Mega-Debrid token contract, bounded Real-Debrid device approval and DPAPI token refresh");
      Assert(!J.Encode(hub.Status()).Contains(token) && !File.ReadAllText(Path.Combine(root, "debrid-jobs.json")).Contains(token), "No token in status/jobs");
      bool rejected = false; try { DebridProviders.Link("https://cdn.example/?key=" + token, "a", 1, token); } catch { rejected = true; } Assert(rejected, "Reject provider credential in returned URL");
      foreach (string id in DebridProviders.Ids) { hub.Save(id, ""); Assert(!J.Bool(hub.Status().First(item => J.Str(item, "id") == id), "configured"), "Independent credential removal"); }
      Console.WriteLine("PASS advanced: AllDebrid delayed restart, Premiumize multi-file, TorBox persistent jobs, bearer contracts and secret redaction");
      var nic = NetworkInterface.GetAllNetworkInterfaces().First(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.AddressFamily == AddressFamily.InterNetwork));
      var address = nic.GetIPProperties().UnicastAddresses.First(a => a.Address.AddressFamily == AddressFamily.InterNetwork).Address;
      store.Settings["vpnInterfaceId"] = nic.Id;
      var origin = new TcpListener(address, 0); origin.Start();
      var responseWork = Task.Run(async () => { using (var peer = await origin.AcceptTcpClientAsync()) {
        Assert(((IPEndPoint)peer.Client.RemoteEndPoint).Address.Equals(address), "Media source uses selected interface address");
        var stream = peer.GetStream(); var head = new StringBuilder(); var one = new byte[1];
        while (!head.ToString().EndsWith("\r\n\r\n")) { Assert(await stream.ReadAsync(one, 0, 1) == 1, "Media header"); head.Append((char)one[0]); }
        Assert(!head.ToString().Contains("Proxy-Authorization"), "Local proxy credentials stripped before origin");
        byte[] reply = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 11\r\nConnection: close\r\n\r\nbound-media"); await stream.WriteAsync(reply, 0, reply.Length);
      } });
      try {
        var media = new Media(store, network, root);
        await media.Probe("http://" + address + ":" + ((IPEndPoint)origin.LocalEndpoint).Port + "/baran-vpn-proxy-test"); await responseWork;
        await CoreMediaVpn(root,nic.Id,address,origin);
        var running = media.Run(media.Binary("yt-dlp"), new [] { "--vpn-wait-fixture" }, 15000, System.Threading.CancellationToken.None);
        await Task.Delay(300); store.Settings["vpnInterfaceId"] = "missing-interface";
        var started = DateTime.UtcNow; bool stopped = false; try { await running; } catch (OperationCanceledException) { stopped = true; }
        Assert(stopped && (DateTime.UtcNow-started).TotalSeconds < 3, "Interface loss stops media child promptly");
        Console.WriteLine("PASS advanced: media process uses authenticated bound proxy, source-IP verification and child cancellation on interface loss");
      } finally { origin.Stop(); store.Settings["vpnInterfaceId"] = ""; }
      store.Settings["ffmpegPath"]=Path.Combine(root,"bin","yt-dlp.exe");
      string helperOutput=Path.Combine(root,"helper-output");Directory.CreateDirectory(helperOutput);
      var mediaRecord=new DownloadRecord(J.Obj("id",Guid.NewGuid().ToString("N"),"dir",helperOutput,"fileName","subtitles.mp4","url","https://www.youtube.com/watch?v=fixture","youtube",J.Obj("selector","22","subtitles",true,"subtitleLanguages","fa,en","embedChapters",true)));
      bool postprocess=false;
      await new Media(store,network,root).Download(mediaRecord,System.Threading.CancellationToken.None,(task,patch)=>{lock(task.Data){foreach(var pair in patch)task.Data[pair.Key]=pair.Value;if(J.Str(patch,"status")=="verifying")postprocess=true;}});
      Assert(J.Str(mediaRecord.Data,"status")=="completed"&&postprocess,"Subtitle/chapter helper passes through postprocessing before completion");
      Assert(File.Exists(Path.Combine(helperOutput,"subtitles.fa.vtt")),"Helper subtitle sidecar is published with media");
      Assert(!Directory.GetDirectories(helperOutput,".baran-media-*").Any(),"Successful media task removes only its empty staging folder");
      Console.WriteLine("PASS advanced: yt-dlp literal subtitle/chapter arguments and task-owned sidecar publication (local helper fixture)");
    } finally { server.Stop(); }
    string stage = Path.Combine(root, "stage"); Directory.CreateDirectory(stage); string archive = Path.Combine(root, "tools.zip");
    using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create)) using (var writer = new StreamWriter(zip.CreateEntry("../../ffmpeg.exe").Open())) writer.Write("MZ-fixture");
    ToolInstaller.Extract(archive, stage, new [] { "ffmpeg.exe" }); Assert(File.Exists(Path.Combine(stage, "ffmpeg.exe")) && !File.Exists(Path.Combine(root, "ffmpeg.exe")), "Extract fixed destination only");
    string digest; using (var sha = SHA256.Create()) digest = "sha256:" + BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(archive))).Replace("-", "").ToLowerInvariant();
    ToolInstaller.Verify(archive, digest); bool bad = false; try { ToolInstaller.Verify(archive, "sha256:" + new string('0', 64)); } catch { bad = true; } Assert(bad, "Reject checksum mismatch");
    bad = false; try { ToolInstaller.Verify(archive, ""); } catch { bad = true; } Assert(bad, "Reject missing digest");
    using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update)) zip.CreateEntry("other/ffmpeg.exe");
    bad = false; try { ToolInstaller.Extract(archive, stage, new [] { "ffmpeg.exe" }); } catch { bad = true; } Assert(bad, "Reject duplicate executable entries");
    Console.WriteLine("PASS advanced: digest verification and constrained ZIP extraction, missing/duplicate entry rejection");
    string managedRoot=Path.Combine(root,"managed-test"),managedOne=Path.Combine(root,"managed-one"),managedTwo=Path.Combine(root,"managed-two");
    var managedState=new StateStore(managedRoot);string managed=Path.Combine(managedRoot,"bin");
    Directory.CreateDirectory(managedOne);Directory.CreateDirectory(managedTwo);
    File.WriteAllText(Path.Combine(managedOne,"yt-dlp.exe"),"MZ-old");File.WriteAllText(Path.Combine(managedTwo,"yt-dlp.exe"),"MZ-new");
    ToolInstaller.Publish(managedOne,managed,"yt-dlp",J.Obj("version","1"));
    ToolInstaller.Publish(managedTwo,managed,"yt-dlp",J.Obj("version","2"));
    Assert(File.ReadAllText(ToolInstaller.ActiveBinary(managedState,"yt-dlp"))=="MZ-new","New managed generation");
    await ToolInstaller.Rollback("yt-dlp",managedState);
    Assert(File.ReadAllText(ToolInstaller.ActiveBinary(managedState,"yt-dlp"))=="MZ-old","Previous managed generation restored");
    string activePath=ToolInstaller.ActiveBinary(managedState,"yt-dlp");File.WriteAllText(activePath,"MZ-bad");
    bool changedTool=false;try{ToolInstaller.ActiveBinary(managedState,"yt-dlp");}catch{changedTool=true;}Assert(changedTool,"Reject managed executable modified after installation");
    await ToolInstaller.Rollback("yt-dlp",managedState);Assert(File.ReadAllText(ToolInstaller.ActiveBinary(managedState,"yt-dlp"))=="MZ-new","Rollback recovers from a damaged active executable");File.WriteAllText(activePath,"MZ-old");
    ToolInstaller.Publish(managedTwo,managed,"yt-dlp",J.Obj("version","3"));
    string unknown=Path.Combine(managed,"tool-gen-yt-dlp-"+new string('f',32));Directory.CreateDirectory(unknown);File.WriteAllText(Path.Combine(unknown,"keep.txt"),"unowned");
    Assert(ToolInstaller.Cleanup(managed,"yt-dlp")==1&&File.Exists(Path.Combine(unknown,"keep.txt")),"Cleanup retains active, rollback and unknown generations");
    Assert(J.Str(ToolTrust.Inspect(Path.Combine(root,"bin","yt-dlp.exe"),false),"status")=="unsigned-sha256","Unsigned helper trust is explicit");
    bool requiresSignature=false;try{ToolTrust.Inspect(Path.Combine(root,"bin","yt-dlp.exe"),true);}catch(CryptographicException){requiresSignature=true;}Assert(requiresSignature,"Required publisher signature rejects an unsigned helper");
    Assert(Media.SubtitleLanguages("en,fa,en")=="en,fa","Literal subtitle selection");
    bool invalidLanguage=false;try{Media.SubtitleLanguages("all.*");}catch(ArgumentException){invalidLanguage=true;}Assert(invalidLanguage,"Reject subtitle regex");
    Assert(Torrents.FileIndices(new object[]{2,0,2}).SequenceEqual(new[]{0,2}),"Unique torrent file indices");
    bool invalidIndex=false;try{Torrents.FileIndices(new object[]{-1});}catch(ArgumentException){invalidIndex=true;}Assert(invalidIndex,"Reject negative torrent index");
    Console.WriteLine("PASS advanced: atomic managed tool generations and rollback, literal subtitles, validated torrent selection");
    string outputRoot=Path.Combine(root,"media-output");Directory.CreateDirectory(outputRoot);
    string mediaStage=MediaOutput.Prepare(J.Obj("id",new string('a',32),"dir",outputRoot));
    File.WriteAllText(Path.Combine(outputRoot,"clip.mp4"),"existing user file");File.WriteAllText(Path.Combine(mediaStage,"clip.mp4"),"new media");File.WriteAllText(Path.Combine(mediaStage,"clip.fa.vtt"),"WEBVTT");
    string publishedMedia=MediaOutput.Publish(mediaStage,Path.Combine(mediaStage,"clip.mp4"),outputRoot);
    Assert(Path.GetFileName(publishedMedia)=="clip (1).mp4"&&File.ReadAllText(Path.Combine(outputRoot,"clip.mp4"))=="existing user file","Media publication preserves occupied filename");
    Assert(File.Exists(Path.Combine(outputRoot,"clip (1).fa.vtt")),"Subtitle follows unique media basename");
    string secondStage=MediaOutput.Prepare(J.Obj("id",new string('b',32),"dir",outputRoot));
    bool outside=false;try{MediaOutput.Publish(secondStage,Path.Combine(outputRoot,"clip.mp4"),outputRoot);}catch(InvalidDataException){outside=true;}Assert(outside,"Media output must belong to task staging");
    string galleryRoot=Path.Combine(root,"gallery-monitor");Directory.CreateDirectory(galleryRoot);long galleryClock=1000000;int discovered=0,inspections=0;bool galleryAllowed=true;
    Func<string,System.Threading.CancellationToken,Task<Dictionary<string,object>[]>> inspectGallery=(url,cancel)=>{inspections++;return Task.FromResult(new[]{J.Obj("url","https://i.imgur.com/new.jpg?rotating=1","fileName","new.jpg","galleryKey",new string('b',64))});};
    Func<Dictionary<string,object>[],int> collectGallery=rows=>{discovered+=rows.Length;return rows.Length;};
    var monitor=new GalleryMonitor(galleryRoot,inspectGallery,collectGallery,()=>galleryAllowed,()=>galleryClock);
    var subscription=J.List(monitor.Add(J.Obj("url","https://imgur.com/a/fixture","seen",new object[]{new string('a',64)}),J.Obj("confirm",true,"intervalMinutes",15)))[0];string watchId=J.Str(subscription,"id");
    galleryClock+=61000;await monitor.Command("check",J.Obj("id",watchId));Assert(discovered==1&&inspections==1,"New gallery items reach review inbox once");await monitor.Stop();
    Assert(!File.ReadAllText(Path.Combine(galleryRoot,"gallery-watches.json")).Contains("imgur.com"),"Gallery subscription URL is protected at rest");
    monitor=new GalleryMonitor(galleryRoot,inspectGallery,collectGallery,()=>galleryAllowed,()=>galleryClock);galleryClock+=61000;
    await monitor.Command("check",J.Obj("id",watchId));Assert(discovered==1&&inspections==2,"Gallery identity dedup survives restart and repeated checks");
    galleryAllowed=false;galleryClock+=61000;bool routeHeld=false;try{await monitor.Command("check",J.Obj("id",watchId));}catch(InvalidOperationException){routeHeld=true;}Assert(routeHeld&&inspections==2,"Unsupported route holds gallery helper before requests");
    await monitor.Command("remove",J.Obj("id",watchId));Assert(monitor.Status().Length==0,"Removing subscription does not delete downloaded media");await monitor.Stop();
    Console.WriteLine("PASS advanced: task-owned media publication and subtitle collision handling, encrypted gallery monitoring and restart dedup");
    string revision=new string('a',40);
    var tree=J.Obj("tree",new object[]{J.Obj("type","blob","mode","100644","path","dir/data.txt","size",1),J.Obj("type","blob","mode","120000","path","link","size",2)});
    Assert(RepositoryFiles.Parse("github","owner/repo",revision,tree).Length==1,"Immutable public repo excludes symlinks");
    foreach(string path in new[]{"../bad","C:/bad","a/../b","a\\b","NUL.txt","a:stream","a/COM¹","a/","a//b"})Assert(!RepositoryFiles.SafeRelative(path),"Unsafe path rejected: "+path);
    var hf=RepositoryFiles.Parse("huggingface","owner/model",revision,new object[]{J.Obj("type","file","path","weights.bin","size",100,"lfs",J.Obj("oid",new string('b',64)))});
    Assert(J.Str(hf[0],"sha256")==new string('b',64),"LFS content digest");
    var update=J.Obj("tag_name","v9.0.0","assets",new object[]{J.Obj("name","Baran-Download-Manager-Native-Setup-9.0.0-x64.exe","browser_download_url","https://github.com/mehdiporbaba/Baran-Download-Manager/releases/download/v9.0.0/Baran-Download-Manager-Native-Setup-9.0.0-x64.exe","digest","sha256:"+new string('c',64),"size",1024)});
    Assert(J.Bool(AppUpdate.Parse(update,"2.1.4"),"available"),"New stable official asset");
    Assert(!J.Bool(AppUpdate.Parse(update,"9.0.0"),"available"),"Never downgrade");
    // Deterministic parser corpus, with bounded iteration count and no network.
    var random=new Random(54321);
    for(int n=0;n<1000;n++){string path="a"+random.Next()+"/../"+random.Next();Assert(!RepositoryFiles.SafeRelative(path),"Traversal corpus rejected");}
    Console.WriteLine("PASS advanced: repository manifest limits, update policy, cloud job and deterministic traversal corpus");
  }
}
