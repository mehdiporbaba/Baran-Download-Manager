using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // A deliberately limited aria2-compatible JSON-RPC endpoint. Never forward
  // arbitrary RPC to the bundled torrent engine, or the renderer dispatcher.
  public sealed class LocalRpc {
    public const int Limit=256*1024;
    readonly Core core;readonly object gate=new object();
    readonly SemaphoreSlim slots=new SemaphoreSlim(8,8);
    TcpListener listener;CancellationTokenSource stop;Task loop;
    readonly List<Task> clients=new List<Task>();
    string endpoint="",secret="",error="";
    public LocalRpc(Core app){core=app;}
    public static string NewSecret(){var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);return BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();}
    public static bool ValidSecret(string value){return Regex.IsMatch(value??"",@"^[0-9a-f]{64}$");}
    public object Status(bool show=false){lock(gate)return J.Obj("running",listener!=null,"url",endpoint,"secret",show?secret:"","error",error);}
    public void Start(int port,string key){
      if(port<1024||port>65535||!ValidSecret(key))throw new ArgumentException("Invalid local RPC port or secret");
      lock(gate){
        if(listener!=null)throw new InvalidOperationException("Stop the existing local RPC endpoint first");
        var server=new TcpListener(IPAddress.Loopback,port);server.Server.ExclusiveAddressUse=true;
        try{server.Start(16);}catch{server.Stop();error="Local RPC port is unavailable";throw new IOException(error);}
        listener=server;secret=key;endpoint="http://127.0.0.1:"+port+"/jsonrpc";error="";
        stop=new CancellationTokenSource();var token=stop.Token;loop=Task.Run(()=>Accept(server,port,token));
      }
    }
    public bool IsPort(int port){lock(gate)return listener!=null&&((IPEndPoint)listener.LocalEndpoint).Port==port;}
    public void Rotate(string key){if(!ValidSecret(key))throw new ArgumentException("Invalid RPC secret");lock(gate){if(listener==null)throw new InvalidOperationException("RPC is stopped");secret=key;}}
    async Task Accept(TcpListener server,int port,CancellationToken token){
      while(!token.IsCancellationRequested){
        TcpClient client=null;
        try{client=await server.AcceptTcpClientAsync().ConfigureAwait(false);}
        catch(SocketException){break;}catch(ObjectDisposedException){break;}
        if(!slots.Wait(0)){client.Close();continue;}
        lock(gate){
          clients.RemoveAll(t=>t.IsCompleted);
          if(token.IsCancellationRequested){client.Close();slots.Release();continue;}
          var current=client;clients.Add(Task.Run(async()=>{try{await Serve(current,port,token).ConfigureAwait(false);}finally{slots.Release();}}));
        }
      }
    }
    public async Task Stop(){
      Task accept;CancellationTokenSource cancellation;
      lock(gate){
        if(listener==null)return;
        cancellation=stop;cancellation.Cancel();listener.Stop();listener=null;endpoint="";secret="";accept=loop;
      }
      if(accept!=null)await accept.ConfigureAwait(false);
      Task[] pending;lock(gate)pending=clients.ToArray();
      await Task.WhenAll(pending).ConfigureAwait(false);cancellation.Dispose();
      lock(gate)clients.RemoveAll(t=>t.IsCompleted);
    }
    static bool Equal(string a,string b){
      if(a==null||b==null||a.Length!=b.Length)return false;int different=0;for(int i=0;i<a.Length;i++)different|=a[i]^b[i];return different==0;
    }
    static async Task ReadExactly(Stream stream,byte[] buffer,CancellationToken token){
      int pos=0;while(pos<buffer.Length){int n=await stream.ReadAsync(buffer,pos,buffer.Length-pos,token).ConfigureAwait(false);if(n==0)throw new EndOfStreamException();pos+=n;}
    }
    static async Task<Dictionary<string,string>> ReadHeaders(Stream stream,int port,CancellationToken token){
      var bytes=new List<byte>();var b=new byte[1];bool ended=false;
      while(bytes.Count<8192){await ReadExactly(stream,b,token).ConfigureAwait(false);bytes.Add(b[0]);int n=bytes.Count;if(n>=4&&bytes[n-4]==13&&bytes[n-3]==10&&bytes[n-2]==13&&bytes[n-1]==10){ended=true;break;}}
      if(!ended)throw new InvalidDataException("HTTP header limit");
      string[] lines=Encoding.ASCII.GetString(bytes.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None);
      if(lines[0]!="POST /jsonrpc HTTP/1.1"&&lines[0]!="POST /jsonrpc HTTP/1.0")throw new InvalidDataException("Only JSON-RPC POST is accepted");
      var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
      foreach(string line in lines.Skip(1).Where(x=>x.Length>0)){
        int colon=line.IndexOf(':');if(colon<1)throw new InvalidDataException("Invalid HTTP header");
        string name=line.Substring(0,colon);if(!Regex.IsMatch(name,@"^[A-Za-z0-9-]+$")||headers.ContainsKey(name))throw new InvalidDataException("Duplicate or invalid HTTP header");
        headers.Add(name,line.Substring(colon+1).Trim());
      }
      if(headers.ContainsKey("Transfer-Encoding")||headers.ContainsKey("Expect"))throw new InvalidDataException("Unsupported HTTP framing");
      return headers;
    }
    static async Task Reply(Stream stream,int status,object result,CancellationToken token){
      byte[] body=Encoding.UTF8.GetBytes(J.Encode(result));
      if(body.Length>Limit){status=413;body=Encoding.UTF8.GetBytes("{\"error\":\"response too large\"}");}
      var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+status+" Response\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n\r\n");
      // Send header and body together. A bounded request body has already
      // been drained before policy rejection, so close cannot reset unread data.
      byte[] message=new byte[header.Length+body.Length];Buffer.BlockCopy(header,0,message,0,header.Length);Buffer.BlockCopy(body,0,message,header.Length,body.Length);
      await stream.WriteAsync(message,0,message.Length,token).ConfigureAwait(false);await stream.FlushAsync(token).ConfigureAwait(false);
    }
    async Task Serve(TcpClient client,int port,CancellationToken cancellation){
      using(client)using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancellation)){
        deadline.CancelAfter(20000);
        using(deadline.Token.Register(client.Close)){
          try{
            if(!IPAddress.IsLoopback(((IPEndPoint)client.Client.RemoteEndPoint).Address))return;
            var stream=client.GetStream();Dictionary<string,string> headers=null;int code=200;
            try{headers=await ReadHeaders(stream,port,deadline.Token).ConfigureAwait(false);}catch(UnauthorizedAccessException){code=403;}catch(InvalidDataException){code=400;}
            if(code!=200){await Reply(stream,code,J.Obj("error","Invalid local RPC request"),deadline.Token).ConfigureAwait(false);return;}
            string length;int size;
            if(!headers.TryGetValue("Content-Length",out length)||!Int32.TryParse(length,NumberStyles.None,CultureInfo.InvariantCulture,out size)||size<1||size>Limit){await Reply(stream,400,J.Obj("error","Invalid content length"),deadline.Token).ConfigureAwait(false);return;}
            var bytes=new byte[size];await ReadExactly(stream,bytes,deadline.Token).ConfigureAwait(false);
            string host,type;
            if(!headers.TryGetValue("Host",out host)||(host!="127.0.0.1:"+port&&host!="localhost:"+port)||headers.ContainsKey("Origin")){
              await Reply(stream,403,J.Obj("error","Invalid local RPC host or origin"),deadline.Token).ConfigureAwait(false);return;
            }
            if(!headers.TryGetValue("Content-Type",out type)||!type.Split(';')[0].Trim().Equals("application/json",StringComparison.OrdinalIgnoreCase)){
              await Reply(stream,400,J.Obj("error","Use application/json"),deadline.Token).ConfigureAwait(false);return;
            }
            string key;lock(gate)key=secret;
            deadline.Token.ThrowIfCancellationRequested();
            object request=null;try{request=J.Decode(new UTF8Encoding(false,true).GetString(bytes));}catch{}
            object id=J.Get(request,"id"),result;
            if(!(request is Dictionary<string,object>)||J.Str(request,"jsonrpc")!="2.0"||!J.Map(request).ContainsKey("id")||!(id==null||id is string||id is int||id is long||id is decimal))result=Failure(null,-32600,"Invalid request");
            else{
              try{deadline.Token.ThrowIfCancellationRequested();object value=await Dispatch(J.Str(request,"method"),J.Get(request,"params"),key,deadline.Token).ConfigureAwait(false);result=J.Obj("jsonrpc","2.0","id",id,"result",value);}
              catch(RpcError e){result=Failure(id,e.Code,e.Message);}
              catch(Exception){result=Failure(id,1,"Baran refused the operation");}
            }
            await Reply(stream,200,result,deadline.Token).ConfigureAwait(false);
          }catch(Exception){}
        }
      }
    }
    static object Failure(object id,int code,string message){return J.Obj("jsonrpc","2.0","id",id,"error",J.Obj("code",code,"message",message));}
    sealed class RpcError:Exception{public readonly int Code;public RpcError(int code,string message):base(message){Code=code;}}
    static object[] ArrayOf(object raw){if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new RpcError(-32602,"Invalid params");return J.List(raw);}
    async Task<object> Dispatch(string method,object raw,string key,CancellationToken token,bool nested=false){
      object[] args=ArrayOf(raw);
      if(method=="system.multicall"&&!nested){
        if(args.Length!=1)throw new RpcError(-32602,"Invalid multicall");
        var calls=ArrayOf(args[0]);if(calls.Length>16)throw new RpcError(-32602,"Multicall limit is 16");
        // Preflight every nested token before allowing any operation.
        foreach(var call in calls){var p=ArrayOf(J.Get(call,"params"));if(p.Length<1||!Equal(p[0] as string,"token:"+key))throw new RpcError(1,"Unauthorized");}
        var results=new List<object>();
        foreach(var call in calls){
          token.ThrowIfCancellationRequested();
          try{results.Add(new[]{await Dispatch(J.Str(call,"methodName"),J.Get(call,"params"),key,token,true).ConfigureAwait(false)});}
          catch(RpcError e){results.Add(J.Obj("code",e.Code,"message",e.Message));}catch(Exception){results.Add(J.Obj("code",1,"message","Baran refused the operation"));}
        }
        return results.ToArray();
      }
      if(args.Length<1||!Equal(args[0] as string,"token:"+key))throw new RpcError(1,"Unauthorized");
      token.ThrowIfCancellationRequested();args=args.Skip(1).ToArray();
      switch(method){
        case "aria2.getVersion":if(args.Length!=0)break;return J.Obj("version",core.Version,"enabledFeatures",new[]{"Baran-Native-Compatibility"});
        case "aria2.getGlobalStat":if(args.Length!=0)break;return core.RpcGlobal();
        case "aria2.tellStatus":if(args.Length<1||args.Length>2)break;return Select(core.RpcFind(Convert.ToString(args[0])),args.Length==2?args[1]:null);
        case "aria2.tellActive":if(args.Length>1)break;return core.RpcRows().Where(r=>J.Str(r,"status")=="active").Take(100).Select(r=>Select(r,args.Length==1?args[0]:null)).ToArray();
        case "aria2.tellWaiting":case "aria2.tellStopped":{
          if(args.Length<2||args.Length>3)break;
          int offset,count;if(!Int32.TryParse(Convert.ToString(args[0]),out offset)||!Int32.TryParse(Convert.ToString(args[1]),out count)||count<0||count>100)break;
          var rows=core.RpcRows().Where(r=>method=="aria2.tellWaiting"?new[]{"waiting","paused"}.Contains(J.Str(r,"status")):new[]{"complete","error","removed"}.Contains(J.Str(r,"status"))).ToArray();
          int start=offset<0?Math.Max(0,rows.Length+offset):Math.Min(offset,rows.Length);
          var subset=offset<0?rows.Take(start+1).Reverse().Take(count):rows.Skip(start).Take(count);
          return subset.Select(r=>Select(r,args.Length==3?args[2]:null)).ToArray();
        }
        case "aria2.addUri":{
          if(args.Length<1||args.Length>2)break;var uris=ArrayOf(args[0]);if(uris.Length!=1||!(uris[0] is string))break;
          var options=args.Length==2?args[1]:J.Obj();
          if(!(options is Dictionary<string,object>)||J.Map(options).Keys.Any(k=>!new[]{"out","checksum","max-connection-per-server","split"}.Contains(k)))throw new RpcError(-32602,"Unsupported option");
          var uri=J.Url(Convert.ToString(uris[0]));
          string checksum=J.Str(options,"checksum"),hash="";
          if(checksum.Length>0){if(!Regex.IsMatch(checksum,@"^sha-256=[a-fA-F0-9]{64}$"))throw new RpcError(-32602,"Only SHA-256 checksum is accepted");hash=checksum.Substring(8).ToLowerInvariant();}
          long connections=J.Num(options,"split",J.Num(options,"max-connection-per-server",0));
          if(connections<0||connections>32)break;
          var input=J.Obj("url",uri.AbsoluteUri,"kind","http","expectedSha256",hash);
          if(J.Str(options,"out").Length>0)input["fileName"]=J.SafeName(J.Str(options,"out"));
          if(connections>0)input["connections"]=connections;
          return core.RpcAdd(input,false);
        }
        case "aria2.addTorrent":{
          if(args.Length!=1||!(args[0] is string))break;
          string data=(string)args[0];if(data.Length>Limit||data.Length==0)break;byte[] bytes;
          try{bytes=Convert.FromBase64String(data);}catch{throw new RpcError(-32602,"Invalid torrent data");}
          if(bytes.Length==0||bytes[0]!=(byte)'d')break;
          return core.RpcAdd(J.Obj("data",data,"name","Torrent"),true);
        }
        case "aria2.pause":case "aria2.forcePause":case "aria2.unpause":{
          if(args.Length!=1)break;string gid=Convert.ToString(args[0]);await core.RpcControl(gid,method!="aria2.unpause",token).ConfigureAwait(false);return gid;
        }
        case "system.listMethods":if(args.Length!=0)break;return new[]{"aria2.getVersion","aria2.getGlobalStat","aria2.tellStatus","aria2.tellActive","aria2.tellWaiting","aria2.tellStopped","aria2.addUri","aria2.addTorrent","aria2.pause","aria2.forcePause","aria2.unpause","system.listMethods","system.multicall"};
        default:throw new RpcError(-32601,"Unsupported method");
      }
      throw new RpcError(-32602,"Invalid params");
    }
    static object Select(object row,object keys){
      if(keys==null)return row;var selected=ArrayOf(keys);if(selected.Length>32||selected.Any(x=>!(x is string)))throw new RpcError(-32602,"Invalid status fields");
      var set=new HashSet<string>(selected.Cast<string>(),StringComparer.Ordinal);return J.Map(row).Where(x=>set.Contains(x.Key)).ToDictionary(x=>x.Key,x=>x.Value);
    }
    public static string Gid(string id){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id)),0,8).Replace("-","").ToLowerInvariant();}
    public static string Phase(object row){
      switch(J.Str(row,"status")){case "connecting":case "downloading":case "verifying":return "active";case "queued":return "waiting";case "paused":return "paused";case "completed":return "complete";case "canceled":return "removed";default:return "error";}
    }
    public static Dictionary<string,object> Row(object row){
      string phase=Phase(row),gid=Gid(J.Str(row,"id"));
      Func<string,string> number=k=>Math.Max(0,J.Num(row,k)).ToString(CultureInfo.InvariantCulture);
      string total=number("size"),done=number("downloaded");
      return J.Obj("gid",gid,"status",phase,"totalLength",total,"completedLength",done,"downloadSpeed",number("speed"),"uploadSpeed","0","uploadLength","0","connections",number("connections"),"errorCode",phase=="error"?"1":"0","errorMessage",phase=="error"?"Download failed; see Baran":"", "files",new[]{J.Obj("index","1","path",J.SafeName(J.Str(row,"fileName",J.Str(row,"name"))),"length",total,"completedLength",done,"selected","true","uris",new object[0])});
    }
  }
}
