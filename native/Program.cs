using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Baran {
  static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string type, string title);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr handle, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
    [STAThread] static int Main(string[] args) {
      string root = AppDomain.CurrentDomain.BaseDirectory;
      if (args.Contains("--remove-wake-task")) { try { new WakeScheduler(Path.Combine(root, "Baran Download Manager.exe"), false).Sync(false, 0); return 0; } catch { return 1; } }
      int profileAt = Array.IndexOf(args, "--profile");
      string profile = profileAt >= 0 && args.Length > profileAt + 1 ? Path.GetFullPath(args[profileAt + 1]) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Baran");
      if (args.Contains("--repair-browser-hosts")) { try { BrowserRegistration.RepairInstalled(root, profile, Application.ExecutablePath); return 0; } catch { return 1; } }
      if (args.Contains("--test-driver")) return Driver(profile, root).GetAwaiter().GetResult();
      if(args.Contains("--headless-stop"))return HeadlessHost.Stop();
      bool headless=args.Contains("--headless");
      bool backgroundStart = ViewStartup.IsBackgroundLaunch(args);
      try {
        bool owner; using (var mutex = new Mutex(true, "Local\\BaranNative-" + Environment.UserName, out owner)) {
          if (!owner) { if(headless)return 1; if (backgroundStart) return 0; var window = FindWindow(null, "Baran Download Manager"); if (window != IntPtr.Zero) { ShowWindow(window, 9); SetForegroundWindow(window); } return 0; }
          if (profileAt < 0) foreach (var other in Process.GetProcessesByName("Baran Download Manager")) {
            try { if (other.Id != Process.GetCurrentProcess().Id && File.Exists(Path.Combine(Path.GetDirectoryName(other.MainModule.FileName), "resources", "app.asar"))) { MessageBox.Show("Close the previous Electron version of Baran before starting the native version. Your settings and partial files will be preserved.", "Baran Download Manager"); return 1; } } catch { }
          }
          if(headless)return HeadlessHost.Run(profile,root);
          SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
          Application.Run(new Shell(root, profile, profileAt >= 0, backgroundStart)); return 0;
        }
      } catch (Exception error) { if(!headless)MessageBox.Show(error.Message, "Baran Download Manager", MessageBoxButtons.OK, MessageBoxIcon.Error); return 1; }
    }
    static async Task<int> Driver(string profile, string root) {
      object output = new object();
      Action<object> write = value => { lock (output) Console.WriteLine(J.Encode(value)); };
      using (var app = new Core(profile, root, value => write(J.Obj("event", value)), true)) {
        var testPipeName = Environment.GetEnvironmentVariable("BARAN_NATIVE_TEST_PIPE");
        using (var testBridge = String.IsNullOrEmpty(testPipeName) ? null : new BrowserPipe(app, testPipeName)) {
        string line;
        while ((line = Console.ReadLine()) != null) {
          object id = null;
          try { var request = J.Decode(line); id = J.Get(request, "id"); var result = await app.Invoke(J.Str(request, "method"), J.List(J.Get(request, "args"))).ConfigureAwait(false); write(J.Obj("id", id, "result", result)); }
          catch (Exception error) { write(J.Obj("id", id, "error", error.Message)); }
        }
        await app.Stop().ConfigureAwait(false);
        }
      }
      return 0;
    }
  }
  sealed class Shell : Form {
    readonly Dictionary<string, ProgressWindow> progressWindows = new Dictionary<string, ProgressWindow>();
    readonly HashSet<string> progressShown = new HashSet<string>();
    CoreWebView2Environment webEnvironment;
    readonly WebView2 web = new WebView2(); readonly string root; readonly bool testing, backgroundStart;
    readonly Core core; readonly NotifyIcon tray = new NotifyIcon(); readonly System.Windows.Forms.Timer clipboardTimer = new System.Windows.Forms.Timer();
    readonly CompletionBatch completionBatch=new CompletionBatch();
    readonly System.Windows.Forms.Timer notificationTimer=new System.Windows.Forms.Timer();
    readonly WindowPlacement placement;
    readonly LatestBackgroundWork placementWrites=new LatestBackgroundWork();
    readonly System.Windows.Forms.Timer placementTimer = new System.Windows.Forms.Timer();
    BrowserPipe browserPipe; bool quitting, stopping, stopped; string lastClipboard = "";
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wparam, IntPtr lparam);
    protected override CreateParams CreateParams {
      get {
        var value = base.CreateParams;
        // Keep the custom title bar, but let Windows own resizing/sizing loops.
        value.Style |= 0x00040000; // WS_THICKFRAME
        return value;
      }
    }
    public Shell(string directory, string profile, bool test, bool background) {
      AccessibleName="Baran Download Manager"; web.AccessibleName="Baran download list and controls";
      root = directory; testing = test; backgroundStart = background;
      placement = new WindowPlacement(profile);
      Text = "Baran Download Manager"; FormBorderStyle = FormBorderStyle.None; BackColor = Color.FromArgb(15, 23, 42);
      var area = (placement.NormalBounds.IsEmpty ? Screen.FromPoint(Cursor.Position) : Screen.FromRectangle(placement.NormalBounds)).WorkingArea;
      StartPosition = FormStartPosition.Manual; Bounds = WindowPlacement.Fit(placement.NormalBounds, area);
      MinimumSize = new Size(Math.Min(720, Width), Math.Min(480, Height)); Padding = new Padding(WindowFrame.Edge);
      string icon = Path.Combine(root, "icon.ico"); if (File.Exists(icon)) Icon = new Icon(icon);
      web.Dock = DockStyle.Fill; Controls.Add(web);
      core = new Core(profile, root, Post, testing); core.Ui = Ui; core.RevealBrowserImport = () => { if (!IsDisposed) BeginInvoke(new Action(Reveal)); };
      BackColor = ViewStartup.Background(core.Store.Settings); web.DefaultBackgroundColor = BackColor;
      placementTimer.Interval = 500; placementTimer.Tick += (s, e) => { placementTimer.Stop(); SavePlacement(); };
      LocationChanged += (s, e) => { if (IsHandleCreated && !stopping) { placementTimer.Stop(); placementTimer.Start(); } };
      ResizeEnd += (s, e) => SavePlacement();
      if (placement.Maximized) { WindowState = FormWindowState.Maximized; Padding = new Padding(0); }
      tray.Icon = Icon; tray.Text = "Baran Download Manager"; tray.Visible = true;
      var menu = new ContextMenuStrip(); menu.Items.Add("Open Baran", null, (s, e) => Reveal());
      menu.Items.Add("Downloads in progress", null, async (s, e) => { foreach (string id in await Task.Run(()=>core.ActiveTaskIds())) { try { await OpenProgress(id); } catch (Exception error) { core.Toast("error", "Download window could not open: " + error.Message); } } });
      var snoozeItem=menu.Items.Add("Snooze notifications (30 min)",null,(s,e)=>completionBatch.Snooze(TransferMetrics.Clock));
      var resumeItem=menu.Items.Add("Resume notifications",null,(s,e)=>{completionBatch.Resume();FlushNotifications();});
      menu.Opening+=(s,e)=>{bool fa=J.Str(core.Store.Settings,"language")=="fa";snoozeItem.Text=fa?"تعویق اعلان‌ها (۳۰ دقیقه)":"Snooze notifications (30 min)";resumeItem.Text=fa?"ازسرگیری اعلان‌ها":"Resume notifications";};
      menu.Items.Add("Quit", null, (s, e) => { quitting = true; Close(); }); tray.ContextMenuStrip = menu;
      notificationTimer.Interval=1000;notificationTimer.Tick+=(s,e)=>FlushNotifications();if(!testing)notificationTimer.Start();
      tray.DoubleClick += (s, e) => Reveal();
      // WinForms shows its main form once to initialize WebView2. Keep that first
      // paint transparent for a background launch and hide before awaiting setup.
      if (backgroundStart) Opacity = 0;
      Shown += async (s, e) => { if (backgroundStart) { Hide(); Opacity = 1; } try { await Initialize(); } catch (Exception error) { MessageBox.Show(this, "WebView2 could not start. Install Microsoft's Evergreen WebView2 Runtime, then reopen Baran.\n\n" + error.Message, Text); quitting = true; Close(); } };
      Resize += (s, e) => {
        Padding = new Padding(WindowState == FormWindowState.Maximized ? 0 : WindowFrame.Edge);
        if (IsHandleCreated && !stopping) { placementTimer.Stop(); placementTimer.Start(); }
        if (WindowState == FormWindowState.Minimized && J.Bool(core.Store.Settings, "minimizeToTray")) Hide(); Post(J.Obj("type", "window:state", "maximized", WindowState == FormWindowState.Maximized));
      };
      FormClosing += async (s, e) => {
        if(stopping){e.Cancel=!stopped;return;}
        SavePlacement();
        if (!quitting && J.Bool(core.Store.Settings, "minimizeToTray")) { e.Cancel = true; Hide(); return; }
        if (!stopping) {
          e.Cancel = true; stopping = true; Hide(); clipboardTimer.Stop(); placementTimer.Stop(); notificationTimer.Stop();notificationTimer.Dispose(); if (browserPipe != null) browserPipe.Dispose();
          foreach (var progress in progressWindows.Values.ToArray()) progress.Close();
          try { await Task.Run(()=>core.Stop()); await placementWrites.Drain(); } catch (Exception) {
            // Do not write raw request errors or perform slow profile I/O on
            // the closing UI thread. The state writer preserves its backup.
          }
          placementTimer.Stop(); placementTimer.Dispose(); tray.Visible = false; tray.Dispose(); web.Dispose(); stopped=true;BeginInvoke(new Action(Close));
        }
      };
      clipboardTimer.Interval = 1200;
      clipboardTimer.Tick += (s, e) => {
        if (!J.Bool(core.Store.Settings, "clipboardWatch")) return;
        try { if (Clipboard.ContainsText()) { string value = Clipboard.GetText().Trim(); if (value == lastClipboard) return; lastClipboard = value; if (value.Length < 8192 && (value.StartsWith("https://") || value.StartsWith("http://") || value.StartsWith("magnet:?"))) Post(J.Obj("type", "clipboard:url", "url", value)); } } catch { }
      };
    }
    async Task Initialize() {
      // Use the installed Evergreen runtime, never a bundled Chromium directory.
      var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(core.Store.Root, "webview2"), null);
      webEnvironment = environment;
      await web.EnsureCoreWebView2Async(environment);
      core.Runtime = environment.BrowserVersionString;
      web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
      web.CoreWebView2.Settings.AreDevToolsEnabled = testing;
      web.CoreWebView2.Settings.IsStatusBarEnabled = false;
      web.CoreWebView2.Settings.AreHostObjectsAllowed = false;
      web.CoreWebView2.SetVirtualHostNameToFolderMapping("baran.local", Path.Combine(root, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
      await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(ViewStartup.Script(core.Store.Settings));
      await web.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(root, "bridge.js")));
      web.CoreWebView2.WebMessageReceived += async (s, e) => {
        if (!e.Source.StartsWith("https://baran.local/", StringComparison.Ordinal)) return;
        object id = null;
        try {
          string text = e.TryGetWebMessageAsString(); if (text.Length > 64 * 1024 * 1024) throw new Exception("IPC request exceeds 64 MB");
          var request = J.Decode(text); id = J.Get(request, "id");
          object result = await Task.Run(() => core.Invoke(J.Str(request, "method"), J.List(J.Get(request, "args"))));
          if (J.Str(request, "method") == "snapshot") J.Map(J.Get(result, "system"))["maximized"] = WindowState == FormWindowState.Maximized;
          web.CoreWebView2.PostWebMessageAsJson(J.Encode(J.Obj("id", id, "result", result)));
        } catch (Exception error) { if (!web.IsDisposed) web.CoreWebView2.PostWebMessageAsJson(J.Encode(J.Obj("id", id, "error", error.Message))); }
      };
      web.CoreWebView2.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith("https://baran.local/", StringComparison.Ordinal)) { e.Cancel = true; External(e.Uri); } };
      web.CoreWebView2.NewWindowRequested += (s, e) => { e.Handled = true; External(e.Uri); };
      web.CoreWebView2.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
      web.CoreWebView2.Navigate("https://baran.local/index.html");
      if (!testing) { browserPipe = new BrowserPipe(core); try { ApplySettings(); } catch (Exception error) { core.Toast("error", "Startup registration could not be applied: " + error.Message); } clipboardTimer.Start(); }
    }
    void Reveal() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
    void Post(object value) {
      if (IsDisposed || !IsHandleCreated) return; string json = J.Encode(J.Obj("event", value));
      BeginInvoke(new Action(() => {
        if (IsDisposed || stopping) return;
        if (J.Str(value, "type") == "settings") { BackColor = ViewStartup.Background(J.Get(value, "settings")); web.DefaultBackgroundColor = BackColor; }
        foreach (var progress in progressWindows.Values.ToArray()) progress.Post(value);
        if (!testing && (!backgroundStart || Visible) && webEnvironment != null && J.Bool(core.Store.Settings, "showProgressWindow", true) && J.Str(value, "type") == "task:update") {
          var task = J.Get(value, "task"); string id = J.Str(task, "id");
          if (new [] { "connecting", "downloading" }.Contains(J.Str(task, "status")) && !progressShown.Contains(id)) {
            try { OpenProgressWithTask(id,task); } catch (Exception error) { progressShown.Add(id); core.Toast("error", "Download window could not open: " + error.Message); }
          }
        }
        if (web.CoreWebView2 != null && !web.IsDisposed) web.CoreWebView2.PostWebMessageAsJson(json);
        if (!testing && J.Bool(core.Store.Settings,"notifyOnComplete")&&J.Str(value,"type")=="download:finished")completionBatch.Add(J.Str(value,"id"),J.Str(value,"outcome"),TransferMetrics.Clock);
      }));
    }
    void FlushNotifications(){
      if(stopping||testing)return;
      bool quiet=false;
      if(J.Bool(core.Store.Settings,"quietNotifications",true)){
        int state;try{quiet=SHQueryUserNotificationState(out state)==0&&state!=5;}catch{quiet=false;}
      }
      var result=completionBatch.Drain(TransferMetrics.Clock,quiet,J.Bool(core.Store.Settings,"notifyOnComplete"));
      if(result==null)return;
      long complete=J.Num(result,"complete"),uncheckedCount=J.Num(result,"unchecked"),errors=J.Num(result,"error");
      bool fa=J.Str(core.Store.Settings,"language")=="fa";
      string message=fa?complete+" تکمیل‌شده · "+uncheckedCount+" بررسی ناقص · "+errors+" خطا":complete+" completed · "+uncheckedCount+" verification incomplete · "+errors+" failed";
      tray.ShowBalloonTip(5000,"Baran Download Manager",message,errors>0?ToolTipIcon.Warning:ToolTipIcon.Info);
    }
    static void External(string url) { try { J.Url(url); Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
    async Task OpenProgress(string id) {
      var task=await Task.Run(()=>core.Find(id).Data);
      OpenProgressWithTask(id,task);
    }
    void OpenProgressWithTask(string id,object task) {
      if(IsDisposed||stopping)return;
      ProgressWindow progress;
      if (progressWindows.TryGetValue(id, out progress) && !progress.IsDisposed) { progress.Reveal(); return; }
      if (webEnvironment == null) throw new Exception("Wait for the main window to finish loading");
      progress = new ProgressWindow(core, root, webEnvironment, id, task, Icon, Screen.FromControl(this).WorkingArea);
      progressWindows[id] = progress; progressShown.Add(id);
      progress.FormClosed += (s, e) => { ProgressWindow current; if (progressWindows.TryGetValue(id, out current) && Object.ReferenceEquals(current, progress)) progressWindows.Remove(id); }; progress.Show();
    }
    void ApplySettings() {
      if (testing) return;
      using (var key = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run")) {
        if (J.Bool(core.Store.Settings, "launchAtStartup")) key.SetValue("Baran Download Manager", ViewStartup.RunCommand(Application.ExecutablePath));
        else key.DeleteValue("Baran Download Manager", false);
      }
    }
    Task<object> Ui(string method, object[] args) {
      if(method=="installVerifiedUpdate")return InstallVerifiedUpdate(args[0]);
      // Shell I/O can hang on an unplugged disk, UNC share or slow volume.
      // Keep filesystem probes and shell process launch outside the UI thread.
      if(method=="openTask"||method=="revealTask"||method=="revealDir"||method=="openExternal"){
        return Task.Run(new Func<object>(()=>{string first=args.Length>0?Convert.ToString(args[0]):"";
          if(method=="openExternal"){External(first);return null;}
          if(method=="revealDir"){if(Directory.Exists(first))Process.Start(new ProcessStartInfo(first){UseShellExecute=true});return null;}
          var task=core.Find(first).Data;string file=J.Str(task,"filePath"),dir=J.Str(task,"dir");
          if(method=="openTask"&&File.Exists(file))Process.Start(new ProcessStartInfo(file){UseShellExecute=true});
          else if(File.Exists(file))Process.Start("explorer.exe","/select,"+J.Quote(file));
          else if(Directory.Exists(dir))Process.Start(new ProcessStartInfo(dir){UseShellExecute=true});
          return null;
        }));
      }
      var result = new TaskCompletionSource<object>();
      BeginInvoke(new Action(async () => {
        try {
          object value = null; string first = args.Length > 0 ? Convert.ToString(args[0]) : "";
          switch (method) {
            case "openProgressWindow": await OpenProgress(first); break;
            case "dragWindow": ReleaseCapture(); SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero); break;
            case "applySettings": ApplySettings(); break;
            case "windowControl": if (first == "close") Close(); else if (first == "hide") Hide(); else if (first == "minimize") WindowState = FormWindowState.Minimized; else if (first == "maximize") WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; break;
            case "readClipboard": value = Clipboard.ContainsText() ? Clipboard.GetText() : ""; break;
            case "exportDiagnostics": {
              using(var dialog=new SaveFileDialog{Title="Export diagnostics / خروجی گزارش عیب‌یابی",Filter="Diagnostic log|*.jsonl",DefaultExt="jsonl",AddExtension=true,OverwritePrompt=true,FileName="Baran-diagnostics-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".jsonl"}){
                if(dialog.ShowDialog(this)==DialogResult.OK){
                  string selected=dialog.FileName;
                  await Task.Run(()=>core.Events.Export(selected,core.Version,core.Store.Settings,first));
                  value=J.Obj("path",selected);
                }
              }
              break;
            }
            case "chooseDir": using (var dialog = new FolderBrowserDialog { SelectedPath = first, Description = "Choose download folder" }) { if (dialog.ShowDialog(this) == DialogResult.OK) value = dialog.SelectedPath; } break;
            case "chooseTorrentFile": case "chooseCookiesFile": using (var dialog = new OpenFileDialog { Filter = method == "chooseTorrentFile" ? "Torrent files|*.torrent" : "Cookies text|*.txt|All files|*.*" }) {
              if (dialog.ShowDialog(this) == DialogResult.OK) value = dialog.FileName;
            } break;
            case "registerBrowserHost": RegisterBrowser(first, args.Length > 1 ? Convert.ToString(args[1]) : ""); break;
            case "openChromiumExtensionFolder": {
              string folder = Path.Combine(root, "extensions", "chromium");
              if (!Directory.Exists(folder)) throw new Exception("Bundled Chromium extension is missing; reinstall Baran");
              Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); break;
            }
            case "installFirefoxExtension": {
              if (testing) throw new Exception("Browser installation is disabled for isolated test profiles");
              string package = BrowserInstallation.Package(root), firefox = BrowserInstallation.FindFirefox();
              RegisterBrowser("firefox", ""); BrowserInstallation.Open(firefox, package);
              value = J.Obj("opened", true); break;
            }
            default: throw new Exception("Unsupported desktop action: " + method);
          }
          result.SetResult(value);
        } catch (Exception error) { result.SetException(error); }
      }));
      return result.Task;
    }
    async Task<object> InstallVerifiedUpdate(object plan){
      string helper=Path.Combine(root,"baran-update.exe"),app=Application.ExecutablePath;
      await Task.Run(()=>{
        using(var locked=new FileStream(helper,FileMode.Open,FileAccess.Read,FileShare.Read)){
        var result=UpdatePackage.Verify(J.Str(plan,"installer"),UpdatePackage.ReadManifest(J.Str(plan,"manifest")),app,core.Version);
        if(J.Str(ToolTrust.Inspect(helper,true),"certificateSha256")!=J.Str(result,"certificateSha256"))throw new System.Security.Cryptography.CryptographicException("Update helper publisher differs from the app");
        if(core.ActiveTaskIds().Length>0)throw new InvalidOperationException("Pause active downloads before installing the update");
        // Run outside the installation directory so Setup can replace the
        // packaged helper after the app exits. The copied bytes retain their
        // publisher signature and stay locked through process creation.
        string stagedHelper=Path.Combine(Path.GetDirectoryName(J.Str(plan,"installer")),"baran-update.exe");
        UpdatePackage.OrdinaryPath(Path.GetDirectoryName(stagedHelper));
        if(locked.Length>8*1024*1024)throw new InvalidDataException("Update helper exceeds its size limit");
        using(var output=new FileStream(stagedHelper,FileMode.CreateNew,FileAccess.Write,FileShare.None)){locked.CopyTo(output);output.Flush(true);}
        string arguments=Process.GetCurrentProcess().Id+" "+J.Quote(J.Str(plan,"installer"))+" "+J.Quote(J.Str(plan,"manifest"))+" "+J.Quote(app);
        using(var stagedLock=new FileStream(stagedHelper,FileMode.Open,FileAccess.Read,FileShare.Read)){
          if(J.Str(ToolTrust.Inspect(stagedHelper,true),"certificateSha256")!=J.Str(result,"certificateSha256"))throw new System.Security.Cryptography.CryptographicException("Staged update helper publisher differs from the app");
          Process.Start(new ProcessStartInfo(stagedHelper,arguments){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(stagedHelper)});
        }
        }
      }).ConfigureAwait(false);
      BeginInvoke(new Action(()=>{quitting=true;Close();}));return J.Obj("closing",true);
    }
    void RegisterBrowser(string browser, string extension) { BrowserRegistration.Register(root, core.Store.Root, Application.ExecutablePath, browser, extension); }
    void SavePlacement() {
      if (WindowState == FormWindowState.Minimized || IsDisposed || stopping) return;
      var normal=WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
      bool maximized=WindowState == FormWindowState.Maximized;
      placementWrites.Post(()=>{try{placement.Save(normal,maximized);}catch(IOException){}catch(UnauthorizedAccessException){}});
    }
    protected override void WndProc(ref Message message) {
      const int HitTest = 0x84; base.WndProc(ref message);
      if (message.Msg != HitTest || WindowState == FormWindowState.Maximized) return;
      var point = PointToClient(new Point((short)((long)message.LParam & 0xffff), (short)(((long)message.LParam >> 16) & 0xffff)));
      int hit = WindowFrame.HitTest(point, Size, false); if (hit != 1) message.Result = new IntPtr(hit);
    }
  }
}
