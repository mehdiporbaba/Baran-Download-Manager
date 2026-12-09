using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Baran;

// Isolated Windows fixture: no user profile, network, installed browser or
// external signer. These checks exercise the production classes directly.
class ClosureFixture {
  static int checks;
  static void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
  static void Reject<T>(Action action,string message) where T:Exception {
    checks++;try{action();}catch(T){return;}throw new Exception(message);
  }
  static void Complete(Task task,string message){
    Check(Task.WhenAny(task,Task.Delay(5000)).GetAwaiter().GetResult()==task,message);
    task.GetAwaiter().GetResult();
  }
  static string Hash(byte[] bytes){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();}
  static Dictionary<string,object> Metadata(byte[] bytes){
    return J.Obj("format","baran-update","schema",1,"version","2.1.5","fileName","Baran-Download-Manager-Native-Setup-2.1.5-x64.exe","sha256",Hash(bytes),"size",bytes.LongLength);
  }
  static void Background(){
    var work=new LatestBackgroundWork();
    var started=new ManualResetEventSlim(false);var release=new ManualResetEventSlim(false);
    var order=new List<int>();int active=0,maximum=0;
    Action<int> run=value=>{
      int current=Interlocked.Increment(ref active);maximum=Math.Max(maximum,current);
      try{lock(order)order.Add(value);if(value==1){started.Set();if(!release.Wait(5000))throw new TimeoutException("Blocked placement fixture timed out");}}
      finally{Interlocked.Decrement(ref active);}
    };
    try{
      Check(work.Drain().IsCompleted,"Empty background queue must drain immediately");
      var post=Stopwatch.StartNew();work.Post(()=>run(1));post.Stop();
      Check(post.ElapsedMilliseconds<1000,"Post blocked on slow background work");
      Check(started.Wait(5000),"Background worker did not start");
      post.Restart();work.Post(()=>run(2));work.Post(()=>run(3));post.Stop();
      Check(post.ElapsedMilliseconds<1000,"Pending placement coalescing blocked the caller");
      Task draining=work.Drain();Check(!draining.IsCompleted,"Drain completed before executing work was released");
      release.Set();Complete(draining,"Background drain timed out");
      Check(order.SequenceEqual(new[]{1,3}),"Latest pending placement did not replace the stale placement");
      Check(maximum==1&&active==0,"Background actions overlapped");
      work.Post(()=>run(4));Complete(work.Drain(),"Post after drain was lost");
      Check(order.SequenceEqual(new[]{1,3,4}),"Background work did not restart after draining");
      Reject<ArgumentNullException>(()=>work.Post(null),"Null background action was accepted");
      Console.WriteLine("PASS background work: nonblocking Post, latest pending coalescing, one worker, Drain and restart");
    }finally{release.Set();started.Dispose();release.Dispose();}
  }
  static void Protection(){
    long now=J.Now();const string cookie="closure=fixture-cookie";
    const string url="https://example.test/fixture.bin?token=fixture-only";
    var headers=BrowserSessionPolicy.SessionHeaders(url,cookie,now+300000,now);
    headers["Authorization"]="Bearer fixture-only";
    var task=J.Obj("id","closure-task","name","fixture.bin","url",url,"headers",headers,"status","paused");
    var publicTask=ProtectedRequestState.PublicTask(task);
    Check(!publicTask.ContainsKey("headers"),"Renderer task exposed request headers");
    Check(!J.Encode(publicTask).Contains(cookie)&&!J.Encode(publicTask).Contains("Bearer fixture-only"),"Renderer task exposed session credentials");
    Check(J.Num(publicTask,"sessionExpiresAt")==now+300000&&!J.Bool(publicTask,"sessionExpired"),"Renderer task lost session expiry metadata");
    Check(J.Map(J.Get(task,"headers")).ContainsKey("Cookie"),"Renderer projection mutated live task credentials");
    var saved=J.Map(ProtectedRequestState.SaveTask(task));string serialized=J.Encode(saved);
    Check(saved.ContainsKey("_baranProtectedV1")&&!saved.ContainsKey("headers")&&!saved.ContainsKey("url"),"Task request state was not protected");
    Check(!serialized.Contains(cookie)&&!serialized.Contains(url)&&!serialized.Contains("Bearer fixture-only"),"Saved task contains plaintext request material");
    var restored=ProtectedRequestState.LoadTask(J.Decode(serialized));
    Check(J.Str(restored,"url")==url&&J.Str(J.Get(restored,"headers"),"Cookie")==cookie,"DPAPI task round trip failed");
    var moved=new Dictionary<string,object>(saved);moved["id"]="another-task";
    Reject<CryptographicException>(()=>ProtectedRequestState.LoadTask(moved),"Protected request state accepted a different task scope");
    var shadow=new Dictionary<string,object>(saved);shadow["headers"]=J.Obj("Cookie","injected=fixture");
    Reject<CryptographicException>(()=>ProtectedRequestState.LoadTask(shadow),"Plaintext shadow headers bypassed protected state");
    var damaged=new Dictionary<string,object>(saved);byte[] cipher=Convert.FromBase64String(J.Str(saved,"_baranProtectedV1"));cipher[cipher.Length/2]^=1;damaged["_baranProtectedV1"]=Convert.ToBase64String(cipher);
    Reject<CryptographicException>(()=>ProtectedRequestState.LoadTask(damaged),"Modified DPAPI ciphertext was accepted");
    var expired=ProtectedRequestState.ScrubSession(task,now+300001);
    var expiredHeaders=J.Map(J.Get(expired,"headers"));
    Check(!expiredHeaders.ContainsKey("Cookie")&&!expiredHeaders.ContainsKey("Authorization"),"Expired session retained credentials");
    Check(J.Str(expiredHeaders,BrowserSessionPolicy.ExpiryKey)=="0"&&expiredHeaders.ContainsKey(BrowserSessionPolicy.ScopeKey),"Expired session lost its fail-closed sentinel");
    Check(J.Map(J.Get(task,"headers")).ContainsKey("Cookie"),"Session scrub mutated a worker's original header dictionary");
    var strings=expiredHeaders.ToDictionary(pair=>pair.Key,pair=>Convert.ToString(pair.Value),StringComparer.OrdinalIgnoreCase);
    Reject<InvalidDataException>(()=>BrowserSessionPolicy.CheckScope(url,strings,now+300001),"Scrubbed session became an unauthenticated retry");
    Check(J.Bool(ProtectedRequestState.PublicTask(expired),"sessionExpired"),"Expired session was hidden from renderer metadata");
    var legacyExpired=J.Obj("id","expired-task","url",url,"headers",J.Obj("Cookie",cookie,"Authorization","Bearer fixture-only",BrowserSessionPolicy.ScopeKey,url,BrowserSessionPolicy.ExpiryKey,"1"));
    Check(!J.Map(J.Get(ProtectedRequestState.LoadTask(legacyExpired),"headers")).ContainsKey("Cookie"),"Legacy task load retained expired credentials");
    var loadedExpired=ProtectedRequestState.LoadTask(ProtectedRequestState.SaveTask(legacyExpired));
    Check(!J.Map(J.Get(loadedExpired,"headers")).ContainsKey("Cookie"),"Expired credentials survived a protected task round trip");
    var link=J.Obj("id","closure-link","source",url,"url",url,"headers",headers);
    var savedLink=ProtectedRequestState.SaveLink(link);
    Check(!J.Encode(savedLink).Contains(url)&&!J.Encode(savedLink).Contains(cookie),"Saved link exposed request state");
    Check(J.Str(J.Get(ProtectedRequestState.LoadLink(savedLink),"headers"),"Cookie")==cookie,"DPAPI link round trip failed");
    var expiredLink=J.Obj("id","expired-link","source",url,"url",url,"headers",J.Get(legacyExpired,"headers"));
    Check(!J.Map(J.Get(ProtectedRequestState.LoadLink(ProtectedRequestState.SaveLink(expiredLink)),"headers")).ContainsKey("Cookie"),"Expired credentials survived a protected link round trip");
    var ordinary=J.Obj("id","ordinary","headers",J.Obj("Authorization","fixture-token"));
    Check(J.Str(J.Get(ProtectedRequestState.ScrubSession(ordinary,now),"headers"),"Authorization")=="fixture-token","Session expiry removed unrelated manually supplied authentication");
    Check(!ProtectedRequestState.PublicTask(ordinary).ContainsKey("headers"),"Unscoped headers leaked to renderer");
    Console.WriteLine("PASS protected requests: DPAPI scope/tamper rejection, immutable public redaction, expiry scrub on save/load and retry sentinel");
  }
  sealed class NonSeekable:Stream {
    readonly MemoryStream inner;public NonSeekable(byte[] bytes){inner=new MemoryStream(bytes,false);}
    public override bool CanRead{get{return true;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}
    public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
    public override int Read(byte[] buffer,int offset,int count){return inner.Read(buffer,offset,count);}public override void Flush(){}
    public override long Seek(long offset,SeekOrigin origin){throw new NotSupportedException();}public override void SetLength(long value){throw new NotSupportedException();}public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
    protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
  }
  static void SignedManifest(object metadata,string installer,string thumbprint,string selfSignedAnchor){
    using(var store=new X509Store(StoreName.My,StoreLocation.CurrentUser)){
      store.Open(OpenFlags.ReadOnly);
      var matches=store.Certificates.Find(X509FindType.FindByThumbprint,thumbprint,false);
      Check(matches.Count==1,"Ephemeral fixture signing certificate is missing or ambiguous");
      using(var certificate=matches[0]){
        Check(certificate.HasPrivateKey&&certificate.Subject.StartsWith("CN=Baran Closure Fixture ",StringComparison.Ordinal),"Expected the isolated fixture signing key");
        byte[] content=new UTF8Encoding(false).GetBytes(J.Encode(metadata));
        var cms=new SignedCms(new ContentInfo(content),false);
        var signer=new CmsSigner(SubjectIdentifierType.IssuerAndSerialNumber,certificate){IncludeOption=X509IncludeOption.EndCertOnly};
        cms.ComputeSignature(signer,true);byte[] encoded=cms.Encode();string fingerprint=Hash(certificate.RawData);
        var parsed=UpdatePackage.Manifest(encoded,fingerprint,"2.1.4");
        Check(J.Str(parsed,"version")=="2.1.5"&&J.Str(parsed,"sha256")==J.Str(metadata,"sha256")&&J.Num(parsed,"size")==J.Num(metadata,"size"),"Genuine attached CMS signature did not verify its exact manifest");
        string wrong=(fingerprint[0]=='0'?"1":"0")+fingerprint.Substring(1);
        Reject<CryptographicException>(()=>UpdatePackage.Manifest(encoded,wrong,"2.1.4"),"Signed manifest accepted a different publisher fingerprint");
        int start=-1;
        for(int i=0;i<=encoded.Length-content.Length;i++){bool same=true;for(int n=0;n<content.Length;n++)if(encoded[i+n]!=content[n]){same=false;break;}if(same){start=i;break;}}
        Check(start>=0,"Attached CMS fixture content could not be located");
        byte[] tampered=(byte[])encoded.Clone();tampered[start+content.Length/2]^=1;
        Reject<CryptographicException>(()=>UpdatePackage.Manifest(tampered,fingerprint,"2.1.4"),"Modified attached CMS content passed signature verification");
        using(var anchor=new X509Certificate2(X509Certificate.CreateFromSignedFile(selfSignedAnchor)))Check(Hash(anchor.RawData)==fingerprint,"Self-signed trust-anchor fixture was not signed by its ephemeral certificate");
        Reject<CryptographicException>(()=>UpdatePackage.Verify(installer,encoded,selfSignedAnchor,"2.1.4"),"A self-signed application became a trusted update publisher");
      }
    }
    Console.WriteLine("PASS genuine CMS fixture: attached signature and matching fingerprint accepted, wrong signer/content tamper rejected; self-signed application remains untrusted");
  }
  static void Updates(string profile,string thumbprint,string selfSignedAnchor){
    byte[] bytes=Enumerable.Range(0,65536).Select(i=>(byte)((i*29+17)%251)).ToArray();
    var metadata=Metadata(bytes);
    Check(J.Str(UpdatePackage.Metadata(J.Decode(J.Encode(metadata)),"2.1.4"),"version")=="2.1.5","Valid newer update metadata was rejected");
    Reject<InvalidDataException>(()=>UpdatePackage.Metadata(metadata,"2.1.5"),"Equal installed version was accepted");
    Reject<InvalidDataException>(()=>UpdatePackage.Metadata(metadata,"2.1.6"),"Update downgrade was accepted");
    var noncanonical=new Dictionary<string,object>(metadata);noncanonical["version"]="02.1.5";
    Reject<InvalidDataException>(()=>UpdatePackage.Metadata(noncanonical,"2.1.4"),"Noncanonical update version was accepted");
    var stringSize=new Dictionary<string,object>(metadata);stringSize["size"]="65536";
    Reject<InvalidDataException>(()=>UpdatePackage.Metadata(stringSize,"2.1.4"),"String installer size was coerced to an integer");
    var stringSchema=new Dictionary<string,object>(metadata);stringSchema["schema"]="1";
    Reject<InvalidDataException>(()=>UpdatePackage.Metadata(stringSchema,"2.1.4"),"String schema was coerced to an integer");
    var largest=new Dictionary<string,object>(metadata);largest["size"]=512L*1024*1024;
    Check(J.Num(UpdatePackage.Metadata(largest,"2.1.4"),"size")==512L*1024*1024,"Documented maximum installer size was rejected");
    foreach(string field in new[]{"format","schema","version","fileName","sha256","size"}){
      var missing=new Dictionary<string,object>(metadata);missing.Remove(field);
      Reject<InvalidDataException>(()=>UpdatePackage.Metadata(missing,"2.1.4"),"Missing signed metadata field was accepted: "+field);
    }
    using(var input=new MemoryStream(bytes,false)){input.Position=123;UpdatePackage.CheckContent(input,metadata);Check(input.Position==0,"Verified content was not rewound for copying");}
    byte[] modified=(byte[])bytes.Clone();modified[bytes.Length/2]^=1;
    using(var input=new MemoryStream(modified,false))Reject<CryptographicException>(()=>UpdatePackage.CheckContent(input,metadata),"Same-length installer tampering was accepted");
    using(var input=new MemoryStream(bytes.Take(bytes.Length-1).ToArray(),false))Reject<InvalidDataException>(()=>UpdatePackage.CheckContent(input,metadata),"Truncated installer was accepted");
    using(var input=new MemoryStream(bytes.Concat(new byte[]{0}).ToArray(),false))Reject<InvalidDataException>(()=>UpdatePackage.CheckContent(input,metadata),"Appended installer content was accepted");
    using(var input=new NonSeekable(bytes))Reject<InvalidDataException>(()=>UpdatePackage.CheckContent(input,metadata),"Nonseekable installer stream was accepted");

    const int mutations=1024,malformedCms=128;var elapsed=Stopwatch.StartNew();
    for(int index=0;index<mutations;index++){
      var candidate=new Dictionary<string,object>(metadata);string noise=new String((char)('a'+index%26),1+(index*37)%2048);
      switch(index%16){
        case 0:candidate["format"]=noise;break;
        case 1:candidate["schema"]=index+2;break;
        case 2:candidate["schema"]=true;break;
        case 3:candidate["schema"]=1.4;break;
        case 4:candidate["version"]="2.1.5-"+noise;break;
        case 5:candidate["version"]="2.1.4";break;
        case 6:candidate["fileName"]="../"+J.Str(metadata,"fileName");break;
        case 7:candidate["fileName"]=noise+".exe";break;
        case 8:candidate["sha256"]=new String('g',64);break;
        case 9:candidate["sha256"]=new String('a',index%2==0?63:65);break;
        case 10:candidate["size"]=0;break;
        case 11:candidate["size"]=512L*1024*1024+1+index;break;
        case 12:candidate["size"]=true;break;
        case 13:candidate["size"]=65536.4;break;
        case 14:candidate["unexpected"]=noise;break;
        default:candidate["version"]="99999999999999999999999999999.0."+index;break;
      }
      string encoded=J.Encode(candidate);Check(encoded.Length<8192,"Mutation exceeded the bounded parser input");
      Reject<InvalidDataException>(()=>UpdatePackage.Metadata(J.Decode(encoded),"2.1.4"),"Invalid manifest mutation accepted at index "+index);
    }
    for(int index=0;index<malformedCms;index++){
      byte[] bad=new byte[1+index*17];for(int n=0;n<bad.Length;n++)bad[n]=(byte)((n*31+index*7)%256);
      bad[0]=0; // ASN.1 end-of-content cannot be an attached SignedData object.
      Reject<CryptographicException>(()=>UpdatePackage.Manifest(bad,new String('a',64),"2.1.4"),"Malformed attached manifest was accepted at index "+index);
    }
    Reject<InvalidDataException>(()=>UpdatePackage.Manifest(new byte[128*1024+1],new String('a',64),"2.1.4"),"Oversized signed manifest was parsed");
    Reject<InvalidDataException>(()=>UpdatePackage.Manifest(new byte[]{0},"untrusted","2.1.4"),"Unpinned publisher was accepted");
    elapsed.Stop();Check(elapsed.ElapsedMilliseconds<30000,"Bounded manifest mutation run exceeded 30 seconds");

    Directory.CreateDirectory(profile);string installer=Path.Combine(profile,J.Str(metadata,"fileName"));File.WriteAllBytes(installer,bytes);
    SignedManifest(metadata,installer,thumbprint,selfSignedAnchor);
    string manifestPath=Path.Combine(profile,"manifest-read-"+Guid.NewGuid().ToString("N")+".fixture");
    try{
      using(var output=new FileStream(manifestPath,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}
      Reject<InvalidDataException>(()=>UpdatePackage.ReadManifest(manifestPath),"Empty staged manifest was accepted");
      using(var output=new FileStream(manifestPath,FileMode.Open,FileAccess.Write,FileShare.None))output.SetLength(128*1024+1);
      Reject<InvalidDataException>(()=>UpdatePackage.ReadManifest(manifestPath),"Oversized staged manifest was read");
      using(var output=new FileStream(manifestPath,FileMode.Open,FileAccess.Write,FileShare.None)){
        output.SetLength(128*1024);output.Write(bytes,0,bytes.Length);output.Write(bytes,0,bytes.Length);output.Flush(true);
      }
      byte[] bounded=UpdatePackage.ReadManifest(manifestPath);
      Check(bounded.Length==128*1024&&bounded.Take(bytes.Length).SequenceEqual(bytes)&&bounded.Skip(bytes.Length).SequenceEqual(bytes),"Bounded manifest read changed or truncated bytes at its maximum size");
    }finally{File.Delete(manifestPath);}
    string unsignedApp=Assembly.GetExecutingAssembly().Location;
    Reject<CryptographicException>(()=>UpdatePackage.Verify(installer,new byte[]{0},unsignedApp,"2.1.4"),"Unsigned app was accepted as an updater trust anchor");
    Reject<CryptographicException>(()=>UpdatePackage.Prepare(installer,new byte[]{0},unsignedApp,"2.1.4",profile),"Unsigned installation was prepared");
    Check(!Directory.Exists(Path.Combine(profile,"updates")),"Rejected unsigned update created a staged installation");
    Check(File.ReadAllBytes(installer).SequenceEqual(bytes),"Rejected unsigned update changed its source installer");
    Console.WriteLine("PASS update package: strict version/name/hash/size metadata, byte tamper/length rejection, unsigned install refusal");
    Console.WriteLine(J.Encode(J.Obj("fixture","bounded-update-parser-mutations","metadataCases",mutations,"malformedCmsCases",malformedCms,"maxInputBytes",8192,"elapsedMs",elapsed.ElapsedMilliseconds,"seed","deterministic-index-v1")));
  }
  static void FileBaseline(string profile){
    const int bufferBytes=64*1024;const long payloadBytes=16L*1024*1024;
    byte[] buffer=new byte[bufferBytes];for(int i=0;i<buffer.Length;i++)buffer[i]=(byte)((i*29+17)%251);
    string path=Path.Combine(profile,"stream-baseline-"+Guid.NewGuid().ToString("N")+".fixture");
    long writeMs,readMs,workingBefore,workingAfter,peak;string expected,actual;
    using(var process=Process.GetCurrentProcess()){process.Refresh();workingBefore=process.WorkingSet64;}
    var total=Stopwatch.StartNew();var phase=Stopwatch.StartNew();
    try{
      using(var sha=SHA256.Create())
      using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,bufferBytes,FileOptions.SequentialScan)){
        for(long offset=0;offset<payloadBytes;offset+=buffer.Length){output.Write(buffer,0,buffer.Length);sha.TransformBlock(buffer,0,buffer.Length,buffer,0);}
        sha.TransformFinalBlock(new byte[0],0,0);expected=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();output.Flush(true);
      }
      writeMs=phase.ElapsedMilliseconds;phase.Restart();long received=0;
      using(var sha=SHA256.Create())
      using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,bufferBytes,FileOptions.SequentialScan)){
        int count;while((count=input.Read(buffer,0,buffer.Length))>0){sha.TransformBlock(buffer,0,count,buffer,0);received+=count;}
        sha.TransformFinalBlock(new byte[0],0,0);actual=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
      }
      readMs=phase.ElapsedMilliseconds;total.Stop();
      Check(received==payloadBytes&&actual==expected,"Streamed disk baseline failed length or SHA-256 readback");
      using(var process=Process.GetCurrentProcess()){process.Refresh();workingAfter=process.WorkingSet64;peak=process.PeakWorkingSet64;}
      Console.WriteLine(J.Encode(J.Obj("fixture","isolated-file-stream-baseline","payloadBytes",payloadBytes,"bufferBytes",bufferBytes,"elapsedMs",total.ElapsedMilliseconds,"writeFlushMs",writeMs,"readHashMs",readMs,"workingSetBeforeBytes",workingBefore,"workingSetBytes",workingAfter,"peakWorkingSetBytes",peak,"sha256",actual,"flushed",true,"verified",true)));
    }finally{File.Delete(path);}
    Check(!File.Exists(path),"Owned baseline file was not removed");
    Console.WriteLine("PASS isolated file baseline: 16 MiB, 64 KiB buffer, flush and SHA-256 readback; process memory/elapsed measurements only, no hardware or GPU benchmark");
  }
  static int Main(string[] args){
    try{
      if(args.Length!=3)throw new ArgumentException("Supply the isolated fixture profile, certificate thumbprint and self-signed fixture path");
      string profile=Path.GetFullPath(args[0]);Background();Protection();Updates(profile,args[1],Path.GetFullPath(args[2]));FileBaseline(profile);
      Console.WriteLine("PASS closure fixtures: "+checks+" assertions; isolated synthetic data only");return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}
  }
}
