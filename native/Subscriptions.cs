using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace Baran {
  public sealed class FeedRule {
    public string Id,Name,Url,Include,Exclude,QueueId;
    public bool Enabled;
    public int Interval;
    public static FeedRule Parse(object value) {
      string id=J.Str(value,"id"),name=J.Str(value,"name").Trim(),include=J.Str(value,"include").Trim(),exclude=J.Str(value,"exclude").Trim(),queue=J.Str(value,"queueId","main");
      bool enabled=J.Bool(value,"enabled");
      long interval=J.Num(value,"interval",30);
      if(!Regex.IsMatch(id,@"^[A-Za-z0-9_-]{1,48}$")||name.Length==0||name.Length>100||include.Length>200||exclude.Length>200||(enabled&&include.Length==0)||interval<15||interval>1440||!Regex.IsMatch(queue,@"^[A-Za-z0-9_-]{1,48}$"))throw new ArgumentException("Invalid feed rule; enabled rules require an include phrase and interval 15–1440 minutes");
      return new FeedRule{Id=id,Name=name,Url=J.Url(J.Str(value,"url")).AbsoluteUri,Include=include,Exclude=exclude,QueueId=queue,Enabled=enabled,Interval=(int)interval};
    }
    public static FeedRule[] ParseAll(object raw) {
      if(!(raw is object[])&&!(raw is System.Collections.ArrayList))throw new ArgumentException("Expected feed list");
      var values=J.List(raw);if(values.Length>32)throw new ArgumentException("At most 32 feed rules");
      var rules=values.Select(Parse).ToArray();
      if(rules.Select(r=>r.Id).Distinct().Count()!=rules.Length)throw new ArgumentException("Duplicate feed rule");
      return rules;
    }
    public object Export(){return J.Obj("id",Id,"name",Name,"url",Url,"include",Include,"exclude",Exclude,"queueId",QueueId,"enabled",Enabled,"interval",Interval);}
    public bool Matches(string title){return Enabled&&title.IndexOf(Include,StringComparison.OrdinalIgnoreCase)>=0&&(Exclude.Length==0||title.IndexOf(Exclude,StringComparison.OrdinalIgnoreCase)<0);}
  }
  public sealed class TorrentWatch {
    public string Folder,QueueId;public bool Enabled;
    public object Export(){return J.Obj("folder",Folder,"queueId",QueueId,"enabled",Enabled);}
    public static TorrentWatch Parse(object value) {
      string folder=J.Str(value,"folder").Trim(),queue=J.Str(value,"queueId","main");bool enabled=J.Bool(value,"enabled");
      if(!Regex.IsMatch(queue,@"^[A-Za-z0-9_-]{1,48}$"))throw new ArgumentException("Invalid watch queue");
      if(folder.Length>0){
        if(!Regex.IsMatch(folder,@"^[A-Za-z]:[\\/]")||folder.StartsWith(@"\\")||folder.Length>240)throw new ArgumentException("Choose a local absolute watch folder");
        folder=Path.GetFullPath(folder);
        if(String.Equals(folder.TrimEnd('\\'),Path.GetPathRoot(folder).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Do not watch an entire drive");
      }
      if(enabled&&folder.Length==0)throw new ArgumentException("Choose a watch folder");
      return new TorrentWatch{Folder=folder,QueueId=queue,Enabled=enabled};
    }
    public void CheckFolder(){
      for(var d=new DirectoryInfo(Folder);d!=null;d=d.Parent)
        if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("Watch folder must exist and must not traverse a reparse point");
    }
  }
  public sealed class SubscriptionMonitor {
    const int FeedLimit=2*1024*1024,TorrentLimit=4*1024*1024,SeenLimit=10000;
    readonly StateStore store;readonly NativeNetwork network;readonly Func<object,string,bool> enqueue;readonly Func<bool> allowed;
    readonly object gate=new object();readonly CancellationTokenSource stop=new CancellationTokenSource();
    readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);readonly Dictionary<string,long> due=new Dictionary<string,long>();
    readonly string statePath;Task work;long next;bool invalid;string error="";int added;
    public SubscriptionMonitor(StateStore store,NativeNetwork network,Func<object,string,bool> enqueue,Func<bool> allowed){
      this.store=store;this.network=network;this.enqueue=enqueue;this.allowed=allowed;statePath=Path.Combine(store.Root,"subscription-state.json");
      if(File.Exists(statePath))try{
        if(new FileInfo(statePath).Length>1024*1024)throw new InvalidDataException();
        var value=J.Decode(File.ReadAllText(statePath));var rows=J.Get(value,"seen");
        if(J.Num(value,"version")!=1||(!(rows is object[])&&!(rows is System.Collections.ArrayList)))throw new InvalidDataException();
        foreach(var row in J.List(rows)){string key=Convert.ToString(row);if(!Regex.IsMatch(key??"",@"^[0-9a-f]{64}$")||seen.Count>=SeenLimit)throw new InvalidDataException();seen.Add(key);}
      }catch{invalid=true;error="Subscription history is invalid; automatic additions are stopped";}
    }
    public object Status(){lock(gate)return J.Obj("running",work!=null&&!work.IsCompleted,"blocked",!allowed()||invalid,"seen",seen.Count,"added",added,"error",error);}
    public void Tick(){lock(gate){if(stop.IsCancellationRequested||invalid||!allowed()||J.Now()<next||(work!=null&&!work.IsCompleted))return;next=J.Now()+5000;work=Task.Run(()=>Scan(false));}}
    public async Task<object> ScanNow(){Task current;lock(gate){if(stop.IsCancellationRequested)throw new InvalidOperationException("Subscriptions stopped");if(invalid||!allowed())throw new InvalidOperationException("Automatic torrents require direct mode and a valid subscription history");if(work==null||work.IsCompleted)work=Task.Run(()=>Scan(true));current=work;}await current.ConfigureAwait(false);return Status();}
    public async Task Stop(){Task current;lock(gate){stop.Cancel();current=work;}if(current!=null)await current.ConfigureAwait(false);stop.Dispose();}
    static string Hex(byte[] value){return BitConverter.ToString(value).Replace("-","").ToLowerInvariant();}
    static string Key(string value){using(var sha=SHA256.Create())return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));}
    static string MagnetHash(string url) {
      if(url.Length>8192||!url.StartsWith("magnet:?",StringComparison.OrdinalIgnoreCase)||url.Any(c=>c<32))return null;
      string hash=null;
      foreach(string part in url.Substring(8).Split('&')){
        if(!part.StartsWith("xt=",StringComparison.OrdinalIgnoreCase))continue;
        string xt=Uri.UnescapeDataString(part.Substring(3));if(!xt.StartsWith("urn:btih:",StringComparison.OrdinalIgnoreCase))continue;
        string v=xt.Substring(9).ToUpperInvariant();
        if(Regex.IsMatch(v,@"^[0-9A-F]{40}$"))v=v.ToLowerInvariant();
        else if(Regex.IsMatch(v,@"^[A-Z2-7]{32}$")){
          byte[] bytes=new byte[20];int bits=0,buffer=0,pos=0;
          foreach(char c in v){buffer=(buffer<<5)|"ABCDEFGHIJKLMNOPQRSTUVWXYZ234567".IndexOf(c);bits+=5;if(bits>=8){bits-=8;bytes[pos++]=(byte)(buffer>>bits);buffer&=(1<<bits)-1;}}v=Hex(bytes);
        }else return null;
        if(hash!=null&&hash!=v)return null;hash=v;
      }
      return hash;
    }
    // Bounded structural bencode scan. aria2 still validates torrent semantics.
    sealed class Bencode {
      readonly byte[] data;int p,nodes;
      public Bencode(byte[] data){this.data=data;}
      void Need(bool condition){if(!condition)throw new InvalidDataException("Invalid or oversized torrent metainfo");}
      string String(bool key) {
        int start=p;long size=0;
        while(p<data.Length&&data[p]>='0'&&data[p]<='9'){size=size*10+data[p++]-'0';Need(size<=data.Length);}
        Need(p>start&&p<data.Length&&data[p++]==':'&&size<=data.Length-p);
        string value=key?Encoding.UTF8.GetString(data,p,(int)size):null;p+=(int)size;return value;
      }
      void Skip(int depth){
        Need(depth<=64&&++nodes<=200000&&p<data.Length);byte c=data[p];
        if(c>='0'&&c<='9'){String(false);return;}
        if(c=='i'){p++;if(p<data.Length&&data[p]=='-')p++;int start=p;while(p<data.Length&&data[p]>='0'&&data[p]<='9'){p++;Need(p-start<=24);}Need(p>start&&p<data.Length&&data[p++]=='e');return;}
        Need(c=='l'||c=='d');p++;
        while(p<data.Length&&data[p]!='e'){if(c=='d')String(false);Skip(depth+1);}
        Need(p<data.Length&&data[p++]=='e');
      }
      public string InfoHash(){
        Need(data.Length>0&&data.Length<=TorrentLimit&&data[p++]=='d');int start=-1,length=0;
        var keys=new HashSet<string>();
        while(p<data.Length&&data[p]!='e'){string key=String(true);Need(keys.Add(key));if(key=="info"){Need(p<data.Length&&data[p]=='d');start=p;Skip(1);length=p-start;}else Skip(1);}
        Need(start>=0&&p<data.Length&&data[p++]=='e'&&p==data.Length);using(var sha=SHA1.Create())return Hex(sha.ComputeHash(data,start,length));
      }
    }
    static string EntryLink(string source,string raw){
      raw=(raw??"").Trim();if(raw.Length==0||raw.Length>8192)return null;
      if(MagnetHash(raw)!=null)return raw;
      try{var u=J.Url(new Uri(new Uri(source),raw).AbsoluteUri);return HostBudget.Origin(source).Equals(HostBudget.Origin(u.AbsoluteUri),StringComparison.OrdinalIgnoreCase)&&u.AbsolutePath.EndsWith(".torrent",StringComparison.OrdinalIgnoreCase)?u.AbsoluteUri:null;}catch{return null;}
    }
    async Task<byte[]> Fetch(string url,int max,CancellationToken token){
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
        timeout.CancelAfter(15000);
        using(await network.Budget.Enter(url,timeout.Token).ConfigureAwait(false))
        using(var response=await network.Open(url,new Dictionary<string,string>(),timeout.Token,null,null,false).ConfigureAwait(false))
        using(timeout.Token.Register(response.Close)){
          if(response.StatusCode!=HttpStatusCode.OK)throw new IOException("Feed or metainfo HTTP status "+(int)response.StatusCode);
          if(response.ContentLength>max)throw new IOException("Feed or metainfo exceeds size limit");
          return await NativeNetwork.Read(response.GetResponseStream(),max,timeout.Token).ConfigureAwait(false);
        }
      }
    }
    public async Task<object[]> Preview(string input,CancellationToken token){
      string url=J.Url(input).AbsoluteUri;byte[] bytes=await Fetch(url,FeedLimit,token).ConfigureAwait(false);
      var xml=new XmlDocument{XmlResolver=null};
      using(var stream=new MemoryStream(bytes,false))
      using(var reader=XmlReader.Create(stream,new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=FeedLimit,MaxCharactersFromEntities=0})){xml.Load(reader);}
      var root=xml.DocumentElement;if(root==null||!(root.LocalName=="rss"||root.LocalName=="feed"||root.LocalName=="RDF"))throw new InvalidDataException("Expected RSS or Atom");
      var result=new List<object>();var links=new HashSet<string>(StringComparer.Ordinal);
      foreach(XmlNode entry in root.SelectNodes("//*[local-name()='item' or local-name()='entry']").Cast<XmlNode>().Take(500)){
        var title=entry.SelectSingleNode("./*[local-name()='title']");string name=title==null?"Torrent":J.SafeName(title.InnerText);
        foreach(XmlNode link in entry.SelectNodes("./*[local-name()='enclosure' or local-name()='link']")){
          string raw=link.Attributes["url"]!=null?link.Attributes["url"].Value:link.Attributes["href"]!=null?link.Attributes["href"].Value:link.InnerText;
          string accepted=EntryLink(url,raw);
          if(accepted!=null&&links.Add(accepted)){result.Add(J.Obj("title",name,"uri",accepted));break;}
        }
      }
      return result.ToArray();
    }
    bool Record(object input,string hash){
      if(!allowed()||stop.IsCancellationRequested)return false;
      string key=Key("btih:"+hash);
      lock(gate){if(seen.Contains(key))return false;if(seen.Count>=SeenLimit){invalid=true;throw new InvalidOperationException("Subscription history reached 10000 torrents; automatic additions stopped");}}
      bool created=enqueue(input,key);
      lock(gate){seen.Add(key);try{J.Atomic(statePath,J.Obj("version",1,"seen",seen.OrderBy(x=>x).ToArray()));}catch{invalid=true;throw;}if(created)added++;}
      return created;
    }
    async Task Scan(bool force){
      try{
        var token=stop.Token;var rules=FeedRule.ParseAll(J.Get(store.Settings,"feedRules",new object[0]));
        foreach(var rule in rules.Where(r=>r.Enabled)){
          token.ThrowIfCancellationRequested();if(!allowed()||invalid)return;
          if(!QueueRule.Book(store.Settings).ContainsKey(rule.QueueId))continue;
          string dueKey=rule.Id+":"+Key(J.Encode(rule.Export()));long last;
          if(!force&&due.TryGetValue(dueKey,out last)&&J.Now()<last)continue;
          if(due.Count>=128)due.Clear();due[dueKey]=J.Now()+rule.Interval*60000L;
          try{
            var entries=await Preview(rule.Url,token).ConfigureAwait(false);
            int count=0;
            foreach(var entry in entries.Where(e=>rule.Matches(J.Str(e,"title")))){
              token.ThrowIfCancellationRequested();if(!allowed()||invalid||!FeedRule.ParseAll(J.Get(store.Settings,"feedRules",new object[0])).Any(r=>J.Encode(r.Export())==J.Encode(rule.Export())))break;
              if(count++>=10)break;
              string uri=J.Str(entry,"uri"),hash=MagnetHash(uri),data="";
              if(hash==null){var bytes=await Fetch(uri,TorrentLimit,token).ConfigureAwait(false);hash=new Bencode(bytes).InfoHash();data=Convert.ToBase64String(bytes);uri="";}
              if(!FeedRule.ParseAll(J.Get(store.Settings,"feedRules",new object[0])).Any(r=>J.Encode(r.Export())==J.Encode(rule.Export())))break;
              Record(J.Obj("uri",uri,"data",data,"name",J.Str(entry,"title"),"queueId",rule.QueueId),hash);
            }
          }catch(OperationCanceledException){if(token.IsCancellationRequested)throw;lock(gate)error="Feed request timed out";}
          catch(Exception){lock(gate)error="A feed could not be processed; see its URL and settings";}
        }
        var watch=TorrentWatch.Parse(J.Get(store.Settings,"torrentWatch",J.Obj()));
        if(watch.Enabled&&allowed()&&!invalid&&QueueRule.Book(store.Settings).ContainsKey(watch.QueueId)){
          watch.CheckFolder();int count=0;long read=0;
          foreach(string file in Directory.EnumerateFiles(watch.Folder,"*.torrent",SearchOption.TopDirectoryOnly).Take(1000)){
            token.ThrowIfCancellationRequested();if(!allowed()||invalid||J.Encode(watch.Export())!=J.Encode(TorrentWatch.Parse(J.Get(store.Settings,"torrentWatch",J.Obj())).Export()))break;
            try{
              var info=new FileInfo(file);
              if(!info.Extension.Equals(".torrent",StringComparison.OrdinalIgnoreCase)||(info.Attributes&FileAttributes.ReparsePoint)!=0||info.Length<=0||info.Length>TorrentLimit||info.LastWriteTimeUtc>DateTime.UtcNow.AddSeconds(-2))continue;
              if(read+info.Length>16L*1024*1024||count++>=100)break;
              byte[] bytes;using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read)){if(input.Length!=info.Length)continue;bytes=new byte[(int)input.Length];int pos=0;while(pos<bytes.Length){int n=input.Read(bytes,pos,bytes.Length-pos);if(n==0)throw new EndOfStreamException();pos+=n;}}read+=bytes.Length;
              string hash=new Bencode(bytes).InfoHash();
              Record(J.Obj("data",Convert.ToBase64String(bytes),"name",Path.GetFileNameWithoutExtension(file),"queueId",watch.QueueId),hash);
            }catch(IOException){lock(gate)error="A watch file was unavailable or invalid";}catch(InvalidDataException){lock(gate)error="A watch file was invalid";}
          }
        }
      }catch(OperationCanceledException){}catch(Exception){lock(gate)error="Subscription scan stopped; check its settings or history";}
    }
  }
}
