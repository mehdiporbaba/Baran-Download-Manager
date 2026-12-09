using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class RepositoryFiles : IDisposable {
    readonly NativeNetwork network;
    readonly object gate=new object();
    Dictionary<string,object>[] rows=new Dictionary<string,object>[0];
    string previewId="";long expires;
    readonly SemaphoreSlim previewGate=new SemaphoreSlim(1,1);readonly Timer expiryTimer;bool queueBusy;readonly HashSet<int> queued=new HashSet<int>();
    public RepositoryFiles(NativeNetwork net){network=net;expiryTimer=new Timer(_=>{lock(gate){if(expires>0&&J.Now()>=expires)Clear();}},null,60000,60000);}
    void Clear(){rows=new Dictionary<string,object>[0];previewId="";expires=0;queued.Clear();}
    static string Repo(string raw){
      if(!Regex.IsMatch(raw??"",@"^[A-Za-z0-9][A-Za-z0-9_.-]{0,99}/[A-Za-z0-9][A-Za-z0-9_.-]{0,99}$"))throw new ArgumentException("Enter owner/repository");
      return raw;
    }
    static string Sha(string raw){if(!Regex.IsMatch(raw??"",@"^[a-fA-F0-9]{40}$"))throw new InvalidDataException("Repository revision is not an immutable SHA");return raw.ToLowerInvariant();}
    public static bool SafeRelative(string path){
      if(String.IsNullOrEmpty(path)||path.Length>220||path.IndexOf('\\')>=0||path.Any(c=>Char.IsControl(c)||c==0x202e||c==0x202d))return false;
      var parts=path.Split('/');
      return parts.Length<=12&&parts.All(p=>p.Length>0&&p!="."&&p!=".."&&p==J.SafeName(p)&&!Regex.IsMatch(p,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$)($|\.)",RegexOptions.IgnoreCase));
    }
    public static Dictionary<string,object>[] Parse(string provider,string repository,string revision,object value){
      repository=Repo(repository);revision=Sha(revision);
      bool github=provider=="github";
      if(!github&&provider!="huggingface")throw new ArgumentException("Unsupported repository provider");
      if(github&&J.Bool(value,"truncated"))throw new InvalidDataException("Repository tree is truncated; choose a smaller repository");
      var entries=github?J.List(J.Get(value,"tree")):J.List(value);
      if(entries.Length>5000)throw new InvalidDataException("Repository exceeds the listing limit");
      var result=new List<Dictionary<string,object>>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      long total=0;
      foreach(var entry in entries){
        if(github?(J.Str(entry,"type")!="blob"||!new[]{"100644","100755"}.Contains(J.Str(entry,"mode"))):J.Str(entry,"type")!="file")continue;
        string path=J.Str(entry,"path");
        if(!SafeRelative(path))throw new InvalidDataException("Unsafe repository path");
        if(!names.Add(path))throw new InvalidDataException("Case-insensitive repository path collision");
        long size=J.Num(entry,"size",-1);if(size<0||size>100L*1024*1024*1024)throw new InvalidDataException("Unknown or oversized repository file");
        total=checked(total+size);if(total>500L*1024*1024*1024||result.Count>=2000)throw new InvalidDataException("Repository preview exceeds limits");
        string encoded=String.Join("/",path.Split('/').Select(Uri.EscapeDataString));
        string prefix=github?"https://raw.githubusercontent.com/"+repository+"/"+revision+"/":"https://huggingface.co/"+repository+"/resolve/"+revision+"/";
        string hash=github?"":J.Str(J.Get(entry,"lfs"),"oid");if(!Regex.IsMatch(hash,@"^[a-fA-F0-9]{64}$"))hash="";
        result.Add(J.Obj("id",result.Count,"path",path,"size",size,"url",prefix+encoded,"sha256",hash));
      }
      foreach(string name in names){var components=name.Split('/');for(int i=1;i<components.Length;i++)if(names.Contains(String.Join("/",components.Take(i))))throw new InvalidDataException("Repository contains a file/directory collision");}
      return result.ToArray();
    }
    public static string NextPage(string first,string link){
      if(String.IsNullOrWhiteSpace(link))return null;
      if(link.Length>8192)throw new InvalidDataException("Oversized pagination header");
      string found=null;
      foreach(var raw in link.Split(',')){
        var match=Regex.Match(raw.Trim(),@"^<([^>]+)>\s*;\s*rel\s*=\s*(?:""([^""]+)""|([A-Za-z]+))(?:\s*;[^\r\n]*)?$",RegexOptions.IgnoreCase);
        if(!match.Success)throw new InvalidDataException("Malformed pagination header");
        string relation=match.Groups[2].Success?match.Groups[2].Value:match.Groups[3].Value;
        if(!relation.Split(' ').Contains("next"))continue;
        if(found!=null)throw new InvalidDataException("Ambiguous next page");
        var origin=J.Url(first);var next=J.Url(match.Groups[1].Value);
        if(next.Scheme!="https"||next.GetLeftPart(UriPartial.Authority)!=origin.GetLeftPart(UriPartial.Authority)||next.AbsolutePath!=origin.AbsolutePath||match.Groups[1].Value.IndexOf('#')>=0)throw new InvalidDataException("Pagination left the pinned repository revision");
        var query=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(string pair in next.Query.TrimStart('?').Split('&')){
          int at=pair.IndexOf('=');if(at<1)throw new InvalidDataException("Malformed pagination query");
          string key=Uri.UnescapeDataString(pair.Substring(0,at)),value=Uri.UnescapeDataString(pair.Substring(at+1));
          if(!new[]{"cursor","recursive","expand","limit"}.Contains(key)||query.ContainsKey(key))throw new InvalidDataException("Unexpected pagination parameter");query[key]=value;
        }
        string cursor,recursive,expand;
        if(!query.TryGetValue("cursor",out cursor)||cursor.Length==0||cursor.Length>4096||!query.TryGetValue("recursive",out recursive)||recursive!="true"||!query.TryGetValue("expand",out expand)||expand!="false")throw new InvalidDataException("Incomplete pagination scope");
        string limit;if(query.TryGetValue("limit",out limit)){int n;if(!Int32.TryParse(limit,out n)||n<1||n>1000)throw new InvalidDataException("Invalid pagination limit");}
        found=next.AbsoluteUri;
      }
      return found;
    }
    static Dictionary<string,object> Access(object input){
      string token=J.Str(input,"accessToken").Trim();
      if(token.Length==0)return J.Obj();
      if(!J.Bool(input,"authorized")||token.Length>8192||token.Any(c=>c<33||c>126))throw new ArgumentException("Confirm use of your authorized repository token");
      return J.Obj("Authorization","Bearer "+token);
    }
    async Task<object> ReadJson(string url,object headers,CancellationToken cancel){
      using(var response=await network.Open(url,NativeNetwork.Headers(headers),cancel,redirects:false).ConfigureAwait(false))
      using(cancel.Register(response.Close)){
        if((int)response.StatusCode!=200)throw new InvalidDataException("Repository request failed: HTTP "+(int)response.StatusCode);
        return J.Decode(System.Text.Encoding.UTF8.GetString(await NativeNetwork.Read(response.GetResponseStream(),8*1024*1024,cancel).ConfigureAwait(false)));
      }
    }
    async Task<object> GithubTree(string api,string root,object headers,CancellationToken cancel){
      var all=await ReadJson(api+"/git/trees/"+root+"?recursive=1",headers,cancel).ConfigureAwait(false);
      if(!J.Bool(all,"truncated"))return all;
      // A recursive GitHub tree can be truncated. Walk immutable tree objects
      // with the same bounded depth/count policy instead of losing files.
      var pending=new Queue<Tuple<string,string,int>>();pending.Enqueue(Tuple.Create(root,"",0));
      var entries=new List<object>();int calls=0;
      while(pending.Count>0){
        if(++calls>100)throw new InvalidDataException("Repository tree exceeds 100 directory requests");
        var current=pending.Dequeue();var value=await ReadJson(api+"/git/trees/"+current.Item1,headers,cancel).ConfigureAwait(false);
        if(J.Bool(value,"truncated"))throw new InvalidDataException("A repository directory is truncated");
        var children=J.List(J.Get(value,"tree"));if(children.Length+entries.Count>5000)throw new InvalidDataException("Repository listing exceeds 5000 entries");
        foreach(var child in children){
          string name=J.Str(child,"path");if(!SafeRelative(name)||name.Contains("/"))throw new InvalidDataException("Unsafe tree entry");
          var row=new Dictionary<string,object>(J.Map(child));row["path"]=current.Item2+name;
          if(J.Str(child,"type")=="tree"){
            if(current.Item3>=11)throw new InvalidDataException("Repository is deeper than 12 path components");
            pending.Enqueue(Tuple.Create(Sha(J.Str(child,"sha")),current.Item2+name+"/",current.Item3+1));
          }else entries.Add(row);
        }
      }
      return J.Obj("tree",entries.ToArray(),"truncated",false);
    }
    public async Task<object> Preview(string provider,string repository,object input=null){
      if(!await previewGate.WaitAsync(0).ConfigureAwait(false))throw new InvalidOperationException("A repository preview is already running");
      try{
        lock(gate){if(queueBusy)throw new InvalidOperationException("Wait for the selected files to be queued");Clear();}
        var headers=Access(input);string revision;Dictionary<string,object>[] parsed;
        using(var cancel=new CancellationTokenSource(90000)){
        if(provider=="http"||provider=="ftp"||provider=="drive"){
          parsed=await new FolderFiles(network).Preview(provider,repository,input,cancel.Token).ConfigureAwait(false);revision="folder-preview";
        }else{
          repository=Repo(repository);object value;
          if(provider=="github"){
            string api="https://api.github.com/repos/"+repository;
            headers["Accept"]="application/vnd.github+json";
            var meta=await ReadJson(api,headers,cancel.Token).ConfigureAwait(false);
            if(J.Bool(meta,"private")&&!headers.ContainsKey("Authorization"))throw new InvalidOperationException("A private repository needs your authorized token");
            string branch=J.Str(meta,"default_branch");if(branch.Length==0)throw new InvalidDataException("Missing default branch");
            var commit=await ReadJson(api+"/commits/"+Uri.EscapeDataString(branch),headers,cancel.Token).ConfigureAwait(false);
            revision=Sha(J.Str(commit,"sha"));string tree=Sha(J.Str(J.Get(J.Get(commit,"commit"),"tree"),"sha"));
            value=await GithubTree(api,tree,headers,cancel.Token).ConfigureAwait(false);
          }else if(provider=="huggingface"){
            string api="https://huggingface.co/api/models/"+repository;
            var meta=await ReadJson(api,headers,cancel.Token).ConfigureAwait(false);
            if((J.Bool(meta,"private")||J.Str(meta,"gated")!=""&&J.Str(meta,"gated")!="False"&&J.Str(meta,"gated")!="false")&&!headers.ContainsKey("Authorization"))throw new InvalidOperationException("A private or gated model needs your authorized token");
            revision=Sha(J.Str(meta,"sha"));
            string first=api+"/tree/"+revision+"?recursive=true&expand=false",page=first;
            var entries=new List<object>();var seen=new HashSet<string>();int pages=0,totalBytes=0;
            do{
              if(++pages>100||!seen.Add(page))throw new InvalidDataException("Repository pagination limit or cycle");
              using(var response=await network.Open(page,NativeNetwork.Headers(headers),cancel.Token,redirects:false).ConfigureAwait(false))
              using(cancel.Token.Register(response.Close)){
                if((int)response.StatusCode!=200)throw new InvalidDataException("Model listing failed: HTTP "+(int)response.StatusCode);
                var bytes=await NativeNetwork.Read(response.GetResponseStream(),8*1024*1024,cancel.Token).ConfigureAwait(false);totalBytes=checked(totalBytes+bytes.Length);
                if(totalBytes>32*1024*1024)throw new InvalidDataException("Repository listing exceeds 32 MiB");
                object decoded=J.Decode(System.Text.Encoding.UTF8.GetString(bytes));if(!(decoded is object[])&&!(decoded is System.Collections.ArrayList))throw new InvalidDataException("Expected a repository tree page");
                entries.AddRange(J.List(decoded));if(entries.Count>5000)throw new InvalidDataException("Repository listing exceeds 5000 entries");
                page=NextPage(first,response.Headers["Link"]);
              }
            }while(page!=null);
            value=entries.ToArray();
          }else throw new ArgumentException("Unsupported repository provider");
          parsed=Parse(provider,repository,revision,value);
          if(headers.ContainsKey("Authorization"))foreach(var row in parsed){
            var downloadHeaders=J.Obj("Authorization",headers["Authorization"]);
            if(provider=="github"){
              downloadHeaders["Accept"]="application/vnd.github.raw+json";
              row["url"]="https://api.github.com/repos/"+repository+"/contents/"+String.Join("/",J.Str(row,"path").Split('/').Select(Uri.EscapeDataString))+"?ref="+revision;
            }
            row["headers"]=downloadHeaders;
          }
        }
        }
        lock(gate){rows=parsed;previewId=Guid.NewGuid().ToString("N");expires=J.Now()+600000;return J.Obj("id",previewId,"revision",revision,"expiresAt",expires,"files",parsed.Select(row=>J.Obj("id",J.Get(row,"id"),"path",J.Str(row,"path"),"size",J.Num(row,"size"),"sha256",J.Str(row,"sha256"))).ToArray());}
      }finally{previewGate.Release();}
    }
    public object[] Queue(Core core,object input){
      Dictionary<string,object>[] selected;
      lock(gate){
        if(J.Str(input,"previewId")!=previewId||J.Now()>=expires){Clear();throw new InvalidOperationException("Refresh repository preview");}
        if(queueBusy)throw new InvalidOperationException("Files are already being queued");
        var ids=J.List(J.Get(input,"ids")).Select(x=>Convert.ToInt32(x)).Distinct().ToArray();
        if(ids.Length==0||ids.Length>2000||ids.Any(i=>i<0||i>=rows.Length))throw new ArgumentException("Select preview files");
        if(ids.Any(i=>queued.Contains(i)))throw new InvalidOperationException("A selected file was already queued; refresh the preview to request it again");
        selected=ids.Select(i=>rows[i]).ToArray();
      }
      if(!J.Bool(input,"confirm"))throw new ArgumentException("Confirm the selected downloads");
      string root=Path.GetFullPath(J.Str(input,"directory"));DestinationRule.CheckFolder(root);
      var requests=new List<object>();
      foreach(var row in selected){
        string relative=J.Str(row,"path");string target=Path.GetFullPath(Path.Combine(root,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!target.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Destination escaped root");
        string directory=Path.GetDirectoryName(target);DestinationRule.CheckFolder(directory);
        if(File.Exists(target)||Directory.Exists(target))throw new IOException("Destination already exists: "+relative);
        requests.Add(J.Obj("kind","http","url",J.Str(row,"url"),"dir",directory,"fileName",Path.GetFileName(target),"expectedSha256",J.Str(row,"sha256"),"headers",J.Get(row,"headers")));
      }
      lock(gate){if(queueBusy||J.Str(input,"previewId")!=previewId||J.Now()>=expires||selected.Any(r=>queued.Contains((int)J.Num(r,"id"))))throw new InvalidOperationException("Refresh repository preview");queueBusy=true;}
      var added=new List<object>();
      try{for(int i=0;i<requests.Count;i++){added.Add(ProtectedRequestState.PublicTask(core.Add(requests[i])));lock(gate)queued.Add((int)J.Num(selected[i],"id"));}return added.ToArray();}
      finally{lock(gate)queueBusy=false;}
    }
    public void Dispose(){expiryTimer.Dispose();lock(gate)Clear();}
  }
}
