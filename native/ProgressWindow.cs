using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Baran {
  public static class ProgressAccess {
    public static bool Allows(string taskId, string method, object[] args) {
      return !String.IsNullOrEmpty(taskId) && args.Length > 0 && Convert.ToString(args[0]) == taskId &&
        new [] { "pauseTask", "resumeTask", "cancelTask", "retryTask", "revealTask", "openTask", "replaceUrl", "setTaskSpeedLimit", "setTaskChecksum", "setTaskCloseOnComplete", "exportDiagnostics" }.Contains(method);
    }
  }
  public static class ProgressPlacement {
    public static Rectangle Fit(Rectangle area) {
      int width = Math.Min(600, Math.Max(1, area.Width - 32));
      int height = Math.Min(600, Math.Max(1, area.Height - 32));
      return new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
    }
  }

  // A view of the existing task, sharing the application's engine and WebView2
  // environment. Closing this form never pauses, removes or restarts a task.
  sealed class ProgressWindow : Form {
    readonly Core core; readonly string root, taskId;
    readonly CoreWebView2Environment environment;
    readonly WebView2 web = new WebView2();
    readonly Panel loading = new Panel { Name = "progressNativeView" };
    readonly Label loadingFile = new Label { Name = "progressFileName" };
    readonly Label origin = new Label { Name = "progressOrigin" };
    readonly Label status = new Label { Name = "progressState" };
    readonly Label percent = new Label { Name = "progressPercent" };
    readonly Label bytes = new Label { Name = "progressBytes" };
    readonly Label speed = new Label { Name = "progressSpeed" };
    readonly Label eta = new Label { Name = "progressEta" };
    readonly Label fallbackError = new Label { Name = "progressFallbackError" };
    readonly Label closeHint = new Label();
    readonly Label badge = new Label();
    readonly ProgressBar progressBar = new ProgressBar { Name = "progressBar", Minimum = 0, Maximum = 1000, Style = ProgressBarStyle.Continuous };
    readonly Button pauseResume = new Button { Name = "progressPauseResume" };
    readonly Button openFile = new Button { Name = "progressOpenFile" };
    readonly Button openFolder = new Button { Name = "progressOpenFolder" };
    readonly Button hide = new Button { Name = "progressHide" };
    readonly System.Windows.Forms.Timer closeTimer = new System.Windows.Forms.Timer();
    readonly ProgressCompletion completion;
    readonly long openedAt = TransferMetrics.Clock;
    // Controller creation is serialized; each waiting form already displays its
    // real task and working native controls, independently of controller startup.
    static readonly SemaphoreSlim viewInitialization = new SemaphoreSlim(1, 1);
    object currentTask, presentationSettings;
    bool closeQueued, rendererReady, initializationFailed, actionBusy;
    string actionError = "";

    public ProgressWindow(Core app, string directory, CoreWebView2Environment runtime, string id, object initialTask, Icon icon, Rectangle area) {
      core = app; root = directory; environment = runtime; taskId = id;
      currentTask = ProtectedRequestState.PublicTask(initialTask);
      presentationSettings = Preferences(core.Store.Settings);
      completion = new ProgressCompletion(currentTask);
      Text = "Baran Download Manager"; Icon = icon; Font = new Font("Segoe UI", 9);
      StartPosition = FormStartPosition.Manual; Bounds = ProgressPlacement.Fit(area);
      MinimumSize = new Size(Math.Min(420, Width), Math.Min(360, Height));
      web.Dock = DockStyle.Fill; Controls.Add(web);
      BuildNativeView(); Controls.Add(loading); loading.BringToFront();
      closeTimer.Interval = 125; closeTimer.Tick += (s, e) => CheckCompletion();
      ApplyTask(currentTask);
      Trace("created");
      Shown += async (s, e) => {
        Trace("shown");
        // Force the useful native state to paint before any controller work.
        loading.Update(); Trace("native_presented");
        Trace("controller_queued");
        await viewInitialization.WaitAsync();
        try { if (!IsDisposed && !closeQueued) await Initialize(); }
        catch (Exception error) { if (!IsDisposed && !closeQueued) MarkRendererFailed(error); }
        finally { viewInitialization.Release(); }
      };
      FormClosed += (s, e) => Trace("closed");
      // A modeless Form.Close disposes its children. Do not separately dispose
      // WebView2 from FormClosed or synchronously inside a WebView2 callback.
    }

    static object Preferences(object settings) {
      return J.Obj("language", J.Str(settings, "language", "en"), "theme", J.Str(settings, "theme", "dark"));
    }
    bool Persian { get { return J.Str(presentationSettings, "language") == "fa"; } }
    void Trace(string phase) {
      core.Events.Log("window", "progress.lifecycle", phase == "renderer_failed" ? "warn" : "info", taskId,
        J.Obj("phase", phase, "durationMs", Math.Max(0, TransferMetrics.Clock - openedAt), "state", J.Str(currentTask, "status")));
    }
    static void LabelStyle(Label label, float size, bool bold) {
      label.Dock = DockStyle.Fill; label.AutoSize = false; label.AutoEllipsis = true;
      label.Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
      label.TextAlign = ContentAlignment.MiddleLeft; label.Margin = new Padding(0);
    }
    static void ButtonStyle(Button button) {
      button.AutoSize = true; button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
      button.MinimumSize = new Size(100, 38); button.Padding = new Padding(10, 4, 10, 4);
      button.FlatStyle = FlatStyle.Flat; button.FlatAppearance.BorderSize = 1;
      button.Margin = new Padding(0, 0, 8, 8); button.UseVisualStyleBackColor = false;
    }
    void BuildNativeView() {
      const int minimumContentHeight = 452;
      loading.Dock = DockStyle.Fill; loading.Padding = new Padding(22); loading.AutoScroll = true;
      // A Fill-docked child does not establish its parent's scroll extent.
      // Give the scroll host an explicit, fixed content extent (including its
      // padding), independent of the child's current DisplayRectangle layout.
      loading.AutoScrollMinSize = new Size(0, minimumContentHeight + loading.Padding.Vertical);
      var layout = new TableLayoutPanel { Dock = DockStyle.Fill, MinimumSize = new Size(0, minimumContentHeight), ColumnCount = 1, RowCount = 7, Margin = new Padding(0) };
      layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      foreach (int height in new [] { 86, 44, 18, 106 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
      layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
      layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
      layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
      var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = new Padding(0, 0, 0, 14) };
      header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
      header.RowStyles.Add(new RowStyle(SizeType.Percent, 65)); header.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
      LabelStyle(badge, 22, true); badge.Text = "↓"; badge.TextAlign = ContentAlignment.MiddleCenter; badge.Margin = new Padding(0, 5, 12, 8);
      header.Controls.Add(badge, 0, 0); header.SetRowSpan(badge, 2);
      LabelStyle(loadingFile, 12, true); LabelStyle(origin, 9, false);
      header.Controls.Add(loadingFile, 1, 0); header.Controls.Add(origin, 1, 1); layout.Controls.Add(header, 0, 0);
      var statusRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
      statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70)); statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
      LabelStyle(status, 12, true); LabelStyle(percent, 16, true); percent.TextAlign = ContentAlignment.MiddleRight;
      statusRow.Controls.Add(status, 0, 0); statusRow.Controls.Add(percent, 1, 0); layout.Controls.Add(statusRow, 0, 1);
      progressBar.Dock = DockStyle.Fill; progressBar.Margin = new Padding(0, 2, 0, 7); layout.Controls.Add(progressBar, 0, 2);
      var metrics = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = new Padding(0, 10, 0, 0) };
      LabelStyle(bytes, 10, true); LabelStyle(speed, 10, false); LabelStyle(eta, 10, false);
      metrics.Controls.Add(bytes, 0, 0); metrics.Controls.Add(speed, 0, 1); metrics.Controls.Add(eta, 0, 2);
      for (int i = 0; i < 3; i++) metrics.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 3));
      layout.Controls.Add(metrics, 0, 3);
      LabelStyle(fallbackError, 9, false); fallbackError.TextAlign = ContentAlignment.TopLeft; fallbackError.Padding = new Padding(0, 10, 0, 0); layout.Controls.Add(fallbackError, 0, 4);
      var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, Margin = new Padding(0, 12, 0, 0) };
      foreach (var button in new [] { pauseResume, openFile, openFolder, hide }) { ButtonStyle(button); actions.Controls.Add(button); }
      pauseResume.Click += async (s, e) => { string state = J.Str(currentTask, "status"); await InvokeAction(new [] { "queued", "connecting", "downloading", "verifying" }.Contains(state) ? "pauseTask" : "resumeTask"); };
      openFile.Click += async (s, e) => await InvokeAction("openTask");
      openFolder.Click += async (s, e) => await InvokeAction("revealTask");
      hide.Click += (s, e) => Hide();
      layout.Controls.Add(actions, 0, 5);
      LabelStyle(closeHint, 9, false); closeHint.TextAlign = ContentAlignment.TopLeft; layout.Controls.Add(closeHint, 0, 6);
      loading.Controls.Add(layout);
    }

    void ApplyTask(object task) {
      currentTask = ProtectedRequestState.PublicTask(task);
      completion.Observe(currentTask, TransferMetrics.Clock);
      long total = Math.Max(0, J.Num(task, "size")), downloaded = Math.Max(0, J.Num(task, "downloaded"));
      string state = J.Str(task, "status"), fileName = J.Str(task, "fileName", J.Str(task, "name"));
      double progress = total > 0 ? Math.Min(100.0, downloaded * 100.0 / total) : state == "completed" ? 100 : 0;
      string ratio = progress.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "%";
      Text = (total > 0 ? ratio + " · " : "") + fileName + " — Baran";
      // The WebView owns presentation after its first render. Retain the latest
      // native state for recovery without restyling hidden controls on each tick.
      if (rendererReady && !initializationFailed) { UpdateCompletionTimer(); return; }
      loadingFile.Text = fileName; loadingFile.AccessibleName = Persian ? "نام فایل" : "File name";
      origin.Text = ProgressText.Origin(task); origin.RightToLeft = RightToLeft.No;
      status.Text = ProgressText.State(state, Persian);
      percent.Text = total > 0 || state == "completed" ? ratio : "—";
      progressBar.Value = Math.Max(0, Math.Min(1000, (int)Math.Round(progress * 10)));
      string received = ProgressText.Bytes(downloaded);
      string receivedValue = total > 0 || state == "completed"
        ? ProgressText.Value(received + " / " + ProgressText.Bytes(total), Persian)
        : ProgressText.Value(received, Persian) + " / " + (Persian ? "حجم نامشخص" : "Unknown size");
      bytes.Text = (Persian ? "دریافت‌شده: " : "Downloaded: ") + receivedValue;
      speed.Text = (Persian ? "سرعت انتقال: " : "Transfer rate: ") + (state == "downloading" ? ProgressText.Value(ProgressText.Bytes(J.Num(task, "speed")) + "/s", Persian) : "—");
      long seconds = Math.Max(0, J.Num(task, "eta"));
      eta.Text = (Persian ? "زمان باقی‌مانده: " : "Time left: ") + (state == "downloading" && seconds > 0 ? ProgressText.Value((seconds / 60).ToString() + ":" + (seconds % 60).ToString("00"), Persian) : "—");
      bool light = J.Str(presentationSettings, "theme") == "light";
      Color ink = light ? Color.FromArgb(15, 35, 60) : Color.FromArgb(225, 239, 255), muted = light ? Color.FromArgb(80, 100, 124) : Color.FromArgb(154, 174, 197), brand = Color.FromArgb(33, 150, 243);
      BackColor = ViewStartup.Background(presentationSettings); loading.BackColor = BackColor;
      // A crashed/disposed controller must not break the working native view.
      try { if (!web.IsDisposed && !initializationFailed) web.DefaultBackgroundColor = BackColor; }
      catch (InvalidOperationException) { } catch (COMException) { }
      loading.ForeColor = ink; loading.RightToLeft = Persian ? RightToLeft.Yes : RightToLeft.No;
      AccessibleName = Persian ? "پیشرفت دانلود" : "Download progress"; web.AccessibleName = AccessibleName;
      foreach (var label in new [] { loadingFile, status, bytes }) label.ForeColor = ink;
      foreach (var label in new [] { origin, speed, eta, closeHint }) label.ForeColor = muted;
      foreach (var label in new [] { loadingFile, status, bytes, speed, eta, fallbackError, closeHint }) label.TextAlign = Persian ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
      fallbackError.TextAlign = closeHint.TextAlign = Persian ? ContentAlignment.TopRight : ContentAlignment.TopLeft;
      percent.ForeColor = brand; badge.BackColor = brand; badge.ForeColor = Color.White; progressBar.ForeColor = brand;
      bool finished = state == "completed", active = new [] { "queued", "connecting", "downloading", "verifying" }.Contains(state);
      pauseResume.Text = active ? (Persian ? "توقف موقت" : "Pause") : (Persian ? "ادامه" : "Resume");
      openFile.Text = Persian ? "بازکردن فایل" : "Open file"; openFolder.Text = Persian ? "نمایش پوشه" : "Open folder"; hide.Text = Persian ? "پنهان‌کردن" : "Hide";
      pauseResume.Visible = !finished; openFile.Visible = finished;
      foreach (var button in new [] { pauseResume, openFile, openFolder, hide }) {
        button.ForeColor = ink; button.BackColor = light ? Color.FromArgb(225, 236, 250) : Color.FromArgb(20, 32, 49);
        button.FlatAppearance.BorderColor = light ? Color.FromArgb(185, 206, 232) : Color.FromArgb(53, 73, 98);
        button.Enabled = button == hide || !actionBusy;
      }
      (finished ? openFile : pauseResume).BackColor = brand; (finished ? openFile : pauseResume).ForeColor = Color.White;
      closeHint.Text = Persian ? "بستن یا پنهان‌کردن این پنجره، دانلود را متوقف نمی‌کند." : "Closing or hiding this window keeps the download running.";
      string taskError = J.Str(task, "error");
      fallbackError.ForeColor = Color.FromArgb(226, 95, 106);
      fallbackError.Text = actionError.Length > 0 ? actionError : taskError.Length > 0 ? Diagnostics.SanitizeText(taskError) : initializationFailed
        ? (Persian ? "نمایش پیشرفته بارگذاری نشد؛ وضعیت و کنترل‌های دانلود همچنان فعال‌اند." : "The detailed view could not load. Download status and controls remain available.") : "";
      UpdateCompletionTimer();
    }
    async Task InvokeAction(string method) {
      if (actionBusy || closeQueued || IsDisposed) return;
      object[] args = { taskId };
      if (!ProgressAccess.Allows(taskId, method, args)) return;
      actionBusy = true; actionError = ""; ApplyTask(currentTask);
      try { await Task.Run(() => core.Invoke(method, args)); }
      catch (Exception error) { actionError = Diagnostics.SanitizeText(error.Message); }
      finally { if (!IsDisposed && !Disposing && !closeQueued) { actionBusy = false; ApplyTask(currentTask); } }
    }
    void UpdateCompletionTimer() {
      if (closeQueued || IsDisposed || Disposing) return;
      if (completion.IsPresented && completion.HasPendingClose) closeTimer.Start(); else closeTimer.Stop();
    }
    void CheckCompletion() {
      if (completion.ShouldClose(TransferMetrics.Clock)) { Trace("completion_close"); RequestClose(); }
      else UpdateCompletionTimer();
    }
    void MarkRendererReady() {
      if (IsDisposed || Disposing || closeQueued || initializationFailed || rendererReady) return;
      rendererReady = true; loading.Hide(); web.BringToFront();
      completion.Present(TransferMetrics.Clock); UpdateCompletionTimer(); Trace("renderer_ready");
    }
    void MarkRendererFailed(Exception error) {
      if (IsDisposed || Disposing || closeQueued) return;
      core.Events.Error("window", "progress.renderer_failed", taskId, error,
        J.Obj("phase", "renderer_failed", "durationMs", Math.Max(0, TransferMetrics.Clock - openedAt), "state", J.Str(currentTask, "status")));
      initializationFailed = true; rendererReady = false;
      loading.Show(); loading.BringToFront(); ApplyTask(currentTask); loading.Update();
      completion.Present(TransferMetrics.Clock); UpdateCompletionTimer(); Trace("renderer_failed");
    }
    void RequestClose() {
      if (IsDisposed || Disposing || closeQueued || !IsHandleCreated) return;
      closeQueued = true; closeTimer.Stop();
      BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing) Close(); }));
    }
    public void Reveal() { if (IsDisposed || Disposing || closeQueued) return; Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
    protected override void Dispose(bool disposing) {
      if (disposing) { closeTimer.Stop(); closeTimer.Dispose(); }
      base.Dispose(disposing);
    }
    public void Post(object value) {
      if (IsDisposed || Disposing || closeQueued) return;
      string type = J.Str(value, "type"); var task = J.Get(value, "task");
      if (type == "task:remove" && J.Str(value, "id") == taskId) { RequestClose(); return; }
      if (type == "task:update" || type == "task:add") {
        if (J.Str(task, "id") != taskId) return;
        ApplyTask(task);
        value = J.Obj("type", type, "task", currentTask);
      } else if (type == "settings") {
        presentationSettings = Preferences(J.Get(value, "settings")); ApplyTask(currentTask);
        value = J.Obj("type", "settings", "settings", presentationSettings);
      } else return;
      try { if (!web.IsDisposed && web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsJson(J.Encode(J.Obj("event", value))); }
      catch (InvalidOperationException error) { MarkRendererFailed(error); }
      catch (COMException error) { MarkRendererFailed(error); }
    }
    async Task Initialize() {
      Trace("controller_start");
      await web.EnsureCoreWebView2Async(environment);
      if (IsDisposed || Disposing || closeQueued) return;
      Trace("controller_ready"); loading.BringToFront();
      var view = web.CoreWebView2;
      view.Settings.AreDefaultContextMenusEnabled = false; view.Settings.AreDevToolsEnabled = false;
      view.Settings.IsStatusBarEnabled = false; view.Settings.AreHostObjectsAllowed = false;
      view.SetVirtualHostNameToFolderMapping("baran.local", Path.Combine(root, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
      var snapshot = core.ProgressSnapshot(taskId); var tasks = J.List(J.Get(snapshot, "tasks"));
      if (tasks.Length == 0) { RequestClose(); return; }
      presentationSettings = Preferences(J.Get(snapshot, "settings")); ApplyTask(tasks[0]);
      await view.AddScriptToExecuteOnDocumentCreatedAsync(ViewStartup.Script(presentationSettings));
      await view.AddScriptToExecuteOnDocumentCreatedAsync("window.__baranProgress = " + J.Encode(snapshot) + ";");
      await view.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(root, "bridge.js")));
      if (IsDisposed || Disposing || closeQueued) return;
      view.PermissionRequested += (s, e) => e.State = CoreWebView2PermissionState.Deny;
      view.NewWindowRequested += (s, e) => e.Handled = true;
      view.NavigationStarting += (s, e) => { if (!e.Uri.StartsWith("https://baran.local/", StringComparison.Ordinal)) e.Cancel = true; };
      view.NavigationCompleted += (s, e) => { if (!e.IsSuccess) MarkRendererFailed(new InvalidOperationException("Progress navigation failed")); };
      view.ProcessFailed += (s, e) => MarkRendererFailed(new InvalidOperationException("Progress renderer process stopped"));
      view.WebMessageReceived += async (s, e) => {
        if (!e.Source.StartsWith("https://baran.local/", StringComparison.Ordinal)) return;
        object requestId = null;
        try {
          string text = e.TryGetWebMessageAsString(); if (text.Length > 65536) throw new Exception("Progress request exceeds 64 KB");
          var request = J.Decode(text); requestId = J.Get(request, "id");
          string method = J.Str(request, "method"); object[] args = J.List(J.Get(request, "args")); object result = null;
          if (method == "viewReady") {
            MarkRendererReady();
          } else if (method == "windowControl") {
            string action = args.Length == 0 ? "" : Convert.ToString(args[0]);
            if (action == "close") { RequestClose(); return; }
            if (action == "hide") Hide();
            else if (action == "minimize") WindowState = FormWindowState.Minimized;
          } else if (method == "progressSnapshot" || method == "snapshot") {
            if (args.Length != 0) throw new Exception("A progress snapshot cannot select another download");
            result = core.ProgressSnapshot(taskId);
          } else {
            if (!ProgressAccess.Allows(taskId, method, args)) throw new Exception("This window can only operate on its own download");
            result = await Task.Run(() => core.Invoke(method, args));
          }
          if (!IsDisposed && !closeQueued && !web.IsDisposed) view.PostWebMessageAsJson(J.Encode(J.Obj("id", requestId, "result", result)));
        } catch (Exception error) {
          try { if (!IsDisposed && !closeQueued && !web.IsDisposed) view.PostWebMessageAsJson(J.Encode(J.Obj("id", requestId, "error", error.Message))); }
          catch (InvalidOperationException failure) { MarkRendererFailed(failure); } catch (COMException failure) { MarkRendererFailed(failure); }
        }
      };
      view.Navigate("https://baran.local/progress.html?task=" + Uri.EscapeDataString(taskId)); Trace("navigation_started");
    }
  }
}
