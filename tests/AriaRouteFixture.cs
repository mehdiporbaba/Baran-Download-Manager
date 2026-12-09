using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Baran;

class AriaRouteFixture {
  static int checks;
  static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
  static void Reject(Action action,string message){checks++;try{action();}catch(InvalidDataException){return;}catch(IOException){return;}catch(InvalidOperationException){return;}throw new Exception(message);}
  static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
  static AriaRouteAdapter Route(string id,string source,uint index,ulong luid){return new AriaRouteAdapter(id,source,index,luid,new[]{"10.20.0.53","10.20.0.54"});}
  static void Contract(){
    var first=Route("first","10.20.0.1",7,42);var second=Route("second","10.30.0.1",9,84);
    string text=AriaRoutePolicy.Serialize(new[]{first,second});
    Check(text=="BARAN-ARIA2-IPV4-V1\n10.20.0.1|7|000000000000002a|10.20.0.53,10.20.0.54\n10.30.0.1|9|0000000000000054|10.20.0.53,10.20.0.54\n","Exact bounded ASCII overlay protocol");
    Check(Encoding.ASCII.GetByteCount(text)<=4096,"Policy byte bound");
    var copy=first.Dns;copy[0]="192.0.2.1";Check(first.Dns[0]=="10.20.0.53","Adapter DNS snapshot cannot be mutated by its caller");
    foreach(string address in new[]{"0.0.0.0","127.0.0.1","224.0.0.1","255.255.255.255","::1","::ffff:10.20.0.1","10.20.0.999","010.20.0.1","0x0a140001","10.20.1","10.20.0.1\n","10.20.0.1|7"})Reject(()=>AriaRoutePolicy.IPv4(address),"Invalid numeric route accepted");
    Reject(()=>new AriaRouteAdapter("a","10.1.1.1",1,1,new string[0]),"Missing DNS accepted");
    Reject(()=>new AriaRouteAdapter("a","10.1.1.1",1,1,new[]{"10.1.1.2","10.1.1.2"}),"Duplicate DNS accepted");
    Reject(()=>AriaRoutePolicy.Serialize(new AriaRouteAdapter[0]),"Empty bound policy accepted");
    Reject(()=>AriaRoutePolicy.Serialize(new[]{first,Route("b",first.Source,8,43)}),"Duplicate source accepted");
    Reject(()=>AriaRoutePolicy.Serialize(new[]{first,Route("b","10.21.0.1",first.Index,43)}),"Duplicate interface index accepted");
    Reject(()=>AriaRoutePolicy.Serialize(new[]{first,Route("b","10.21.0.1",8,first.Luid)}),"Duplicate LUID accepted");
    Reject(()=>AriaRoutePolicy.Serialize(Enumerable.Range(1,9).Select(n=>Route(n.ToString(),"10.1.1."+n,(uint)n,(ulong)n))),"More than eight routes accepted");
    var handshake=J.Obj("baranRouteProtocol",AriaRoutePolicy.Protocol,"baranRoutePolicyActive",true,"baranRouteCount",2);
    AriaRoutePolicy.Handshake(handshake,2);
    foreach(var field in new[]{"baranRouteProtocol","baranRoutePolicyActive","baranRouteCount"}){var bad=new Dictionary<string,object>(handshake);bad.Remove(field);Reject(()=>AriaRoutePolicy.Handshake(bad,2),"Missing transport handshake field accepted");}
    var inactive=new Dictionary<string,object>(handshake);inactive["baranRoutePolicyActive"]=false;Reject(()=>AriaRoutePolicy.Handshake(inactive,2),"Unbound engine reported as protected");
    var stringCount=new Dictionary<string,object>(handshake);stringCount["baranRouteCount"]="2";Reject(()=>AriaRoutePolicy.Handshake(stringCount,2),"Coerced handshake count accepted");
    Reject(()=>AriaRoutePolicy.Handshake(handshake,1),"Wrong configured route count accepted");
    Check(!AriaRoutePolicy.Required(J.Obj()),"Default routing changed");
    Reject(()=>AriaRoutePolicy.Capture(J.Obj("vpnInterfaceId","missing-"+Guid.NewGuid().ToString("N"))),"Missing selected interface fell back to a default route");
    Console.WriteLine("PASS aria2 route contract: numeric IPv4, stable identities, bounded ordered policy, exact active handshake and missing-interface refusal");
  }
  static void Bundle(string root){
    string directory=Path.Combine(root,"bin","aria2-baran");Directory.CreateDirectory(directory);
    string exe=Path.Combine(directory,"aria2c.exe"),path=Path.Combine(directory,"manifest.json");
    byte[] bytes=Encoding.ASCII.GetBytes("Bounded integrity fixture; never executed as an engine");File.WriteAllBytes(exe,bytes);
    string source=new String('a',40),patch=new String('b',64);
    var manifest=J.Obj("format","baran-aria2-route","schema",1,"protocol",AriaRoutePolicy.Protocol,"upstreamVersion","1.37.0","upstreamCommit",source,"patchSha256",patch,"fileName","aria2c.exe","size",bytes.Length,"sha256",Hash(bytes),"capabilities",new[]{"ipv4-peer-tcp-multiroute","ipv4-bound-dns","ipv4-primary-udp-listen","no-ipv6-fallback","loopback-rpc"});
    byte[] encoded=Encoding.UTF8.GetBytes(J.Encode(manifest));File.WriteAllBytes(path,encoded);string pin=Hash(encoded);
    using(var bundle=AriaRoutePolicy.VerifyBundle(root,pin,source,patch)){
      Check(bundle.Executable==exe&&bundle.ManifestHash==pin,"Pinned engine artifact identity lost");
      Reject(()=>{using(var write=new FileStream(exe,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}},"Verified binary was writable before launch");
      Reject(()=>{using(var write=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}},"Verified manifest was writable before launch");
    }
    Reject(()=>AriaRoutePolicy.VerifyBundle(root,"",source,patch),"Unpinned sibling manifest trusted");
    Reject(()=>AriaRoutePolicy.VerifyBundle(root,pin,new String('c',40),patch),"Wrong upstream source pin accepted");
    Reject(()=>AriaRoutePolicy.VerifyBundle(root,pin,source,new String('c',64)),"Wrong overlay patch pin accepted");
    bytes[0]^=1;File.WriteAllBytes(exe,bytes);Reject(()=>AriaRoutePolicy.VerifyBundle(root,pin,source,patch),"Changed engine bytes accepted");bytes[0]^=1;File.WriteAllBytes(exe,bytes);
    File.AppendAllText(path," ");Reject(()=>AriaRoutePolicy.VerifyBundle(root,pin,source,patch),"Changed manifest bytes accepted");
    manifest["capabilities"]=new[]{"ipv4-peer-tcp-multiroute"};encoded=Encoding.UTF8.GetBytes(J.Encode(manifest));File.WriteAllBytes(path,encoded);string incomplete=Hash(encoded);
    Reject(()=>AriaRoutePolicy.VerifyBundle(root,incomplete,source,patch),"Incomplete transport capability set accepted");
    Console.WriteLine("PASS aria2 artifact gate: independent manifest/source/patch pins, exact binary SHA/size, full capabilities and held file locks; fixture bytes are never executed");
  }
  static void OwnedEngine(string profile,string applicationRoot){
    var store=new StateStore(profile);
    if(!AriaRoutePolicy.PinsConfigured){
      store.Settings["vpnInterfaceId"]="not-an-adapter";
      using(var engine=new Torrents(store,applicationRoot,true)){Reject(()=>engine.Start().GetAwaiter().GetResult(),"Stock engine accepted selected interfaces");Check(!engine.Ready,"Stock engine was started with a claimed route policy");}
      Console.WriteLine("PASS aria2 runtime gate: build without compiled overlay pins refuses selected-interface startup");return;
    }
    string selected=null;
    foreach(var nic in NetworkInterface.GetAllNetworkInterfaces()){
      try{var capture=AriaRoutePolicy.Capture(J.Obj("vpnInterfaceId",nic.Id));if(capture.Length==1){selected=nic.Id;break;}}
      catch(IOException){}catch(InvalidDataException){}catch(NetworkInformationException){}
    }
    Check(selected!=null,"Pinned-engine gate requires an active IPv4 adapter with DNS");
    store.Settings["vpnInterfaceId"]=selected;
    using(var lost=new ManualResetEventSlim(false))
    using(var engine=new Torrents(store,applicationRoot,true)){
      engine.RoutingLost=reason=>lost.Set();engine.Start().GetAwaiter().GetResult();
      Check(engine.Ready&&J.Bool(engine.RoutingStatus(),"active")&&J.Num(engine.RoutingStatus(),"routeCount")==1,"Real pinned engine did not confirm active route policy");
      string[] files=Directory.GetFiles(profile,"aria2-routes-*.txt");Check(files.Length==1,"Exactly one owned policy file expected");
      Reject(()=>{using(var write=new FileStream(files[0],FileMode.Open,FileAccess.Write,FileShare.ReadWrite)){}},"Active route policy file was writable");
      // Only this isolated StateStore changes. The host adapters and host DNS
      // configuration stay untouched; the actual owned aria2 must stop.
      var changed=new Dictionary<string,object>(store.Settings);changed["vpnInterfaceId"]="missing-"+Guid.NewGuid().ToString("N");store.Settings=changed;
      Check(lost.Wait(5000),"Selected adapter identity loss did not invoke the guard");
      for(int n=0;n<40&&engine.Ready;n++)Task.Delay(25).Wait();
      Check(!engine.Ready&&!J.Bool(engine.RoutingStatus(),"active")&&J.Str(engine.RoutingStatus(),"error").Length>0,"Guard left the owned torrent engine active");
      engine.ResetRouting().GetAwaiter().GetResult();Check(Directory.GetFiles(profile,"aria2-routes-*.txt").Length==0,"Stopped engine retained its owned policy file");
    }
    Console.WriteLine("PASS actual pinned engine: source/patch/manifest/binary gate, loopback handshake, locked policy and owned-child shutdown after isolated route identity loss; no adapter settings changed");
  }
  static int Main(string[] args){try{if(args.Length!=2)throw new ArgumentException("Supply isolated fixture root and built app root");Directory.CreateDirectory(args[0]);Contract();Bundle(Path.Combine(args[0],"integrity"));OwnedEngine(Path.Combine(args[0],"profile"),args[1]);Console.WriteLine("PASS aria2 route fixture: "+checks+" assertions");return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
