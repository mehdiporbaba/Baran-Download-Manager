using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;

namespace Baran {
  public sealed class StateStore {
    public readonly string Root;
    public readonly object Gate = new object();
    public Dictionary<string, object> Settings;
    public List<Dictionary<string, object>> Tasks = new List<Dictionary<string, object>>();
    long lastBackup;
    public bool Recovered { get; private set; }
    public StateStore(string root) {
      Root = root; Directory.CreateDirectory(root);
      Settings = Defaults();
      string file = Path.Combine(root, "pulse-state.json");
      SweepTemps();
      string previous=file+".bak";
      if(!File.Exists(file)&&!File.Exists(previous)) return;
      var data=ReadValid(file);
      if(data==null) {
        data=ReadValid(previous);
        if(data==null) throw new InvalidDataException("Download state is unreadable; original files were preserved. Restore a verified backup before continuing.");
        if(File.Exists(file)) File.Move(file,file+".corrupt-"+Guid.NewGuid().ToString("N"));
        // A recovered generation can be older than the current download set.
        // Keep it paused rather than replaying stale queued work.
        foreach(var task in J.List(J.Get(data,"tasks")).Select(J.Map))
          if(new [] {"queued","connecting","downloading","verifying"}.Contains(J.Str(task,"status"))) task["status"]="paused";
        J.Atomic(file,ProtectedRequestState.Document(J.Get(data,"settings"),J.List(J.Get(data,"tasks")))); Recovered=true;
        File.AppendAllText(Path.Combine(root,"state-recovery.log"),DateTime.UtcNow.ToString("o")+" Restored previous valid state; pending jobs paused.\r\n");
      }
      // Preserve a one-time copy before a different runtime writes this profile.
      string backup=Path.Combine(root,"pulse-state.before-native.json");
      if(!File.Exists(backup)) File.Copy(file,backup);
      foreach(var item in J.Map(J.Get(data,"settings"))) Settings[item.Key]=item.Value;
      Tasks=J.List(J.Get(data,"tasks")).Select(J.Map).ToList();
    }
    Dictionary<string,object> ReadValid(string file) {
      if(!File.Exists(file)) return null;
      try {
        if(new FileInfo(file).Length>64L*1024*1024) return null;
        var data=J.Map(J.Decode(File.ReadAllText(file)));
        if(J.Num(data,"version")!=1 || !(J.Get(data,"settings") is Dictionary<string,object>)) return null;
        object raw=J.Get(data,"tasks");
        if(!(raw is object[])&&!(raw is System.Collections.ArrayList)) return null;
        var tasks=J.List(raw).Select(J.Map).ToArray();
        if(tasks.Any(t=>String.IsNullOrWhiteSpace(J.Str(t,"id")))||tasks.Select(t=>J.Str(t,"id")).Distinct().Count()!=tasks.Length) return null;
        data["settings"]=ProtectedRequestState.LoadSettings(J.Get(data,"settings"));
        data["tasks"]=tasks.Select(ProtectedRequestState.LoadTask).ToArray();
        return data;
      } catch(IOException) { return null; } catch(UnauthorizedAccessException) { return null; }
        catch(ArgumentException) { return null; } catch(InvalidOperationException) { return null; }
    }
    void SweepTemps() {
      try {
        foreach(string path in Directory.GetFiles(Root,"pulse-state.json.*.tmp")) {
          if(!System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),@"^pulse-state\.json\.[0-9a-f]{32}\.tmp$")) continue;
          try { if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0&&File.GetLastWriteTimeUtc(path)<DateTime.UtcNow.AddHours(-1)) File.Delete(path); } catch(IOException) { } catch(UnauthorizedAccessException) { }
        }
      } catch(IOException) { } catch(UnauthorizedAccessException) { }
    }
    public static Dictionary<string, object> Defaults() {
      string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
      return J.Obj("downloadDir", downloads, "maxConcurrent", 3, "connections", 8, "hostMaxConnections", 16, "globalSpeedLimit", 0, "fusionRoutes", new object[0], "adaptiveBlocks", true,"adaptiveTailSplit",false,"hedgedPrefix",false, "bodyIdleSeconds", 30, "quotaDailyBytes",0L,"quotaWeeklyBytes",0L,"quotaMonthlyBytes",0L,"siteRules",new object[0],"destinationRules",new object[0], "queueRules",new object[0],"feedRules",new object[0],"torrentWatch",J.Obj("folder","","queueId","main","enabled",false),"slowMode",false,"slowModeLimit",262144,
        "torrentDownloadLimit", 0, "torrentUploadLimit", 0, "proxyMode", "direct", "minimizeToTray", true,
        "sidebarAlwaysOpen", false, "showProgressWindow", true, "language", "en", "theme", "dark", "clipboardWatch", true,
        "notifyOnComplete", true,"quietNotifications",true, "ytDlpPath", "", "ffmpegPath", "", "torrentPort", 51413,
        "seedAfterComplete", false, "proxy", "", "userAgent", "Baran Download Manager/2.0",
        "autoResume", true, "launchAtStartup", true, "automationEnabled", false, "rpcEnabled",false,"rpcPort",6800,"archiveTestEnabled", true, "archiveTestMaxMiB", 4096, "archiveToolPath", "", "cookiesBrowser", "", "cookiesFile", "", "githubToken", "", "vpnInterfaceId", "", "wakeToRun", false);
    }
    public void Save() { lock (Gate) {
      string file=Path.Combine(Root,"pulse-state.json");
      bool rotate=File.Exists(file)&&J.Now()-lastBackup>=600000&&ReadValid(file)!=null;
      J.Atomic(file,ProtectedRequestState.Document(Settings,Tasks),rotate?file+".bak":null);
      if(rotate) lastBackup=J.Now();
    } }
    public void Patch(Dictionary<string, object> patch) {
      lock (Gate) {
        foreach (var key in patch.Keys) if (!Settings.ContainsKey(key)) throw new Exception("Unknown setting: " + key);
        var proposed = new Dictionary<string, object>(Settings);
        foreach (var entry in patch) proposed[entry.Key] = entry.Value;
        if (J.Num(proposed, "connections") < 1 || J.Num(proposed, "connections") > 32 || J.Num(proposed, "maxConcurrent") < 1 || J.Num(proposed, "maxConcurrent") > 10) throw new Exception("Invalid connection or queue limit");
        if(J.Num(proposed,"hostMaxConnections")<1||J.Num(proposed,"hostMaxConnections")>64) throw new Exception("Invalid shared HTTP host connection limit");
        if (J.Num(proposed, "archiveTestMaxMiB") < 1 || J.Num(proposed, "archiveTestMaxMiB") > 65536 || !ArchiveIntegrity.ValidToolPath(J.Str(proposed,"archiveToolPath"))) throw new Exception("Invalid archive test limit or absolute 7-Zip executable path");
        foreach (var key in new [] { "globalSpeedLimit", "torrentDownloadLimit", "torrentUploadLimit" }) if (J.Num(proposed, key) < 0) throw new Exception("Speed limits cannot be negative");
        if (!new [] { "direct", "system", "manual" }.Contains(J.Str(proposed, "proxyMode"))) throw new Exception("Invalid proxy mode");
        var fusion=FusionProfile.Parse(J.Get(proposed,"fusionRoutes",new object[0]));
        if(fusion.Length>0&&(J.Str(proposed,"vpnInterfaceId").Length>0||J.Str(proposed,"proxyMode")!="direct"))throw new Exception("Multiple interfaces require Direct mode and no exclusive VPN binding");
        QueueRule.ParseAll(J.Get(proposed,"queueRules",new object[0]));
        SiteRule.ParseAll(J.Get(proposed,"siteRules",new object[0]));
        DestinationRule.ParseAll(J.Get(proposed,"destinationRules",new object[0]));
        if(J.Num(proposed,"rpcPort")<1024||J.Num(proposed,"rpcPort")>65535)throw new ArgumentException("Invalid local RPC port");
        FeedRule.ParseAll(J.Get(proposed,"feedRules",new object[0]));
        TorrentWatch.Parse(J.Get(proposed,"torrentWatch",J.Obj()));
        foreach(string key in new[]{"quotaDailyBytes","quotaWeeklyBytes","quotaMonthlyBytes"})if(J.Num(proposed,key)<0||J.Num(proposed,key)>1125899906842624L)throw new ArgumentException("Invalid HTTP data budget");
        if(J.Num(proposed,"slowModeLimit")<1024||J.Num(proposed,"slowModeLimit")>1099511627776L)throw new ArgumentException("Invalid slow mode limit");
        if(J.Num(proposed,"bodyIdleSeconds")<2||J.Num(proposed,"bodyIdleSeconds")>180)throw new Exception("Invalid response idle timeout");
        if (J.Str(proposed, "vpnInterfaceId").Length > 0 && J.Str(proposed, "proxyMode") != "direct") throw new Exception("VPN interface binding requires Direct mode; proxy chaining is not supported");
        if (J.Str(proposed, "proxyMode") == "manual") {
          var proxy = new Uri(J.Str(proposed, "proxy"));
          if (!new [] { "http", "https", "socks5", "socks5h" }.Contains(proxy.Scheme) || !String.IsNullOrEmpty(proxy.UserInfo)) throw new Exception("Use an HTTP(S) or SOCKS5 proxy without embedded credentials");
        }
        Settings = proposed; Save();
      }
    }
    public string Proxy(string url) {
      string mode = J.Str(Settings, "proxyMode");
      if (mode == "manual") return J.Str(Settings, "proxy");
      if (mode != "system") return "";
      var target = J.Url(url); var proxy = WebRequest.GetSystemWebProxy();
      var resolved = proxy.GetProxy(target);
      return resolved == null || resolved == target || proxy.IsBypassed(target) ? "" : resolved.AbsoluteUri;
    }
  }
}
