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
  // Local bounded event history. Network workers enqueue sanitized records;
  // a single background writer owns rotation and all disk writes.
  public sealed class Diagnostics : IDisposable {
    public const int MaxFileBytes=2*1024*1024, MaxFiles=5, MaxLineBytes=8192, MaxQueue=1024;
    readonly string folder;
    readonly object queueGate=new object(), ioGate=new object();
    readonly Queue<Pending> pending=new Queue<Pending>();
    readonly AutoResetEvent signal=new AutoResetEvent(false);
    readonly AsyncLocal<string> task=new AsyncLocal<string>();
    readonly Task worker;
    FileStream output;
    long enqueued, completed, dropped, failures;
    bool stopping;
    sealed class Pending { public long Sequence; public byte[] Bytes; }
    sealed class Context : IDisposable {
      Diagnostics owner; readonly string previous;
      public Context(Diagnostics value,string before){owner=value;previous=before;}
      public void Dispose(){var current=Interlocked.Exchange(ref owner,null);if(current!=null)current.task.Value=previous;}
    }
    public string SessionId { get; private set; }
    public string CurrentTaskId { get { return task.Value; } }
    public IDisposable Scope(string taskId){string before=task.Value;task.Value=Identifier(taskId);return new Context(this,before);}

    public Diagnostics(string profile){
      folder=Path.Combine(Path.GetFullPath(profile),"diagnostics");
      SessionId=Guid.NewGuid().ToString("N");
      worker=Task.Factory.StartNew(WriteLoop,CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    static readonly HashSet<string> NumberKeys=Keys("rangeStart rangeEnd contentLength elapsedMs connections size downloaded attempt retryDelayMs timeout redirectHop redirects bytes received added duplicates rejected offset expectedSize totalBytes length start end durationMs statusCode maxConnections queueDepth chunkBytes limit port retries parts speedLimit maxConcurrent bodyIdleSeconds speed epoch");
    static readonly HashSet<string> BoolKeys=Keys("etagPresent lastModifiedPresent vpn fusion vpnEnabled fusionEnabled hasCookie hasAuthorization hasReferer hasUserAgent hasETag strongETag hasLastModified resumable headersPresent sameOrigin headersPreserved complete success paused canceled browserStream requiresBrowser unknownLength rangeRequested hasSession proxyEnabled proxyLoopback interfaceSelected validChecksum hasExpectedHash htmlResponse");
    static readonly HashSet<string> TextKeys=Keys("phase method status contentRange contentType encoding contentEncoding proxyMode kind action state reason networkMode decision stage transport errorCode validator protocol httpVersion version osVersion runtime buildId");
    static readonly HashSet<string> UrlKeys=Keys("url from to fromUrl toUrl requestUrl finalUrl sourceUrl");
    static readonly HashSet<string> IdKeys=Keys("requestId parentId buildId");
    static readonly HashSet<string> HashKeys=Keys("route routeId siteRule fileName filePath proxyEndpoint");
    static HashSet<string> Keys(string values){return new HashSet<string>(values.Split(' '),StringComparer.OrdinalIgnoreCase);}
    static string Identifier(string value){return String.IsNullOrEmpty(value)?null:Regex.IsMatch(value,@"\A[A-Za-z0-9_.-]{1,80}\z")?value:"id-"+Fingerprint(value);}
    static string Fingerprint(string value){using(var sha=SHA256.Create()){return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value??""))).Replace("-","").ToLowerInvariant().Substring(0,20);}}
    static string Limit(string text,int maximum){return text.Length<=maximum?text:text.Substring(0,maximum)+"…";}
    static bool Numeric(object value){return value is byte||value is short||value is int||value is long||value is uint||value is ulong||value is float||value is double||value is decimal;}
    public static object Url(string value){
      Uri uri;
      if(String.IsNullOrEmpty(value)||value.Length>8192||!Uri.TryCreate(value,UriKind.Absolute,out uri)||!new[]{"http","https","ftp","ftps"}.Contains(uri.Scheme))return J.Obj("invalid",true);
      IPAddress address;string host=uri.IdnHost;
      bool numeric=IPAddress.TryParse(host.Trim('[',']'),out address);
      if(numeric)host="[address]";
      else if(host.IndexOf('.')<0)host="[local-host]";
      string origin=uri.Scheme+"://"+host+(uri.IsDefaultPort?"":":"+uri.Port.ToString(CultureInfo.InvariantCulture));
      return J.Obj("origin",origin,"pathHash",Fingerprint(uri.AbsolutePath),"urlHash",Fingerprint(value),"hasQuery",uri.Query.Length>0);
    }
    public static string SanitizeText(string value){
      string text=Limit(value??"",4096);
      // Error reasons can contain quoted JSON, multiword paths or entire
      // credential headers. Once such a value begins, discard its remaining
      // text rather than guessing where a quoted/space-containing value ends.
      var secret=Regex.Match(text,@"(?i)\b(?:cookie|set-cookie|authorization|proxy-authorization|password|passwd|secret|token|access_token|refresh_token|api[_-]?key|_wpnonce|_ajax_nonce|session|sessionid)\b[""']?\s*[:=]");
      if(secret.Success)text=text.Substring(0,secret.Index)+"[sensitive details removed]";
      text=Regex.Replace(text,@"(?i)\b(?:https?|ftps?)://[^\r\n]*",m=>J.Str(Url(Regex.Match(m.Value,@"^[^\s<>""']+").Value),"origin","[url]")+"/[redacted]");
      text=Regex.Replace(text,@"(?im)(?:\b[A-Z]:[\\/]|\\\\)[^\r\n]*","[local path]");
      text=Regex.Replace(text,@"(?m)(?:^|(?<=[\s""']))/[^\r\n]*","[path]");
      text=Regex.Replace(text,@"\?[^\r\n]*","?[redacted]");
      text=Regex.Replace(text,@"(?i)\bcpsess[0-9]+\b","[panel session]");
      text=Regex.Replace(text,@"(?i)\b(?:Bearer|Basic)\s+\S+","[authorization removed]");
      text=Regex.Replace(text,@"[A-Za-z0-9_+/-]{32,}={0,2}","[opaque value]");
      text=Regex.Replace(text,@"[\x00-\x1f\x7f]"," ");
      return Limit(text,384);
    }
    static Dictionary<string,object> Fields(object value){
      var source=value as IDictionary<string,object>;var result=new Dictionary<string,object>();
      if(source==null)return result;
      foreach(var pair in source.Take(48)){
        string key=pair.Key;object data=pair.Value;
        if(UrlKeys.Contains(key)&&data is string)result[key]=Url((string)data);
        else if(IdKeys.Contains(key)&&data is string)result[key]=Identifier((string)data);
        else if(HashKeys.Contains(key)&&data is string)result[key+"Hash"]=Fingerprint(Limit((string)data,8192));
        else if(NumberKeys.Contains(key)&&Numeric(data)){
          double number=Convert.ToDouble(data,CultureInfo.InvariantCulture);
          if(!Double.IsInfinity(number)&&!Double.IsNaN(number))result[key]=data;
        }
        else if(BoolKeys.Contains(key)&&data is bool)result[key]=data;
        else if(TextKeys.Contains(key)){
          if(data is string)result[key]=SanitizeText((string)data);
          else if(key.Equals("status",StringComparison.OrdinalIgnoreCase)&&Numeric(data))result[key]=data;
        }
      }
      return result;
    }
    public void Log(string component,string name,string level,string taskId,object fields=null){
      try{Record(component,name,level,taskId,Fields(fields));}catch{Interlocked.Increment(ref failures);}
    }
    public void Error(string component,string name,string taskId,Exception error,object fields=null){
      try{
      var safe=Fields(fields);var chain=new List<object>();var seen=new HashSet<Exception>();
      for(var current=error;current!=null&&chain.Count<6&&seen.Add(current);current=current.InnerException){
        var row=J.Obj("type",Identifier(current.GetType().FullName),"hresult",current.HResult);
        var web=current as WebException;var socket=current as SocketException;
        if(web!=null)row["webStatus"]=web.Status.ToString();
        if(socket!=null){row["socketCode"]=socket.SocketErrorCode.ToString();row["nativeCode"]=socket.NativeErrorCode;}
        // Exception.Message/ToString/Data can contain URLs, credentials or body
        // text. Event fields and typed error codes carry the diagnosis instead.
        chain.Add(row);
      }
      safe["exceptions"]=chain.ToArray();Record(component,name,"error",taskId,safe);
      }catch{Interlocked.Increment(ref failures);}
    }
    void Record(string component,string name,string level,string taskId,Dictionary<string,object> fields){
      try{
        lock(queueGate){
          if(stopping)return;
          if(pending.Count>=MaxQueue){dropped++;return;}
          string severity=new[]{"debug","info","warn","error"}.Contains(level)?level:"info";
          long sequence=enqueued+1;
          var record=J.Obj("schema",1,"utc",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture),"epoch",J.Now(),"sessionId",SessionId,"sequence",sequence,
            "component",Identifier(component),"event",Identifier(name),"level",severity,"taskId",Identifier(taskId??CurrentTaskId),"fields",fields);
          byte[] bytes=Encoding.UTF8.GetBytes(J.Encode(record)+"\n");
          if(bytes.Length>MaxLineBytes){record["fields"]=J.Obj("truncated",true);bytes=Encoding.UTF8.GetBytes(J.Encode(record)+"\n");}
          pending.Enqueue(new Pending{Sequence=sequence,Bytes=bytes});enqueued=sequence;signal.Set();
        }
      }catch{Interlocked.Increment(ref failures);}
    }
    string FileName(int index){return Path.Combine(folder,index==0?"events.jsonl":"events."+index+".jsonl");}
    void Open(){
      if(output!=null)return;
      Directory.CreateDirectory(folder);
      for(int n=0;n<MaxFiles;n++)if(File.Exists(FileName(n))&&new FileInfo(FileName(n)).Length>MaxFileBytes)File.Delete(FileName(n));
      output=new FileStream(FileName(0),FileMode.Append,FileAccess.Write,FileShare.Read|FileShare.Delete);
    }
    void Write(Pending item){
      lock(ioGate){
        Open();
        if(output.Length+item.Bytes.Length>MaxFileBytes){
          output.Dispose();output=null;
          if(File.Exists(FileName(MaxFiles-1)))File.Delete(FileName(MaxFiles-1));
          for(int n=MaxFiles-2;n>=0;n--)if(File.Exists(FileName(n)))File.Move(FileName(n),FileName(n+1));
          Open();
        }
        output.Write(item.Bytes,0,item.Bytes.Length);
      }
    }
    void WriteLoop(){
      try{
        for(;;){
          Pending item=null;
          lock(queueGate){if(pending.Count>0)item=pending.Dequeue();else if(stopping)break;}
          if(item==null){lock(ioGate){try{if(output!=null)output.Flush();}catch{Interlocked.Increment(ref failures);try{output.Dispose();}catch{}output=null;}}signal.WaitOne(1000);continue;}
          try{Write(item);}catch{Interlocked.Increment(ref failures);lock(ioGate){if(output!=null){try{output.Dispose();}catch{}output=null;}}}
          finally{lock(queueGate){completed=item.Sequence;Monitor.PulseAll(queueGate);}}
        }
      }finally{lock(ioGate){if(output!=null){try{output.Dispose();}catch{}output=null;}}}
    }
    public bool Flush(int timeoutMs=10000){
      long target;var deadline=DateTime.UtcNow.AddMilliseconds(Math.Max(0,Math.Min(30000,timeoutMs)));
      lock(queueGate){target=enqueued;while(completed<target){int left=(int)(deadline-DateTime.UtcNow).TotalMilliseconds;if(left<=0)return false;Monitor.Wait(queueGate,left);}}
      lock(ioGate){try{if(output!=null)output.Flush();}catch{Interlocked.Increment(ref failures);return false;}}
      return true;
    }
    static object Settings(object value){
      var map=J.Map(value);var result=new Dictionary<string,object>();
      foreach(string name in new[]{"connections","maxConcurrent","bodyIdleSeconds","speedLimit","maxConnections"}){
        object field=J.Get(map,name);if(Numeric(field))result[name]=field;
      }
      string mode=J.Str(map,"proxyMode");if(new[]{"system","direct","manual","none","auto"}.Contains(mode))result["proxyMode"]=mode;
      result["vpnConfigured"]=J.Str(map,"vpnInterfaceId").Length>0;
      result["fusionEnabled"]=J.Bool(map,"fusionEnabled");
      result["siteRuleCount"]=J.List(J.Get(map,"siteRules")).Length;
      return result;
    }
    public object Export(string path,string appVersion,object settings,string taskId=null){
      string target=Path.GetFullPath(path);
      string selected=Identifier(taskId);
      if(target.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("Choose a location outside the diagnostic log folder");
      if(!Flush())throw new IOException("Diagnostic log flush timed out");
      Directory.CreateDirectory(Path.GetDirectoryName(target));
      string temporary=target+"."+Guid.NewGuid().ToString("N")+".tmp";long count=0,skipped=0;
      try{
        using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        using(var writer=new StreamWriter(stream,new UTF8Encoding(false))){
          writer.WriteLine(J.Encode(J.Obj("schema",1,"kind","manifest","utc",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture),
            "appVersion",Identifier(appVersion),"buildId",typeof(Diagnostics).Assembly.ManifestModule.ModuleVersionId.ToString("D"),"sessionId",SessionId,"selectedTaskId",Identifier(taskId),
            "environment",J.Obj("os",Environment.OSVersion.Version.ToString(),"platform",Environment.OSVersion.Platform.ToString(),"clr",Environment.Version.ToString(),"process64Bit",Environment.Is64BitProcess),
            "settings",Settings(settings),"retention",J.Obj("files",MaxFiles,"bytesPerFile",MaxFileBytes),
            "dropped",Interlocked.Read(ref dropped),"writeFailures",Interlocked.Read(ref failures))));
          lock(ioGate){
            if(output!=null)output.Flush();
            for(int n=MaxFiles-1;n>=0;n--){
              string file=FileName(n);if(!File.Exists(file)||new FileInfo(file).Length>MaxFileBytes)continue;
              using(var input=new StreamReader(new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete),Encoding.UTF8)){
                string line;while((line=input.ReadLine())!=null){
                  if(line.Length==0||Encoding.UTF8.GetByteCount(line)>MaxLineBytes){skipped++;continue;}
                  // A power loss can leave a partial final line. Keep the export
                  // parseable and report the omitted record without replaying it.
                  try{
                    var record=J.Decode(line);
                    if(J.Num(record,"schema")!=1){skipped++;continue;}
                    if(selected!=null&&J.Str(record,"taskId")!=selected)continue;
                  }
                  catch{skipped++;continue;}
                  writer.WriteLine(line);count++;
                }
              }
            }
          }
          writer.Flush();stream.Flush(true);
        }
        long length=new FileInfo(temporary).Length;
        if(File.Exists(target))File.Replace(temporary,target,null);else File.Move(temporary,target);
        return J.Obj("events",count,"bytes",length,"skipped",skipped,"dropped",Interlocked.Read(ref dropped),"writeFailures",Interlocked.Read(ref failures));
      }finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    public void Dispose(){lock(queueGate){if(stopping)return;stopping=true;signal.Set();}try{if(worker.Wait(10000))signal.Dispose();}catch{Interlocked.Increment(ref failures);}}
  }
}
