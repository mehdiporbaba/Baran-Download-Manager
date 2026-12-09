using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public sealed class RepositoryFiles {
    readonly NativeNetwork network;
    readonly object gate=new object();
    Dictionary<string,object>[] rows=new Dictionary<string,object>[0];
    string previewId="";long expires;
    public RepositoryFiles(NativeNetwork net){network=net;}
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
    public async Task<object> Preview(string provider,string repository){
      repository=Repo(repository);string revision;object value;
      // Anonymous public repositories only. No account credentials or mutable branch URLs.
      if(provider=="github"){
        string api="https://api.github.com/repos/"+repository;
        var meta=J.Decode(await network.GithubText(api,null).ConfigureAwait(false));
        if(J.Bool(meta,"private"))throw new InvalidOperationException("Public repository required");
        string branch=J.Str(meta,"default_branch");if(branch.Length==0)throw new InvalidDataException("Missing default branch");
        var commit=J.Decode(await network.GithubText(api+"/commits/"+Uri.EscapeDataString(branch),null).ConfigureAwait(false));
        revision=Sha(J.Str(commit,"sha"));string tree=Sha(J.Str(J.Get(J.Get(commit,"commit"),"tree"),"sha"));
        value=J.Decode(await network.GithubText(api+"/git/trees/"+tree+"?recursive=1",null).ConfigureAwait(false));
      }else if(provider=="huggingface"){
        string api="https://huggingface.co/api/models/"+repository;
        var meta=J.Decode(await network.Text(api,1024*1024).ConfigureAwait(false));
        if(J.Bool(meta,"private")||J.Str(meta,"gated")!=""&&J.Str(meta,"gated")!="False"&&J.Str(meta,"gated")!="false")throw new InvalidOperationException("Public ungated model required");
        revision=Sha(J.Str(meta,"sha"));
        using(var stop=new CancellationTokenSource(30000))
        using(var response=await network.Open(api+"/tree/"+revision+"?recursive=true&expand=false",null,stop.Token,redirects:false).ConfigureAwait(false)){
          if((int)response.StatusCode!=200||!String.IsNullOrEmpty(response.Headers["Link"]))throw new InvalidDataException("Model listing is unavailable or paginated; choose a smaller model");
          value=J.Decode(System.Text.Encoding.UTF8.GetString(await NativeNetwork.Read(response.GetResponseStream(),8*1024*1024,stop.Token).ConfigureAwait(false)));
        }
      }else throw new ArgumentException("Unsupported repository provider");
      var parsed=Parse(provider,repository,revision,value);
      lock(gate){rows=parsed;previewId=Guid.NewGuid().ToString("N");expires=J.Now()+600000;return J.Obj("id",previewId,"revision",revision,"files",parsed);}
    }
    public object[] Queue(Core core,object input){
      Dictionary<string,object>[] selected;
      lock(gate){
        if(J.Str(input,"previewId")!=previewId||J.Now()>=expires)throw new InvalidOperationException("Refresh repository preview");
        var ids=J.List(J.Get(input,"ids")).Select(x=>Convert.ToInt32(x)).Distinct().ToArray();
        if(ids.Length==0||ids.Length>2000||ids.Any(i=>i<0||i>=rows.Length))throw new ArgumentException("Select preview files");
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
        requests.Add(J.Obj("kind","http","url",J.Str(row,"url"),"dir",directory,"fileName",Path.GetFileName(target),"expectedSha256",J.Str(row,"sha256")));
      }
      return requests.Select(x=>(object)core.Add(x)).ToArray();
    }
  }
}
