using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // A small, separately scoped LAN API. No desktop RPC forwarding, cookies or file access.
  public sealed class MobileControl : IDisposable {
    readonly Core core;
    readonly string page;
    TcpListener listener;
    CancellationTokenSource stop;
    string token="",host="",scheme="http",fingerprint="";
    X509Certificate2 certificate;
    readonly object pairingGate=new object();
    sealed class Device {public string Id,Name,Token,Scope;public long Until;}
    readonly Dictionary<string,Device> devices=new Dictionary<string,Device>();
    readonly Dictionary<string,Tuple<long,int>> rates=new Dictionary<string,Tuple<long,int>>();
    static X509Certificate2 LoadCertificate(string thumbprint){
      thumbprint=(thumbprint??"").Replace(" ","").ToUpperInvariant();
      if(!Regex.IsMatch(thumbprint,@"^[A-F0-9]{40}$"))throw new ArgumentException("Enter a certificate thumbprint from Current User / Personal");
      using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
        store.Open(OpenFlags.ReadOnly|OpenFlags.OpenExistingOnly);
        var found=store.Certificates.Find(X509FindType.FindByThumbprint,thumbprint,false);
        if(found.Count!=1)throw new InvalidOperationException("Server certificate missing or ambiguous");
        var cert=new X509Certificate2(found[0]);
        if(!cert.HasPrivateKey||DateTime.Now<cert.NotBefore||DateTime.Now>=cert.NotAfter){cert.Dispose();throw new InvalidOperationException("A currently valid certificate with private key is required");}
        var eku=cert.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        if(eku!=null&&!eku.EnhancedKeyUsages.Cast<Oid>().Any(x=>x.Value=="1.3.6.1.5.5.7.3.1")){cert.Dispose();throw new InvalidOperationException("Certificate is not for TLS server authentication");}
        return cert;
      }
    }
    static string Secret(){var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);return Convert.ToBase64String(bytes);}
    static object Row(Device d,bool reveal=false){return J.Obj("id",d.Id,"name",d.Name,"scope",d.Scope,"expiresAt",d.Until,"token",reveal?d.Token:"");}
    void Prune(){long now=J.Now();foreach(string id in devices.Where(x=>x.Value.Until<=now).Select(x=>x.Key).ToArray())devices.Remove(id);}
    Device AddLocked(string name,string scope,long minutes){
      if(listener==null)throw new InvalidOperationException("Start mobile control first");
      if(!new[]{"control","review","read"}.Contains(scope)||minutes<1||minutes>1440)throw new ArgumentException("Invalid scope or expiry");
      name=(name??"").Trim();if(name.Length==0||name.Length>60||name.Any(Char.IsControl))throw new ArgumentException("Enter a device name");
      Prune();if(devices.Count>=8)throw new InvalidOperationException("Maximum 8 paired devices");
      var device=new Device{Id=Guid.NewGuid().ToString("N"),Name=name,Token=Secret(),Scope=scope,Until=J.Now()+minutes*60000L};
      devices.Add(device.Id,device);return device;
    }
    public object AddDevice(object input){lock(pairingGate)return Row(AddLocked(J.Str(input,"name"),J.Str(input,"scope","read"),J.Num(input,"minutes",60)),true);}
    public object Revoke(string id){lock(pairingGate){devices.Remove(id);return Status(true);}}
    Device Authenticate(string value,CancellationToken cancel){
      lock(pairingGate){if(cancel.IsCancellationRequested)return null;Prune();return devices.Values.FirstOrDefault(x=>Equal(value,"Bearer "+x.Token));}
    }
    bool Authorized(Device d,string action,CancellationToken cancel){
      lock(pairingGate){Prune();Device current;return !cancel.IsCancellationRequested&&devices.TryGetValue(d.Id,out current)&&Object.ReferenceEquals(current,d)&&(action=="status"||d.Scope=="control"||(d.Scope=="review"&&action=="collect"));}
    }
    bool RateAllowed(string ip,CancellationToken cancel){
      lock(pairingGate){
        if(cancel.IsCancellationRequested)return false;long now=J.Now();
        foreach(string key in rates.Where(x=>now-x.Value.Item1>=60000).Select(x=>x.Key).ToArray())rates.Remove(key);
        Tuple<long,int> rate;if(!rates.TryGetValue(ip,out rate)){if(rates.Count>=128)return false;rate=Tuple.Create(now,0);}
        if(rate.Item2>=120)return false;rates[ip]=Tuple.Create(rate.Item1,rate.Item2+1);return true;
      }
    }
    readonly SemaphoreSlim clients = new SemaphoreSlim(8, 8);
    public MobileControl(Core app, string root) { core = app; page = Path.Combine(root, "mobile.html"); }
    public static bool Private(IPAddress ip) {
      byte[] b = ip.GetAddressBytes(); return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168));
    }
    public static object[] Addresses() { return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).Where(Private).Distinct().Select(a => (object)a.ToString()).ToArray(); }
    public object Status(bool pairing=false){lock(pairingGate){
      Prune();return J.Obj("running",listener!=null,"url",host.Length>0?scheme+"://"+host+"/":"","token",pairing&&devices.Values.Any(d=>d.Token==token)?token:"","addresses",Addresses(),"tls",certificate!=null,"fingerprint",fingerprint,"devices",devices.Values.Select(d=>Row(d)).ToArray());
    }}
    public object Start(string address, bool testing,string certificateThumbprint="",bool allowHttp=false) {
      IPAddress ip; if (!IPAddress.TryParse(address, out ip) || !(Private(ip) || (testing && IPAddress.IsLoopback(ip)))) throw new Exception("Choose a private IPv4 address on this computer");
      if (!testing && !Addresses().Select(Convert.ToString).Contains(address)) throw new Exception("Address is not assigned to a connected private interface");
      if(String.IsNullOrWhiteSpace(certificateThumbprint)&&!testing&&!allowHttp)throw new InvalidOperationException("Choose a trusted HTTPS certificate or explicitly permit legacy HTTP");
      var cert=String.IsNullOrWhiteSpace(certificateThumbprint)?null:LoadCertificate(certificateThumbprint);
      lock(pairingGate){
      Dispose();
      try{
        certificate=cert;scheme=cert==null?"http":"https";
        if(cert!=null)using(var sha=SHA256.Create())fingerprint=BitConverter.ToString(sha.ComputeHash(cert.RawData)).Replace("-","");
        listener=new TcpListener(ip,0);listener.Start(16);host=ip+":"+((IPEndPoint)listener.LocalEndpoint).Port;
        token=AddLocked("Primary device","control",480).Token;
      }catch{Dispose();throw;}
      stop=new CancellationTokenSource();var server=listener;var cancellation=stop.Token;string boundHost=host,boundScheme=scheme;
      Task.Run(async () => {
        while (!cancellation.IsCancellationRequested) try {
          var client = await server.AcceptTcpClientAsync().ConfigureAwait(false);
          if (!clients.Wait(0)) { client.Close(); continue; }
          X509Certificate2 connectionCert=null;
          lock(pairingGate){
            if(cancellation.IsCancellationRequested){client.Close();clients.Release();continue;}
            if(certificate!=null)connectionCert=new X509Certificate2(certificate);
          }
          Serve(client,cancellation,boundHost,boundScheme,connectionCert);
        } catch { if (cancellation.IsCancellationRequested) break; }
      });
      return Status(true);
      }
    }
    async void Serve(TcpClient client,CancellationToken cancellation,string boundHost,string boundScheme,X509Certificate2 connectionCert) {
      try {
      using (client)
      using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
        deadline.CancelAfter(10000);
        Stream stream=null;
        using (deadline.Token.Register(client.Close)) try {
          if (!Private(((IPEndPoint)client.Client.RemoteEndPoint).Address) && !IPAddress.IsLoopback(((IPEndPoint)client.Client.RemoteEndPoint).Address)) return;
          stream=client.GetStream();
          if(connectionCert!=null){var ssl=new SslStream(stream,false);await ssl.AuthenticateAsServerAsync(connectionCert,false,SslProtocols.Tls12,false).ConfigureAwait(false);stream=ssl;}
          var bytes = new List<byte>(); var one = new byte[1];bool completeHeader=false;
          while (bytes.Count < 8192) {
            if (await stream.ReadAsync(one, 0, 1, deadline.Token).ConfigureAwait(false) == 0) return;
            if(one[0]>126||(one[0]<32&&one[0]!=13&&one[0]!=10&&one[0]!=9))return;
            bytes.Add(one[0]); int n = bytes.Count; if (n >= 4 && bytes[n-4] == 13 && bytes[n-3] == 10 && bytes[n-2] == 13 && bytes[n-1] == 10){completeHeader=true;break;}
          }
          if(!completeHeader){await Reply(stream,431,"application/json","{}").ConfigureAwait(false);return;}
          string[] lines = Encoding.ASCII.GetString(bytes.ToArray()).Split(new [] { "\r\n" }, StringSplitOptions.None);
          string[] first = lines[0].Split(' '); if (first.Length != 3||first[2]!="HTTP/1.1"||!new[]{"GET","POST"}.Contains(first[0])||!new[]{"/","/api/status","/api/command"}.Contains(first[1])){await Reply(stream,400,"application/json","{}").ConfigureAwait(false);return;}
          var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
          foreach (string line in lines.Skip(1).Where(line => line.Length > 0)) { int split = line.IndexOf(':'); if (split <= 0 || !Regex.IsMatch(line.Substring(0,split),@"^[!#$%&'*+.^_`|~0-9A-Za-z-]+$")||headers.ContainsKey(line.Substring(0, split))||headers.Count>=48) return; headers[line.Substring(0, split)] = line.Substring(split+1).Trim(); }
          string value;
          int length=0;
          if(headers.ContainsKey("Transfer-Encoding")||headers.ContainsKey("Expect")||(headers.TryGetValue("Content-Length",out value)&&(!Regex.IsMatch(value,@"^(0|[1-9][0-9]{0,4})$")||!Int32.TryParse(value,out length)||length>16384))){await Reply(stream,400,"application/json","{}").ConfigureAwait(false);return;}
          // Consume bounded request bytes before rejecting Host, Origin or a token.
          // Closing a TCP socket with unread POST data can discard the response.
          byte[] body=new byte[length];int offset=0;
          while(offset<length){int count=await stream.ReadAsync(body,offset,length-offset,deadline.Token).ConfigureAwait(false);if(count==0)return;offset+=count;}
          if(!RateAllowed(((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(),cancellation)){await Reply(stream,429,"application/json","{}").ConfigureAwait(false);return;}
          if(first[0]=="GET"&&length!=0){await Reply(stream,400,"application/json","{}").ConfigureAwait(false);return;}
          if (!headers.TryGetValue("Host", out value) || value != boundHost || headers.ContainsKey("Transfer-Encoding")) { await Reply(stream, 403, "application/json", "{}"); return; }
          if (headers.TryGetValue("Origin", out value) && value != boundScheme + "://" + boundHost) { await Reply(stream, 403, "application/json", "{}"); return; }
          if (first[0] == "GET" && first[1] == "/") { await Reply(stream, 200, "text/html; charset=utf-8", File.ReadAllText(page)); return; }
          Device device=null;if(headers.TryGetValue("Authorization",out value))device=Authenticate(value,cancellation);
          if (device==null) { await Reply(stream, 401, "application/json", "{\"error\":\"Pair with the token shown in Baran\"}"); return; }
          object result;
          if (first[0] == "GET" && first[1] == "/api/status") {
            if(!Authorized(device,"status",cancellation)){await Reply(stream,401,"application/json","{}").ConfigureAwait(false);return;}
            var snapshot=new Dictionary<string,object>(J.Map(core.MobileSnapshot()));
            snapshot["scope"]=device.Scope;snapshot["expiresAt"]=device.Until;result=snapshot;
          }
          else if (first[0] == "POST" && first[1] == "/api/command") {
            if(length<1||!headers.TryGetValue("Content-Type",out value)||!Regex.IsMatch(value,@"^application/json(?:\s*;\s*charset\s*=\s*(?:utf-8|""utf-8""))?\s*$",RegexOptions.IgnoreCase)){await Reply(stream,400,"application/json","{}").ConfigureAwait(false);return;}
            object command=null;
            try{command=J.Decode(new UTF8Encoding(false,true).GetString(body));}catch{}
            if(!(command is Dictionary<string,object>)){await Reply(stream,400,"application/json","{}").ConfigureAwait(false);return;}
            string action = J.Str(command, "action");
            if(new[]{"collect","pause","resume"}.Contains(action)&&!Authorized(device,action,cancellation)){await Reply(stream,403,"application/json","{}").ConfigureAwait(false);return;}
            if (action == "collect") { string url = J.Url(J.Str(command, "url")).AbsoluteUri; core.Inbox.Add(new [] { url }, "Mobile"); result = J.Obj("ok", true); }
            else if (action == "pause") { await core.Pause(J.Str(command, "id")).ConfigureAwait(false); result = J.Obj("ok", true); }
            else if (action == "resume") { core.Resume(J.Str(command, "id")); result = J.Obj("ok", true); }
            else { await Reply(stream, 400, "application/json", "{\"error\":\"Unsupported command\"}"); return; }
          } else { await Reply(stream, 404, "application/json", "{}"); return; }
          await Reply(stream, 200, "application/json; charset=utf-8", J.Encode(result));
        } catch { /* Never write a plaintext error after TLS negotiation fails. */ }
        finally{if(stream!=null)stream.Dispose();}
      }
      } catch { /* A revoked pairing session may close a client during setup. */ } finally { if(connectionCert!=null)connectionCert.Dispose(); clients.Release(); }
    }
    static bool Equal(string left, string right) { int value = left.Length ^ right.Length; for (int i = 0; i < right.Length; i++) value |= (i < left.Length ? left[i] : 0) ^ right[i]; return value == 0; }
    static async Task Reply(Stream stream, int status, string type, string text) {
      byte[] body = Encoding.UTF8.GetBytes(text);
      byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Response\r\nContent-Type: " + type + "\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nContent-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'\r\n\r\n");
      byte[] response=new byte[header.Length+body.Length];Buffer.BlockCopy(header,0,response,0,header.Length);Buffer.BlockCopy(body,0,response,header.Length,body.Length);
      await stream.WriteAsync(response,0,response.Length).ConfigureAwait(false);await stream.FlushAsync().ConfigureAwait(false);
    }
    public void Dispose() { lock(pairingGate){if(stop!=null){stop.Cancel();stop.Dispose();stop=null;}if(listener!=null)listener.Stop();listener=null;devices.Clear();rates.Clear();token="";host="";scheme="http";fingerprint="";if(certificate!=null){certificate.Dispose();certificate=null;}} }
  }
}
