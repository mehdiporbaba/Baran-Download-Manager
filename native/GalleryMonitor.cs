using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Opt-in public subscriptions. New links are reviewed in the Inbox; this
  // component never starts a download or uses a saved browser session.
  public sealed class GalleryMonitor {
    readonly object gate=new object();
    readonly SemaphoreSlim operation=new SemaphoreSlim(1,1);
    readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly Func<string,CancellationToken,Task<Dictionary<string,object>[]>> inspect;
    readonly Func<Dictionary<string,object>[],int> collect;
    readonly Func<bool> allowed;
    readonly Media media;
    readonly string path;readonly Func<long> now;
    readonly List<Dictionary<string,object>> watches=new List<Dictionary<string,object>>();
    Task work;bool closed;string loadError="";
    static readonly byte[] entropy=Encoding.UTF8.GetBytes("Baran.public-gallery-watch.v1");

    public GalleryMonitor(StateStore store,Media media,Func<Dictionary<string,object>[],int> collect,Func<bool> allowed)
      :this(store.Root,media.PublicGalleryFiles,collect,allowed){this.media=media;}
    // The delegate overload supports a deterministic provider fixture without
    // making any public request or changing an installed gallery helper.
    public GalleryMonitor(string root,Func<string,CancellationToken,Task<Dictionary<string,object>[]>> inspect,Func<Dictionary<string,object>[],int> collect,Func<bool> allowed,Func<long> clock=null){
      now=clock??new Func<long>(J.Now);this.inspect=inspect;this.collect=collect;this.allowed=allowed;path=Path.Combine(root,"gallery-watches.json");
      if(!File.Exists(path))return;
      try{
      // 16 subscriptions can retain 80,000 SHA-256 identities. The bound also
      // includes JSON and the base64 DPAPI envelope, so valid state can reopen.
      if(new FileInfo(path).Length>12*1024*1024)throw new InvalidDataException("Gallery subscription state is too large");
      var doc=J.Decode(File.ReadAllText(path));
      if(J.Num(doc,"version")!=1)throw new InvalidDataException("Unsupported gallery subscription version");
      byte[] plain=ProtectedData.Unprotect(Convert.FromBase64String(J.Str(doc,"protected")),entropy,DataProtectionScope.CurrentUser);
      var rows=J.List(J.Decode(Encoding.UTF8.GetString(plain)));
      if(rows.Length>16)throw new InvalidDataException("Gallery subscription limit exceeded");
      var ids=new HashSet<string>();
      foreach(var value in rows){
        var row=new Dictionary<string,object>(J.Map(value));string id=J.Str(row,"id");
        if(!System.Text.RegularExpressions.Regex.IsMatch(id,"^[a-f0-9]{32}$")||!ids.Add(id))throw new InvalidDataException("Invalid gallery subscription ID");
        row["url"]=PublicUrl(J.Str(row,"url"));
        row["intervalMinutes"]=Interval(row);
        row["seen"]=Keys(J.Get(row,"seen"));
        row["nextCheck"]=Math.Max(now()+60000,J.Num(row,"nextCheck"));
        watches.Add(row);
      }
      }catch(Exception){watches.Clear();loadError="Gallery subscriptions could not be opened for this Windows user. The saved file has been preserved.";}
    }
    public static string PublicUrl(string input){
      var url=J.Url(input);
      System.Net.IPAddress address;
      if(url.Scheme!="https"||url.Query.Length!=0||url.IsLoopback||url.Host.IndexOf('.')<1||System.Net.IPAddress.TryParse(url.Host,out address)||url.Host.EndsWith(".local",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Subscriptions require a public HTTPS gallery URL without query credentials");
      return url.AbsoluteUri;
    }
    static long Interval(object value){long minutes=J.Num(value,"intervalMinutes",60);if(minutes<15||minutes>1440)throw new ArgumentException("Gallery interval must be between 15 and 1440 minutes");return minutes;}
    static string[] Keys(object input){
      var values=J.List(input).Select(Convert.ToString).ToArray();
      if(values.Length>5000||values.Any(k=>!System.Text.RegularExpressions.Regex.IsMatch(k??"","^[a-f0-9]{64}$")))throw new InvalidDataException("Invalid gallery identity history");
      return values.Distinct().ToArray();
    }
    void Save(){
      byte[] plain=Encoding.UTF8.GetBytes(J.Encode(watches.ToArray()));
      J.Atomic(path,J.Obj("version",1,"protected",Convert.ToBase64String(ProtectedData.Protect(plain,entropy,DataProtectionScope.CurrentUser))));
    }
    public object[] Status(){lock(gate){if(loadError.Length>0)throw new InvalidDataException(loadError);return watches.Select(row=>(object)J.Obj("id",J.Str(row,"id"),"url",J.Str(row,"url"),"enabled",J.Bool(row,"enabled"),"intervalMinutes",J.Num(row,"intervalMinutes"),"lastCheck",J.Num(row,"lastCheck"),"nextCheck",J.Num(row,"nextCheck"),"added",J.Num(row,"added"),"known",Keys(J.Get(row,"seen")).Length,"error",J.Str(row,"error"))).ToArray();}}
    public object Add(object seed,object input){
      if(!J.Bool(input,"confirm"))throw new InvalidOperationException("Confirm periodic public gallery checks");
      string url=PublicUrl(J.Str(seed,"url"));long interval=Interval(input);string[] seen=Keys(J.Get(seed,"seen"));
      lock(gate){
        if(loadError.Length>0)throw new InvalidDataException(loadError);
        if(closed)throw new ObjectDisposedException("Gallery monitor");
        if(watches.Count>=16||watches.Any(w=>J.Str(w,"url")==url))throw new InvalidOperationException("This gallery is already monitored or the 16-gallery limit was reached");
        watches.Add(J.Obj("id",Guid.NewGuid().ToString("N"),"url",url,"enabled",true,"intervalMinutes",interval,"seen",seen,"lastCheck",now(),"nextCheck",now()+interval*60000,"added",0,"error",""));
        Save();return Status();
      }
    }
    public async Task<object> Command(string action,object input){
      if(action=="list")return Status();
      if(action=="add"){
        if(media==null)throw new InvalidOperationException("Gallery preview is unavailable");
        return Add(media.GalleryWatchSeed(J.Str(input,"previewId")),input);
      }
      string id=J.Str(input,"id");
      if(action=="check"){await Check(id,true).ConfigureAwait(false);return Status();}
      await operation.WaitAsync(stop.Token).ConfigureAwait(false);
      try{lock(gate){
        var row=watches.FirstOrDefault(w=>J.Str(w,"id")==id);if(row==null)throw new ArgumentException("Unknown gallery subscription");
        if(action=="remove")watches.Remove(row);
        else if(action=="enabled"){
          if(J.Bool(input,"enabled")&&!J.Bool(input,"confirm"))throw new InvalidOperationException("Confirm periodic public gallery checks");
          row["enabled"]=J.Bool(input,"enabled");row["nextCheck"]=now()+Interval(row)*60000;
        }else throw new ArgumentException("Unknown gallery subscription operation");
        Save();return Status();
      }}finally{operation.Release();}
    }
    public void Tick(){lock(gate){
      if(closed||loadError.Length>0||!allowed()||(work!=null&&!work.IsCompleted))return;
      var row=watches.FirstOrDefault(w=>J.Bool(w,"enabled")&&J.Num(w,"nextCheck")<=now());if(row==null)return;
      string id=J.Str(row,"id");work=Task.Run(async()=>{try{await Check(id,false).ConfigureAwait(false);}catch(OperationCanceledException){}catch(Exception){}});
    }}
    async Task Check(string id,bool manual){
      await operation.WaitAsync(stop.Token).ConfigureAwait(false);
      Dictionary<string,object> row=null;
      try{
        lock(gate){
          row=watches.FirstOrDefault(w=>J.Str(w,"id")==id);
          if(closed||row==null)throw new InvalidOperationException("Gallery monitor is stopped or missing");
          if(!allowed())throw new InvalidOperationException("Gallery checks are paused for the current network configuration");
          // Explicit checks still share a one-minute host backoff.
          if(manual&&now()-J.Num(row,"lastCheck")<60000)throw new InvalidOperationException("Wait a minute before checking this gallery again");
          row["lastCheck"]=now();row["nextCheck"]=now()+Interval(row)*60000;row["error"]="";Save();
        }
        var files=await inspect(J.Str(row,"url"),stop.Token).ConfigureAwait(false);
        if(files.Length>100)throw new InvalidDataException("Gallery result exceeds the preview limit");
        var known=new HashSet<string>(Keys(J.Get(row,"seen")));
        Keys(files.Select(file=>(object)J.Str(file,"galleryKey")).ToArray());
        var fresh=files.GroupBy(file=>J.Str(file,"galleryKey")).Select(group=>group.First()).Where(file=>!known.Contains(J.Str(file,"galleryKey"))).ToArray();
        if(known.Count+fresh.Length>5000)throw new InvalidOperationException("Gallery identity limit reached; create a new subscription to reset it");
        stop.Token.ThrowIfCancellationRequested();
        if(!allowed())throw new InvalidOperationException("Gallery route changed during inspection");
        int added=fresh.Length==0?0:collect(fresh);
        lock(gate){
          foreach(var file in fresh)known.Add(J.Str(file,"galleryKey"));
          row["seen"]=known.ToArray();row["added"]=J.Num(row,"added")+added;row["error"]="";Save();
        }
      }catch(OperationCanceledException){throw;}
      catch(Exception){
        if(row!=null)lock(gate){row["error"]="The gallery check failed. Review the public URL and helper settings, then check again.";Save();}
        if(manual)throw;
      }finally{operation.Release();}
    }
    public async Task Stop(){Task pending;lock(gate){if(closed)return;closed=true;stop.Cancel();pending=work;}if(pending!=null)await pending.ConfigureAwait(false);await operation.WaitAsync().ConfigureAwait(false);operation.Release();}
  }
}
