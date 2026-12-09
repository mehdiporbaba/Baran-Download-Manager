using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  public static class ToolInstaller {
    static readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    public static void Verify(string path, string digest) {
      if (!System.Text.RegularExpressions.Regex.IsMatch(digest, "^sha256:[a-fA-F0-9]{64}$")) throw new Exception("Official release has no SHA-256 digest; automatic installation was stopped");
      using (var sha = SHA256.Create()) using (var input = File.OpenRead(path))
        if (!String.Equals(BitConverter.ToString(sha.ComputeHash(input)).Replace("-", ""), digest.Substring(7), StringComparison.OrdinalIgnoreCase)) throw new Exception("Tool checksum did not match");
    }
    public static void Extract(string archive, string stage, string[] names) {
      if(names==null||names.Length==0||names.Length>4||names.Any(name=>name!=Path.GetFileName(name)||!System.Text.RegularExpressions.Regex.IsMatch(name,"^[A-Za-z0-9-]+[.]exe$")))throw new ArgumentException("Use fixed executable filenames");
      DestinationRule.CheckFolder(stage);
      using (var zip = ZipFile.OpenRead(archive)) foreach (string name in names) {
        var entries = zip.Entries.Where(entry => Path.GetFileName(entry.FullName).Equals(name,StringComparison.OrdinalIgnoreCase)).ToArray();
        if (entries.Length != 1 || entries[0].Length <= 0 || entries[0].Length > 300L * 1024 * 1024) throw new Exception("Invalid or oversized tool archive entry: " + name);
        // Only fixed filenames are extracted; archive paths can never select a destination.
        using (var input = entries[0].Open()) using (var output = new FileStream(Path.Combine(stage,name),FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
          var buffer = new byte[65536]; long total = 0; int count;
          while ((count = input.Read(buffer, 0, buffer.Length)) > 0) { total += count; if (total > entries[0].Length || total > 300L * 1024 * 1024) throw new Exception("Tool entry exceeds its declared size"); output.Write(buffer, 0, count); }
          if (total != entries[0].Length) throw new Exception("Tool entry is truncated");
        }
      }
    }
    static string[] Names(string tool){
      switch(tool){case "yt-dlp":return new[]{"yt-dlp.exe"};case "gallery-dl":return new[]{"gallery-dl.exe"};case "ffmpeg":return new[]{"ffmpeg.exe","ffprobe.exe"};case "deno":return new[]{"deno.exe"};default:throw new ArgumentException("Unsupported managed tool");}
    }
    static string Hash(string path){using(var sha=SHA256.Create())using(var stream=File.OpenRead(path))return "sha256:"+BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();}
    static string Pointer(string bin,string tool){Names(tool);return Path.Combine(bin,tool+".active.json");}
    static string Generation(string bin,string tool,string name){
      if(!System.Text.RegularExpressions.Regex.IsMatch(name??"","^tool-gen-"+System.Text.RegularExpressions.Regex.Escape(tool)+"-[a-f0-9]{32}$"))throw new InvalidDataException("Invalid tool generation");
      string dir=Path.Combine(bin,name);DestinationRule.CheckFolder(dir);return dir;
    }
    static object Active(string bin,string tool){string pointer=Pointer(bin,tool);return File.Exists(pointer)?J.Decode(File.ReadAllText(pointer)):null;}
    static object Manifest(string bin,string tool,string name,bool verify){
      string dir=Generation(bin,tool,name);
      if((File.GetAttributes(Path.Combine(dir,"generation.json"))&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Managed tool manifest cannot be a reparse point");
      var manifest=J.Decode(File.ReadAllText(Path.Combine(dir,"generation.json")));
      if(J.Num(manifest,"version")!=1||J.Str(manifest,"tool")!=tool)throw new InvalidDataException("Invalid managed tool manifest");
      foreach(string file in Names(tool)){
        string path=Path.Combine(dir,file);
        if(!File.Exists(path)||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Managed tool generation is incomplete");
        if(verify)Verify(path,J.Str(J.Get(manifest,"hashes"),file));
      }
      return manifest;
    }
    public static string ActiveBinary(StateStore store,string name,bool verify=true){
      string tool=name=="ffprobe"?"ffmpeg":name;
      if(!new[]{"yt-dlp","gallery-dl","ffmpeg","deno"}.Contains(tool))return null;
      string bin=Path.Combine(store.Root,"bin");var active=Active(bin,tool);
      if(active==null)return null;string generation=J.Str(active,"active");
      Manifest(bin,tool,generation,verify);return Path.Combine(Generation(bin,tool,generation),name+".exe");
    }
    public static void Publish(string stage,string bin,string tool,object metadata){
      var names=Names(tool);Directory.CreateDirectory(bin);DestinationRule.CheckFolder(bin);
      var old=Active(bin,tool);string previous=J.Str(old,"active");
      if(previous.Length>0)Manifest(bin,tool,previous,true);
      string generation="tool-gen-"+tool+"-"+Guid.NewGuid().ToString("N"),directory=Generation(bin,tool,generation);
      Directory.CreateDirectory(directory);bool published=false;
      try{
        var hashes=J.Obj();
        foreach(string name in names){
          string source=Path.Combine(stage,name),target=Path.Combine(directory,name);
          using(var input=File.OpenRead(source))using(var output=new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None)){input.CopyTo(output);output.Flush(true);}
          hashes[name]=Hash(target);
        }
        J.Atomic(Path.Combine(directory,"generation.json"),J.Obj("version",1,"tool",tool,"hashes",hashes,"metadata",metadata));
        Manifest(bin,tool,generation,true);
        J.Atomic(Pointer(bin,tool),J.Obj("version",1,"active",generation,"previous",previous));
        published=true;
      }finally{if(!published&&Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    public static async Task Rollback(string tool,StateStore store){
      await gate.WaitAsync().ConfigureAwait(false);
      try{
        string bin=Path.Combine(store.Root,"bin");var pointer=Active(bin,tool);
        string previous=J.Str(pointer,"previous"),current=J.Str(pointer,"active");
        if(previous.Length==0||current.Length==0)throw new InvalidOperationException("No previous managed generation");
        // Recovery must remain possible when the active executable was
        // damaged. Only the generation being activated must verify in full.
        Manifest(bin,tool,previous,true);Generation(bin,tool,current);
        J.Atomic(Pointer(bin,tool),J.Obj("version",1,"active",previous,"previous",current));
      }finally{gate.Release();}
    }
    public static async Task Install(string tool, StateStore store, NativeNetwork network,bool requirePublisherSignature=false) {
      string repo, assetName; string[] names;
      switch (tool) {
        case "yt-dlp": repo = "yt-dlp/yt-dlp"; assetName = "yt-dlp.exe"; names = new [] { assetName }; break;
        case "gallery-dl": repo = "gdl-org/builds"; assetName = "gallery-dl_windows.exe"; names = new [] { "gallery-dl.exe" }; break;
        case "ffmpeg": repo = "FFmpeg-Builds/FFmpeg-Builds"; assetName = "ffmpeg-master-latest-win64-gpl.zip"; names = new [] { "ffmpeg.exe", "ffprobe.exe" }; break;
        case "deno": repo = "denoland/deno"; assetName = "deno-x86_64-pc-windows-msvc.zip"; names = new [] { "deno.exe" }; break;
        default: throw new Exception("Unsupported managed tool");
      }
      await gate.WaitAsync().ConfigureAwait(false);
      string stage = Path.Combine(store.Root, "tool-stage-" + Guid.NewGuid().ToString("N"));
      try {
        Directory.CreateDirectory(stage);
        var release = J.Decode(await network.Text("https://api.github.com/repos/" + repo + "/releases/latest", 4 * 1024 * 1024).ConfigureAwait(false));
        var asset = J.List(J.Get(release, "assets")).FirstOrDefault(item => J.Str(item, "name") == assetName);
        string url = J.Str(asset, "browser_download_url"), digest = J.Str(asset, "digest");
        if (!url.StartsWith("https://github.com/" + repo + "/releases/", StringComparison.Ordinal) || J.Num(asset, "size") <= 0 || J.Num(asset, "size") > 300L * 1024 * 1024) throw new Exception("The official tool asset is missing or exceeds 300 MB");
        if (!System.Text.RegularExpressions.Regex.IsMatch(digest, "^sha256:[a-fA-F0-9]{64}$")) throw new Exception("Official release has no SHA-256 digest; use a verified manual installation");
        string bin=Path.Combine(store.Root,"bin"),tag=J.Str(release,"tag_name"),published=J.Str(release,"published_at");
        var current=Active(bin,tool);
        if(current!=null){
          var previous=J.Get(Manifest(bin,tool,J.Str(current,"active"),true),"metadata");DateTimeOffset oldDate,newDate;Version oldVersion,newVersion;
          if(DateTimeOffset.TryParse(J.Str(previous,"publishedAt"),out oldDate)&&DateTimeOffset.TryParse(published,out newDate)&&newDate<oldDate)throw new InvalidOperationException("Automatic downgrade refused; use explicit rollback");
          if(Version.TryParse(J.Str(previous,"version").TrimStart('v'),out oldVersion)&&Version.TryParse(tag.TrimStart('v'),out newVersion)&&newVersion.CompareTo(oldVersion)<0)throw new InvalidOperationException("Automatic downgrade refused; use explicit rollback");
          if(J.Str(previous,"sha256")==digest){
            foreach(string name in names)ToolTrust.Inspect(Path.Combine(Generation(bin,tool,J.Str(current,"active")),name),requirePublisherSignature);
            return;
          }
        }
        string download = Path.Combine(stage, "package.download"); long total = 0;
        using (var cancel = new CancellationTokenSource(600000))
        using (var response = await network.Open(url, null, cancel.Token).ConfigureAwait(false))
        using (cancel.Token.Register(response.Close)) {
          if ((int)response.StatusCode != 200) throw new Exception("Tool download failed: HTTP " + (int)response.StatusCode);
          using (var output = File.Create(download)) {
            var bytes = new byte[65536]; int n;
            while ((n = await response.GetResponseStream().ReadAsync(bytes, 0, bytes.Length, cancel.Token).ConfigureAwait(false)) > 0) {
              total += n; if (total > 300L * 1024 * 1024) throw new Exception("Tool download exceeds 300 MB");
              await output.WriteAsync(bytes, 0, n, cancel.Token).ConfigureAwait(false);
            }
          }
        }
        if (total != J.Num(asset, "size")) throw new Exception("Tool asset length did not match");
        Verify(download, digest);
        if (assetName.EndsWith(".zip")) Extract(download, stage, names); else File.Move(download, Path.Combine(stage, names[0]));
        foreach (string name in names) using (var input = File.OpenRead(Path.Combine(stage, name))) if (input.ReadByte() != 'M' || input.ReadByte() != 'Z') throw new Exception("Tool is not a Windows executable");
        var signatures=J.Obj();
        foreach(string name in names)signatures[name]=ToolTrust.Inspect(Path.Combine(stage,name),requirePublisherSignature);
        Publish(stage,bin,tool,J.Obj("repository",repo,"version",tag,"sha256",digest,"publishedAt",published,"installedAt",J.Now(),"signatures",signatures));
        try{Cleanup(bin,tool);}catch(IOException){}catch(UnauthorizedAccessException){}
      } finally { try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } finally { gate.Release(); } }
    }
    public static int Cleanup(string bin,string tool){
      Names(tool);DestinationRule.CheckFolder(bin);var pointer=Active(bin,tool);if(pointer==null)return 0;
      var retained=new HashSet<string>(new[]{J.Str(pointer,"active"),J.Str(pointer,"previous")},StringComparer.OrdinalIgnoreCase);
      int removed=0;
      foreach(string directory in Directory.GetDirectories(bin,"tool-gen-"+tool+"-*")){
        string name=Path.GetFileName(directory);if(retained.Contains(name))continue;
        try{
          Manifest(bin,tool,name,true);
          // A generation is owned only if it contains exactly our fixed files.
          var files=Directory.GetFiles(directory).Select(Path.GetFileName).ToArray();
          if(Directory.GetDirectories(directory).Length!=0||files.Length!=Names(tool).Length+1||files.Any(file=>file!="generation.json"&&!Names(tool).Contains(file)))continue;
          if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)continue;
          foreach(string file in files)if((File.GetAttributes(Path.Combine(directory,file))&FileAttributes.ReparsePoint)!=0)throw new IOException("Unowned generation entry");
          Directory.Delete(directory,true);removed++;
        }catch(Exception){/* Unknown, modified or locked files are preserved. */}
      }
      return removed;
    }
  }
}
