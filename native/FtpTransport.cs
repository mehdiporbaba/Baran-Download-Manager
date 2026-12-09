using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Native passive binary FTP and explicit FTPS. No implicit FTPS, active
  // FTP, proxies or adapter fallback. Resume requires SIZE+MDTM and SHA-256.
  public sealed class FtpTransport {
    readonly NativeNetwork network;readonly StateStore store;readonly RateLimiter throttle;
    readonly Action<DownloadRecord,Dictionary<string,object>> patch;
    public FtpTransport(NativeNetwork n,StateStore s,RateLimiter l,Action<DownloadRecord,Dictionary<string,object>> update){network=n;store=s;throttle=l;patch=update;}
    public static bool IsUrl(string input){return input!=null&&(input.StartsWith("ftp://",StringComparison.OrdinalIgnoreCase)||input.StartsWith("ftps://",StringComparison.OrdinalIgnoreCase));}
    public static Uri Normalize(string input){
      Uri uri;if(!IsUrl(input)||input.Length>8192||input.IndexOfAny(new[]{'?','#','\r','\n','\0'})>=0||!Uri.TryCreate(input,UriKind.Absolute,out uri)||uri.UserInfo.Length>0||uri.Host.Length==0||uri.AbsolutePath=="/"||uri.AbsolutePath.EndsWith("/"))throw new ArgumentException("Enter a direct FTP/FTPS file URL without embedded credentials or query");
      if(Uri.UnescapeDataString(uri.AbsolutePath).Any(c=>c<32||c==127))throw new ArgumentException("Invalid FTP file path");
      return uri;
    }
    public static NetworkCredential Credentials(string input,object raw){
      var uri=Normalize(input);string user=J.Str(raw,"ftpUser"),password=J.Str(raw,"ftpPassword");
      if(user.Length>256||password.Length>4096||user.IndexOfAny(new[]{'\r','\n','\0'})>=0||password.IndexOfAny(new[]{'\r','\n','\0'})>=0)throw new ArgumentException("Invalid FTP credentials");
      if(uri.Scheme=="ftp"&&(password.Length>0||(user.Length>0&&!user.Equals("anonymous",StringComparison.OrdinalIgnoreCase))))throw new ArgumentException("Plain FTP supports anonymous access only. Use explicit FTPS for credentials.");
      return user.Length==0||uri.Scheme=="ftp"?new NetworkCredential("anonymous","baran@localhost"):new NetworkCredential(user,password);
    }
    FtpWebRequest Request(string input,object credentials,string method,long offset=0){
      var source=Normalize(input);bool tls=source.Scheme=="ftps";
      var uri=new UriBuilder(source){Scheme="ftp",Port=source.Port<0?21:source.Port}.Uri;
      var r=network.CreateFtpRequest(uri);r.Method=method;r.EnableSsl=tls;r.Credentials=Credentials(input,credentials);r.UseBinary=true;r.UsePassive=true;r.KeepAlive=false;r.Timeout=30000;r.ReadWriteTimeout=30000;
      if(offset>0)r.ContentOffset=offset;return r;
    }
    async Task<Tuple<long,long>> Evidence(string url,object credentials,CancellationToken token){
      long size,modified=0;
      using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
        limit.CancelAfter(30000);var req=Request(url,credentials,WebRequestMethods.Ftp.GetFileSize);
        using(limit.Token.Register(req.Abort))using(var response=(FtpWebResponse)await req.GetResponseAsync().ConfigureAwait(false))size=response.ContentLength;
      }
      token.ThrowIfCancellationRequested();if(size<0)throw new InvalidDataException("FTP server did not confirm SIZE");
      using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
        limit.CancelAfter(30000);var req=Request(url,credentials,WebRequestMethods.Ftp.GetDateTimestamp);
        try{using(limit.Token.Register(req.Abort))using(var response=(FtpWebResponse)await req.GetResponseAsync().ConfigureAwait(false)){if(response.LastModified!=DateTime.MinValue)modified=response.LastModified.ToUniversalTime().Ticks;}}
        catch(WebException){token.ThrowIfCancellationRequested();}
      }
      return Tuple.Create(size,modified);
    }
    public async Task<Dictionary<string,object>> Probe(string url,object credentials,CancellationToken token){
      var uri=Normalize(url);var evidence=await Evidence(uri.AbsoluteUri,credentials,token).ConfigureAwait(false);
      return J.Obj("url",uri.AbsoluteUri,"finalUrl",uri.AbsoluteUri,"fileName",J.SafeName(Uri.UnescapeDataString(Path.GetFileName(uri.AbsolutePath))),"size",evidence.Item1,"resumable",evidence.Item2>0,"transport",uri.Scheme,"requiresSha256ForResume",true);
    }
    public async Task Start(DownloadRecord task,CancellationToken token){
      string url=J.Str(task.Data,"url"),id=J.Str(task.Data,"id"),hash=J.Str(task.Data,"expectedSha256");
      object credentials=J.Get(task.Data,"headers");Normalize(url);Credentials(url,credentials);
      string final=J.Str(task.Data,"filePath");
      if(final.Length==0)final=Path.Combine(J.Str(task.Data,"dir"),J.SafeName(J.Str(task.Data,"fileName")));
      Directory.CreateDirectory(Path.GetDirectoryName(final));
      string part=final+".pulse-part",sidecar=final+".pulse-meta";Dictionary<string,object> meta=null;
      if(J.Str(task.Data,"filePath").Length>0&&(File.Exists(part)||File.Exists(sidecar))){
        if(!File.Exists(part)||!File.Exists(sidecar))throw new InvalidDataException("FTP partial metadata is missing; saved files were kept");
        meta=ProtectedRequestState.LoadPart(J.Decode(File.ReadAllText(sidecar)),id);
        if(J.Str(meta,"transport")!="ftp"||J.Str(meta,"finalUrl")!=url||J.Num(meta,"version")!=1)throw new InvalidDataException("FTP partial belongs to another source or transport");
      }else if(J.Num(task.Data,"downloaded")>0)throw new InvalidDataException("FTP partial file is missing");
      var evidence=await Evidence(url,credentials,token).ConfigureAwait(false);long size=evidence.Item1,modified=evidence.Item2;
      if(meta==null){
        lock(HttpDownload.paths){
          string dir=Path.GetDirectoryName(final),stem=Path.GetFileNameWithoutExtension(final),ext=Path.GetExtension(final);int n=1;
          while(File.Exists(final)||File.Exists(final+".pulse-part")||File.Exists(final+".pulse-meta"))final=Path.Combine(dir,stem+" ("+n++ +")"+ext);
          part=final+".pulse-part";sidecar=final+".pulse-meta";
          using(var output=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.Read))output.Flush(true);
          meta=J.Obj("version",1,"transport","ftp","finalUrl",url,"size",size,"modified",modified,"position",0L,"transferComplete",false);
          J.Atomic(sidecar,ProtectedRequestState.SavePart(meta,id));
        }
      }
      long position=J.Num(meta,"position",-1);bool complete=J.Bool(meta,"transferComplete");
      if(J.Num(meta,"size")!=size||J.Num(meta,"modified")!=modified||position<0||position>size||new FileInfo(part).Length<position||new FileInfo(part).Length>size||(complete&&position!=size))throw new InvalidDataException("FTP source or saved partial changed; files were preserved");
      bool resumable=modified>0&&hash.Length==64;
      if(position>0&&!complete&&!resumable)throw new InvalidDataException("Safe FTP resume needs a stable timestamp and trusted SHA-256; saved partial was preserved");
      patch(task,J.Obj("filePath",final,"fileName",Path.GetFileName(final),"size",size,"downloaded",position,"resumable",resumable,"networkMode",Normalize(url).Scheme,"connections",1,"status","downloading","error",null));
      if(!complete){
        using(var output=new FileStream(part,FileMode.Open,FileAccess.Write,FileShare.Read,65536,true)){
          output.Position=position;long last=0;
          Action checkpoint=()=>{output.Flush(true);meta["position"]=position;meta["savedAt"]=J.Now();J.Atomic(sidecar,ProtectedRequestState.SavePart(meta,id));last=J.Now();patch(task,J.Obj("downloaded",position));};
          try{
            var request=Request(url,credentials,WebRequestMethods.Ftp.DownloadFile,position);
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)){
              limit.CancelAfter(TimeSpan.FromSeconds(30));
              using(limit.Token.Register(request.Abort))
              using(var response=(FtpWebResponse)await request.GetResponseAsync().ConfigureAwait(false)){
                limit.CancelAfter(Timeout.Infinite);
                using(var stream=response.GetResponseStream()){
                  var bytes=new byte[65536];
                  while(true){
                    token.ThrowIfCancellationRequested();
                    limit.CancelAfter(TimeSpan.FromSeconds(J.Num(store.Settings,"bodyIdleSeconds",30)));
                    int read;
                    try{read=await stream.ReadAsync(bytes,0,bytes.Length,limit.Token).ConfigureAwait(false);}finally{if(!limit.IsCancellationRequested)limit.CancelAfter(Timeout.Infinite);}
                    if(read==0)break;
                    if(read>size-position)throw new InvalidDataException("FTP server sent more than the confirmed size");
                    await task.Limiter.Consume(read,token).ConfigureAwait(false);await throttle.Consume(read,token).ConfigureAwait(false);
                    await output.WriteAsync(bytes,0,read,token).ConfigureAwait(false);position+=read;
                    if(J.Now()-last>=1500)checkpoint();else patch(task,J.Obj("downloaded",position));
                  }
                }
                if(position!=size||(response.StatusCode!=FtpStatusCode.ClosingData&&response.StatusCode!=FtpStatusCode.FileActionOK))throw new InvalidDataException("FTP transfer ended without exact size and successful final reply");
              }
            }
          }finally{checkpoint();}
          if(position!=size)throw new InvalidDataException("Incomplete FTP file");
          output.SetLength(size);output.Flush(true);
        }
        var after=await Evidence(url,credentials,token).ConfigureAwait(false);
        if(after.Item1!=size||after.Item2!=modified)throw new InvalidDataException("FTP source changed during transfer; partial file retained");
        meta["transferComplete"]=true;J.Atomic(sidecar,ProtectedRequestState.SavePart(meta,id));
      }
      patch(task,J.Obj("status","verifying","connections",0,"speed",0,"eta",0));
      if(hash.Length>0){
        string actual;
        using(var sha=SHA256.Create())using(var stream=new FileStream(part,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true)){
          byte[] bytes=new byte[65536];int n;
          while((n=await stream.ReadAsync(bytes,0,bytes.Length,token).ConfigureAwait(false))>0){token.ThrowIfCancellationRequested();sha.TransformBlock(bytes,0,n,bytes,0);}
          sha.TransformFinalBlock(new byte[0],0,0);actual=BitConverter.ToString(sha.Hash).Replace("-","").ToLowerInvariant();
        }
        patch(task,J.Obj("checksum",actual));
        if(!actual.Equals(hash,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("SHA-256 mismatch; FTP partial file was preserved");
      }
      if(ArchiveIntegrity.IsArchive(final)){
        string verdict=await ArchiveIntegrity.Test(part,final,store.Settings,token).ConfigureAwait(false);
        patch(task,J.Obj("archiveVerification",verdict));
        if(verdict=="damaged")throw new InvalidDataException("Archive integrity test failed; FTP partial file was preserved");
      }
      token.ThrowIfCancellationRequested();if(File.Exists(final))throw new IOException("Destination already exists; partial file was preserved");
      string mark=InternetMark.Apply(part);File.Move(part,final);File.Delete(sidecar);
      patch(task,J.Obj("status","completed","size",size,"downloaded",size,"sizeVerified",true,"completedAt",J.Now(),"webMarkStatus",mark,"speed",0,"connections",0,"eta",0));
    }
  }
}
