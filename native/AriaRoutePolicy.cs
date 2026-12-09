using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Baran {
  public sealed class AriaRouteAdapter {
    public readonly string Id,Source;
    public readonly uint Index;
    public readonly ulong Luid;
    readonly string[] dns;
    public string[] Dns {get{return (string[])dns.Clone();}}
    public AriaRouteAdapter(string id,string source,uint index,ulong luid,IEnumerable<string> servers){
      if(String.IsNullOrEmpty(id)||id.Length>128||id.Any(c=>c<32)||index==0||luid==0)throw new InvalidDataException("Invalid selected torrent adapter identity");
      Id=id;Source=AriaRoutePolicy.IPv4(source);Index=index;Luid=luid;
      dns=(servers??Enumerable.Empty<string>()).Select(AriaRoutePolicy.IPv4).ToArray();
      if(dns.Length<1||dns.Length>3||dns.Distinct(StringComparer.Ordinal).Count()!=dns.Length)throw new InvalidDataException("Selected torrent adapter needs one to three distinct IPv4 DNS servers");
    }
  }
  public sealed class AriaRouteBundle : IDisposable {
    public readonly string Executable,ManifestHash;
    readonly FileStream binary,manifest;
    internal AriaRouteBundle(string executable,string hash,FileStream input,FileStream metadata){Executable=executable;ManifestHash=hash;binary=input;manifest=metadata;}
    public void Dispose(){binary.Dispose();manifest.Dispose();}
  }
  // The protocol is implemented by the pinned aria2 overlay. Stock aria2 is
  // never treated as route-confined merely because options were supplied.
  public sealed class AriaRoutePolicy : IDisposable {
    public const string Protocol="BARAN-ARIA2-IPV4-V1";
    public const string EnvironmentKey="BARAN_ARIA2_ROUTES_FILE";
#if BARAN_ARIA2_ROUTE
    public const string PinnedManifestSha256=AriaRouteBuildPin.ManifestSha256;
    public const string PinnedSourceCommit=AriaRouteBuildPin.SourceCommit;
    public const string PinnedPatchSha256=AriaRouteBuildPin.PatchSha256;
#else
    public const string PinnedManifestSha256="",PinnedSourceCommit="",PinnedPatchSha256="";
#endif
    static readonly string[] Capabilities={"ipv4-peer-tcp-multiroute","ipv4-bound-dns","ipv4-primary-udp-listen","no-ipv6-fallback","loopback-rpc"};
    readonly string[] ids;
    readonly string text;
    readonly FileStream policyLock;
    readonly AriaRouteBundle bundle;
    int disposed;
    public readonly string FilePath;
    public string Executable {get{return bundle.Executable;}}
    public int Count {get{return ids.Length;}}
    [DllImport("iphlpapi.dll",ExactSpelling=true)]static extern uint ConvertInterfaceIndexToLuid(uint index,out ulong luid);
    public static bool PinsConfigured {get{return Hex(PinnedManifestSha256,64)&&Hex(PinnedSourceCommit,40)&&Hex(PinnedPatchSha256,64);}}
    static bool Hex(string value,int length){return value!=null&&value.Length==length&&Regex.IsMatch(value,"^[a-f0-9]{"+length+"}$");}
    public static bool Required(object settings){return J.Str(settings,"vpnInterfaceId").Length>0||J.List(J.Get(settings,"fusionRoutes")).Length>0;}
    public static void RequirePinned(object settings){if(Required(settings)&&!PinsConfigured)throw new InvalidOperationException("Selected-interface torrents require the verified Baran aria2 transport build; the stock engine remains blocked.");}
    public static string IPv4(string value){
      IPAddress address;
      if(value==null||!Regex.IsMatch(value,@"^(0|[1-9][0-9]{0,2})(\.(0|[1-9][0-9]{0,2})){3}$")||!IPAddress.TryParse(value,out address)||address.AddressFamily!=AddressFamily.InterNetwork||address.ToString()!=value)throw new InvalidDataException("Expected a canonical numeric IPv4 address");
      byte[] bytes=address.GetAddressBytes();if(bytes[0]==0||bytes[0]==127||bytes[0]>=224||address.Equals(IPAddress.Any)||address.Equals(IPAddress.Broadcast))throw new InvalidDataException("Unspecified, loopback and multicast torrent routes are forbidden");
      return value;
    }
    static string[] SelectedIds(object settings){
      string vpn=J.Str(settings,"vpnInterfaceId");var profiles=J.List(J.Get(settings,"fusionRoutes"));
      if(vpn.Length>0&&profiles.Length>0)throw new InvalidOperationException("Exclusive VPN and multiple torrent routes cannot be combined");
      var selected=vpn.Length>0?new[]{vpn}:profiles.Select(row=>J.Str(row,"id")).ToArray();
      if(selected.Length>8||selected.Any(id=>id.Length==0||id.Length>128||id.Any(c=>c<32))||selected.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=selected.Length)throw new InvalidDataException("Invalid selected torrent interfaces");
      return selected;
    }
    static bool SupportedAddress(IPAddress address){try{return address.AddressFamily==AddressFamily.InterNetwork&&IPv4(address.ToString()).Length>0;}catch(InvalidDataException){return false;}}
    public static AriaRouteAdapter[] Capture(object settings){
      string[] selected=SelectedIds(settings);if(selected.Length==0)return new AriaRouteAdapter[0];
      var all=NetworkInterface.GetAllNetworkInterfaces();var routes=new List<AriaRouteAdapter>();
      foreach(string id in selected){
        var nic=all.FirstOrDefault(n=>n.Id.Equals(id,StringComparison.OrdinalIgnoreCase));
        if(nic==null||nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)throw new IOException("A selected torrent interface is disconnected; fallback is blocked");
        var properties=nic.GetIPProperties();var source=properties.UnicastAddresses.Select(a=>a.Address).FirstOrDefault(SupportedAddress);
        var ipv4=properties.GetIPv4Properties();ulong luid;
        if(source==null||ipv4==null||ipv4.Index<=0||ConvertInterfaceIndexToLuid((uint)ipv4.Index,out luid)!=0||luid==0)throw new IOException("Selected torrent interface has no stable IPv4 identity");
        var servers=properties.DnsAddresses.Where(SupportedAddress).Select(a=>a.ToString()).Distinct(StringComparer.Ordinal).Take(3).ToArray();
        routes.Add(new AriaRouteAdapter(nic.Id,source.ToString(),(uint)ipv4.Index,luid,servers));
      }
      Serialize(routes);return routes.ToArray();
    }
    public static string Serialize(IEnumerable<AriaRouteAdapter> input){
      var routes=(input??Enumerable.Empty<AriaRouteAdapter>()).ToArray();
      if(routes.Length<1||routes.Length>8||routes.Any(r=>r==null)||routes.Select(r=>r.Source).Distinct(StringComparer.Ordinal).Count()!=routes.Length||routes.Select(r=>r.Index).Distinct().Count()!=routes.Length||routes.Select(r=>r.Luid).Distinct().Count()!=routes.Length||routes.Select(r=>r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=routes.Length)throw new InvalidDataException("Expected one to eight distinct selected torrent interfaces");
      string result=Protocol+"\n"+String.Join("\n",routes.Select(r=>r.Source+"|"+r.Index.ToString(CultureInfo.InvariantCulture)+"|"+r.Luid.ToString("x16",CultureInfo.InvariantCulture)+"|"+String.Join(",",r.Dns)))+"\n";
      if(result.Length>4096||result.Any(c=>c>127))throw new InvalidDataException("Torrent route policy exceeds its protocol bounds");return result;
    }
    static void Ordinary(string path){
      if(!Path.IsPathRooted(path)||path.StartsWith(@"\\",StringComparison.Ordinal))throw new InvalidDataException("Torrent transport files require an absolute local path");
      for(string current=Path.GetFullPath(path);!String.IsNullOrEmpty(current);current=Path.GetDirectoryName(current)){
        if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Torrent transport cannot use reparse points");
        if(current==Path.GetPathRoot(current))break;
      }
    }
    static string Hash(Stream stream){using(var sha=SHA256.Create()){stream.Position=0;string hash=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();stream.Position=0;return hash;}}
    public static AriaRouteBundle VerifyBundle(string applicationRoot,string manifestPin,string sourcePin,string patchPin){
      if(!Hex(manifestPin,64)||!Hex(sourcePin,40)||!Hex(patchPin,64))throw new InvalidDataException("The selected-interface torrent engine has no verified build pin");
      string root=Path.Combine(Path.GetFullPath(applicationRoot),"bin","aria2-baran"),path=Path.Combine(root,"manifest.json"),executable=Path.Combine(root,"aria2c.exe");
      Ordinary(path);Ordinary(executable);FileStream manifest=null,binary=null;
      try{
        manifest=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(manifest.Length<1||manifest.Length>16384||Hash(manifest)!=manifestPin)throw new InvalidDataException("Torrent transport manifest differs from its compiled build pin");
        byte[] bytes=new byte[(int)manifest.Length];int offset=0;while(offset<bytes.Length){int n=manifest.Read(bytes,offset,bytes.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
        var doc=J.Map(J.Decode(new UTF8Encoding(false,true).GetString(bytes)));
        string[] fields={"format","schema","protocol","upstreamVersion","upstreamCommit","patchSha256","fileName","size","sha256","capabilities"};
        var capabilities=J.List(J.Get(doc,"capabilities")).Select(Convert.ToString).ToArray();object size=J.Get(doc,"size");
        if(doc.Count!=fields.Length||doc.Keys.Any(k=>!fields.Contains(k))||!(J.Get(doc,"schema") is int)||J.Num(doc,"schema")!=1||J.Str(doc,"format")!="baran-aria2-route"||J.Str(doc,"protocol")!=Protocol||J.Str(doc,"upstreamVersion")!="1.37.0"||J.Str(doc,"upstreamCommit")!=sourcePin||J.Str(doc,"patchSha256")!=patchPin||J.Str(doc,"fileName")!="aria2c.exe"||!(size is int||size is long)||J.Num(doc,"size")<1||J.Num(doc,"size")>64L*1024*1024||!Hex(J.Str(doc,"sha256"),64)||capabilities.Length!=Capabilities.Length||!Capabilities.All(c=>capabilities.Count(value=>value==c)==1))throw new InvalidDataException("Torrent transport manifest does not describe the required verified overlay");
        binary=new FileStream(executable,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(binary.Length!=J.Num(doc,"size")||Hash(binary)!=J.Str(doc,"sha256"))throw new InvalidDataException("Torrent transport binary differs from its pinned manifest");
        var result=new AriaRouteBundle(executable,manifestPin,binary,manifest);binary=null;manifest=null;return result;
      }finally{if(binary!=null)binary.Dispose();if(manifest!=null)manifest.Dispose();}
    }
    public static void Handshake(object version,int expectedRoutes){
      object count=J.Get(version,"baranRouteCount");
      if(expectedRoutes<1||expectedRoutes>8||J.Str(version,"baranRouteProtocol")!=Protocol||!(J.Get(version,"baranRoutePolicyActive") is bool)||!J.Bool(version,"baranRoutePolicyActive")||!(count is int||count is long)||J.Num(version,"baranRouteCount",-1)!=expectedRoutes)throw new InvalidDataException("Torrent engine did not confirm the selected-interface transport policy");
    }
    AriaRoutePolicy(string path,FileStream held,AriaRouteBundle engine,AriaRouteAdapter[] routes,string content){FilePath=path;policyLock=held;bundle=engine;ids=routes.Select(r=>r.Id).ToArray();text=content;}
    public static AriaRoutePolicy Open(string profile,string applicationRoot,object settings){
      RequirePinned(settings);var routes=Capture(settings);string content=Serialize(routes);
      var engine=VerifyBundle(applicationRoot,PinnedManifestSha256,PinnedSourceCommit,PinnedPatchSha256);
      string path=null;FileStream held=null;
      try{
        Ordinary(Path.GetFullPath(profile));path=Path.Combine(profile,"aria2-routes-"+Guid.NewGuid().ToString("N")+".txt");
        byte[] bytes=Encoding.ASCII.GetBytes(content);
        using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){output.Write(bytes,0,bytes.Length);output.Flush(true);}
        held=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        byte[] check=new byte[bytes.Length];int offset=0;while(offset<check.Length){int n=held.Read(check,offset,check.Length-offset);if(n==0)throw new EndOfStreamException();offset+=n;}
        if(held.Length!=bytes.Length||!check.SequenceEqual(bytes))throw new InvalidDataException("Torrent route policy changed before startup");held.Position=0;
        return new AriaRoutePolicy(path,held,engine,routes,content);
      }catch{if(held!=null)held.Dispose();engine.Dispose();if(path!=null)try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}throw;}
    }
    public void EnsureCurrent(object settings){
      if(Interlocked.CompareExchange(ref disposed,0,0)!=0)throw new ObjectDisposedException("Torrent route policy");
      var current=Capture(settings);
      if(!ids.SequenceEqual(current.Select(r=>r.Id),StringComparer.OrdinalIgnoreCase)||Serialize(current)!=text)throw new IOException("A selected torrent interface or its DNS changed; transfers are held without fallback");
    }
    public void Dispose(){if(Interlocked.Exchange(ref disposed,1)!=0)return;policyLock.Dispose();bundle.Dispose();try{File.Delete(FilePath);}catch(IOException){}catch(UnauthorizedAccessException){}}
  }
}
