using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Read-only single archive checks and explicitly known multipart sets.
  // No PATH/CWD lookup or automatic tool download.
  public static class ArchiveIntegrity {
    static readonly SemaphoreSlim testing = new SemaphoreSlim(1,1);
    static bool Multipart(string name) { return Regex.IsMatch(name, @"(?:\.part\d+\.rar|\.(?:zip|7z)\.\d{3,}|\.r\d{2,}|\.z\d{2,})$", RegexOptions.IgnoreCase); }
    public static bool IsArchive(string name) {
      string ext = Path.GetExtension(name).ToLowerInvariant();
      return ext == ".rar" || ext == ".zip" || ext == ".7z" || Multipart(name);
    }
    public static bool ValidToolPath(string path) {
      if (String.IsNullOrWhiteSpace(path)) return true;
      try {
        return Regex.IsMatch(path, @"^[A-Za-z]:[\\/]") &&
          (Path.GetFileName(path).Equals("7z.exe",StringComparison.OrdinalIgnoreCase) || Path.GetFileName(path).Equals("7zz.exe",StringComparison.OrdinalIgnoreCase)) &&
          !Path.GetFullPath(path).StartsWith(@"\\");
      } catch { return false; }
    }
    internal static string Tool(object settings) {
      string chosen = J.Str(settings, "archiveToolPath");
      if (chosen.Length > 0) return ValidToolPath(chosen) && File.Exists(chosen) ? Path.GetFullPath(chosen) : "";
      foreach (var dir in new [] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) }) {
        if (String.IsNullOrEmpty(dir)) continue;
        var path = Path.Combine(dir, "7-Zip", "7z.exe"); if (File.Exists(path)) return path;
      }
      return "";
    }
    static string Format(string part, string final) {
      string ext = Path.GetExtension(final).ToLowerInvariant();
      if (ext == ".zip") return "-tzip";
      if (ext == ".7z") return "-t7z";
      // RAR5 has a different signature/type than classic RAR.
      var header = new byte[8]; using (var file = File.OpenRead(part)) {
        int got = file.Read(header,0,header.Length);
        if (got == 8 && header[0]==0x52 && header[1]==0x61 && header[2]==0x72 && header[3]==0x21 && header[4]==0x1a && header[5]==0x07 && header[6]==0x01 && header[7]==0x00) return "-trar5";
      }
      return "-trar";
    }
    static void Add(StringBuilder output, string line) {
      if (line == null) return;
      lock (output) { if (output.Length > 8192) output.Remove(0, output.Length - 4096); output.AppendLine(line.Length > 4096 ? line.Substring(0,4096) : line); }
    }
    public static string Classify(int code, string diagnostic) {
      if (code == 0) return "verified";
      string msg = (diagnostic ?? "").ToLowerInvariant();
      if (msg.Contains("missing volume") || msg.Contains("can not open the file as") && msg.Contains("volume")) return "unverified_multipart";
      if (msg.Contains("wrong password") || msg.Contains("encrypted") || msg.Contains("enter password")) return "unverified_password";
      if (msg.Contains("unsupported method") || msg.Contains("unsupported feature")) return "unverified_tool_error";
      if (code == 2 && (msg.Contains("crc failed") || msg.Contains("data error") || msg.Contains("headers error") || msg.Contains("unexpected end") || msg.Contains("can not open") && msg.Contains("archive") || msg.Contains("is not archive"))) return "damaged";
      return "unverified_tool_error";
    }
    static bool HeaderIndicatesVolume(string part,string final) {
      string ext=Path.GetExtension(final).ToLowerInvariant();
      if(ext!=".rar"&&ext!=".zip") return false;
      using(var stream=File.OpenRead(part)) {
        if(ext==".rar") {
          byte[] bytes=new byte[13]; int count=stream.Read(bytes,0,bytes.Length);
          return count==13&&bytes[0]==0x52&&bytes[1]==0x61&&bytes[2]==0x72&&bytes[3]==0x21&&bytes[4]==0x1a&&bytes[5]==0x07&&bytes[6]==0&&bytes[9]==0x73&&(bytes[10]&1)!=0;
        }
        int n=(int)Math.Min(65557,stream.Length); byte[] tail=new byte[n];
        stream.Position=stream.Length-n; int read=0; while(read<n){int got=stream.Read(tail,read,n-read);if(got==0)break;read+=got;}
        for(int i=read-22;i>=0;i--) if(tail[i]==0x50&&tail[i+1]==0x4b&&tail[i+2]==0x05&&tail[i+3]==0x06) {
          int comment=tail[i+20]|tail[i+21]<<8;
          if(i+22+comment!=read) continue;
          return (tail[i+4]|tail[i+5]|tail[i+6]|tail[i+7])!=0;
        }
      }
      return false;
    }
    public static async Task<string> Test(string part, string final, object settings, CancellationToken token) {
      if (!J.Bool(settings,"archiveTestEnabled",true)) return "unverified_disabled";
      if (Multipart(final) || HeaderIndicatesVolume(part,final) || File.Exists(Path.ChangeExtension(final,".r00")) || File.Exists(Path.ChangeExtension(final,".z01")) || File.Exists(final+".001")) return "unverified_multipart";
      if (new FileInfo(part).Length > J.Num(settings,"archiveTestMaxMiB",4096) * 1048576L) return "unverified_limit";
      return await TestTool(part,final,settings,token,false).ConfigureAwait(false);
    }
    public static async Task<string> TestGroup(string first,long total,object settings,CancellationToken token) {
      if(!J.Bool(settings,"archiveTestEnabled",true)) return "unverified_disabled";
      if(total>J.Num(settings,"archiveTestMaxMiB",4096)*1048576L) return "unverified_limit";
      return await TestTool(first,first,settings,token,true).ConfigureAwait(false);
    }
    static async Task<string> TestTool(string part,string final,object settings,CancellationToken token,bool group) {
      string tool = Tool(settings);
      if (tool.Length == 0) return "unverified_missing_tool";
      await testing.WaitAsync(token).ConfigureAwait(false);
      try {
        var info = new ProcessStartInfo(tool, "t " + (group?"":Format(part,final)) + " -y -bd -bso0 -bse2 -bsp0 -p -sccUTF-8 -- " + J.Quote(Path.GetFullPath(part))) {
          UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=Path.GetDirectoryName(tool),
          RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
          StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8
        };
        using (var process = new Process { StartInfo=info, EnableRaisingEvents=true })
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(token)) {
          limit.CancelAfter(TimeSpan.FromMinutes(30));
          var done = new TaskCompletionSource<int>();
          var diagnostic = new StringBuilder();
          process.Exited += (s,e) => { try { done.TrySetResult(process.ExitCode); } catch (Exception error) { done.TrySetException(error); } };
          process.OutputDataReceived += (s,e) => Add(diagnostic,e.Data);
          process.ErrorDataReceived += (s,e) => Add(diagnostic,e.Data);
          process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.StandardInput.Close();
          using (limit.Token.Register(() => { try { if (!process.HasExited) process.Kill(); } catch { } })) {
            int code = await done.Task.ConfigureAwait(false); process.WaitForExit();
            token.ThrowIfCancellationRequested();
            if (limit.IsCancellationRequested) return "unverified_tool_error";
            string report=diagnostic.ToString();
            if(group && code!=0 && (report.IndexOf("unexpected end",StringComparison.OrdinalIgnoreCase)>=0 || report.IndexOf("missing volume",StringComparison.OrdinalIgnoreCase)>=0)) return "unverified_multipart";
            return Classify(code, report);
          }
        }
      } catch (OperationCanceledException) { token.ThrowIfCancellationRequested(); return "unverified_tool_error"; }
      catch (Exception error) {
        token.ThrowIfCancellationRequested();
        if (error is IOException || error is UnauthorizedAccessException || error is System.ComponentModel.Win32Exception || error is InvalidOperationException) return "unverified_tool_error";
        throw;
      } finally { testing.Release(); }
    }
  }
}
