using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.WinForms;
using Baran;

// Exercise the real modeless WinForms status view while controller creation is
// deliberately held behind its production semaphore. No WebView runtime starts,
// network request runs, owner profile opens or desktop file is launched.
class ProgressWindowFixture {
  static int checks;
  static readonly Type WindowType = typeof(Core).Assembly.GetType("Baran.ProgressWindow", true);
  static readonly ConcurrentQueue<object> Events = new ConcurrentQueue<object>();
  static readonly List<Form> Views = new List<Form>();
  static void Assert(bool value, string message) { checks++; if (!value) throw new Exception(message); }
  static object Call(Form view, string method, params object[] args) {
    try { return WindowType.GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(view, args); }
    catch (TargetInvocationException error) { throw error.InnerException ?? error; }
  }
  static T Control<T>(Form view, string name) where T : System.Windows.Forms.Control {
    var found = view.Controls.Find(name, true);
    Assert(found.Length == 1 && found[0] is T, "Expected one live native control: " + name);
    return (T)found[0];
  }
  static void Pump() {
    Application.DoEvents();
    object value;
    while (Events.TryDequeue(out value)) {
      foreach (var view in Views.ToArray()) if (!view.IsDisposed) Call(view, "Post", value);
    }
    Application.DoEvents();
  }
  static void Until(Func<bool> done, string message) {
    var watch = System.Diagnostics.Stopwatch.StartNew();
    while (!done() && watch.ElapsedMilliseconds < 5000) { Pump(); Thread.Sleep(10); }
    Assert(done(), message);
  }
  static Form Create(Core core, string package, string id, object task) {
    var view = (Form)Activator.CreateInstance(WindowType, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
      null, new object[] { core, package, null, id, task, null, new Rectangle(0, 0, 1280, 800) }, null);
    Views.Add(view);
    return view;
  }
  static Dictionary<string, object> State(string state, bool close = true) { return J.Obj("status", state, "closeProgressOnComplete", close); }
  static string TransferIdentity(Core core, string id) {
    var task = core.Find(id).Data;
    // The scheduler may update speed/timestamps while this isolated view test
    // pumps Windows messages. Only task identity and transfer state matter here.
    return J.Encode(J.Obj("id", J.Str(task, "id"), "status", J.Str(task, "status"), "downloaded", J.Num(task, "downloaded"),
      "size", J.Num(task, "size"), "filePath", J.Str(task, "filePath"), "startAt", J.Num(task, "startAt")));
  }
  static void CompletionPolicy() {
    var fast = new ProgressCompletion(State("downloading"));
    fast.Observe(State("completed"), 100);
    Assert(fast.HasPendingClose && !fast.ShouldClose(50000), "Completion before presentation cannot close an unseen view");
    fast.Present(50000);
    Assert(!fast.ShouldClose(51499) && fast.ShouldClose(51500), "Completed result gets its visible dwell after presentation");
    fast.Present(50500); fast.Observe(State("completed"), 51000);
    Assert(fast.ShouldClose(51500), "Repeated readiness and progress events do not postpone closure forever");
    fast.Observe(State("completed", false), 52000);
    Assert(!fast.HasPendingClose && !fast.ShouldClose(100000), "Disabling completion close keeps the task view open");
    fast.Observe(State("completed", true), 53000);
    Assert(!fast.ShouldClose(54499) && fast.ShouldClose(54500), "Re-enabling completion close starts a new visible dwell");

    var normal = new ProgressCompletion(State("downloading"));
    normal.Present(1000); normal.Observe(State("completed"), 10000);
    Assert(!normal.ShouldClose(11499) && normal.ShouldClose(11500), "A later completion dwells from completion rather than window creation");
    normal.Observe(State("error"), 12000);
    Assert(!normal.ShouldClose(20000), "Failure replaces a pending successful-completion close");

    var reopened = new ProgressCompletion(State("completed"));
    reopened.Present(1000); reopened.Observe(State("completed"), 2000);
    Assert(!reopened.HasPendingClose && !reopened.ShouldClose(999999), "Manually reopening a completed task does not immediately close it");
    reopened.Observe(State("paused"), 10000); reopened.Observe(State("completed"), 12000);
    Assert(reopened.ShouldClose(13500), "A new transfer completion after reopening can close normally");
    Console.WriteLine("PASS progress completion: fast completion retained before readiness, deterministic visible dwell, explicit preference and already-completed reopening");
  }

  [STAThread]
  static int Main(string[] args) {
    SemaphoreSlim initialization = null;
    bool held = false;
    try {
      Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
      CompletionPolicy();
      string profile = args[0], package = args[1]; Directory.CreateDirectory(profile);
      var store = new StateStore(profile);
      store.Settings["downloadDir"] = Path.Combine(profile, "downloads");
      store.Settings["launchAtStartup"] = false; store.Settings["autoResume"] = false;
      store.Settings["notifyOnComplete"] = false; store.Settings["clipboardWatch"] = false;
      store.Settings["language"] = "fa"; store.Settings["theme"] = "light";
      store.Settings["githubToken"] = "fixture-private-token"; store.Settings["proxy"] = "http://fixture-private-proxy.test";
      store.Settings["proxyMode"] = "direct"; store.Save();
      using (var core = new Core(profile, package, value => Events.Enqueue(value), true)) {
        Func<string, object> add = name => core.Invoke("addDownload", new object[] {
          J.Obj("url", "https://files.example.test/fixture.bin", "fileName", name, "startAt", J.Now() + 86400000L,
            "headers", J.Obj("Cookie", "fixture-private-cookie", "Authorization", "Bearer fixture-private-authorization"))
        }).GetAwaiter().GetResult();
        string own = J.Str(add("first.bin"), "id"), foreign = J.Str(add("foreign-private.bin"), "id");
        var row = core.Find(own);
        core.Patch(row, J.Obj("status", "downloading", "size", 4096L, "downloaded", 1024L, "speed", 512L, "eta", 6L, "connections", 1, "closeProgressOnComplete", true));
        var snapshot = core.ProgressSnapshot(own);
        Assert(J.Map(snapshot).Keys.OrderBy(x => x).SequenceEqual(new [] { "settings", "tasks" }), "Progress snapshot has no global stats, history, tools or drive fields");
        var tasks = J.List(J.Get(snapshot, "tasks"));
        Assert(tasks.Length == 1 && J.Str(tasks[0], "id") == own, "Snapshot only contains its own task");
        Assert(!J.Map(tasks[0]).ContainsKey("headers"), "Snapshot strips request headers");
        Assert(J.Map(J.Get(snapshot, "settings")).Keys.OrderBy(x => x).SequenceEqual(new [] { "language", "theme" }), "Only appearance preferences enter progress state");
        string encoded = J.Encode(snapshot);
        foreach (string secret in new [] { "fixture-private-cookie", "fixture-private-authorization", "fixture-private-token", "fixture-private-proxy", "foreign-private.bin" }) Assert(!encoded.Contains(secret), "Private or unrelated data excluded from progress snapshot");
        J.Map(J.Get(snapshot, "settings"))["theme"] = "dark";
        Assert(J.Str(core.Store.Settings, "theme") == "light", "Snapshot preferences are detached from mutable global settings");
        Assert(J.List(J.Get(core.ProgressSnapshot("missing-task"), "tasks")).Length == 0, "Removed or unknown task yields an empty scoped snapshot");
        Console.WriteLine("PASS progress snapshot: own public task and detached appearance only; no global history, stats, tool/drive fields or credentials");

        initialization = (SemaphoreSlim)WindowType.GetField("viewInitialization", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
        held = initialization.Wait(0); Assert(held, "Isolated controller gate begins available");
        using (var view = Create(core, package, own, row.Data)) {
          Assert(Control<Label>(view, "progressFileName").Text == "first.bin", "Constructor already contains the real filename");
          Assert(Control<Label>(view, "progressState").Text == "در حال دانلود", "Constructor already contains the current state in the saved language");
          Assert(Control<ProgressBar>(view, "progressBar").Value == 250, "Constructor already contains actual byte progress");
          Assert(Control<Label>(view, "progressBytes").Text.Contains("1 KiB") && Control<Label>(view, "progressBytes").Text.Contains("4 KiB"), "Constructor contains received and total bytes");
          Assert(Control<Label>(view, "progressOrigin").Text == "https://files.example.test", "Native source shows origin without private paths or credentials");
          Assert(view.BackColor == ViewStartup.Background(J.Obj("theme", "light")), "Saved theme applies before showing");
          view.Show(); Pump();
          Assert(Control<Panel>(view, "progressNativeView").Visible, "Useful status is visible while controller creation is blocked");
          Assert(Control<Button>(view, "progressPauseResume").Enabled && Control<Button>(view, "progressPauseResume").Visible, "Pause works before controller creation");
          Assert(Control<Panel>(view, "progressNativeView").RightToLeft == RightToLeft.Yes, "Native first view respects Persian direction");
          Assert(view.Controls.OfType<WebView2>().Single().CoreWebView2 == null, "The assertions precede WebView initialization");
          var nativePanel = Control<Panel>(view, "progressNativeView");
          using (var picture = new Bitmap(nativePanel.ClientSize.Width, nativePanel.ClientSize.Height)) {
            nativePanel.DrawToBitmap(picture, new Rectangle(Point.Empty, picture.Size));
            picture.Save(Path.Combine(profile, "native-progress-first-fa-light.png"), System.Drawing.Imaging.ImageFormat.Png);
          }
          view.Size = new Size(420, 360); view.PerformLayout(); Pump();
          Assert(nativePanel.AutoScroll && nativePanel.DisplayRectangle.Height > nativePanel.ClientSize.Height, "Minimum-size native status view has a scrollable surface");
          var hideButton = Control<Button>(view, "progressHide");
          nativePanel.ScrollControlIntoView(hideButton); Pump();
          Assert(Rectangle.Intersect(nativePanel.RectangleToScreen(nativePanel.ClientRectangle), hideButton.RectangleToScreen(hideButton.ClientRectangle)).Height > 0, "Actions remain reachable by scrolling the minimum-size status view");
          view.Size = new Size(600, 600); view.PerformLayout(); Pump();
          Call(view, "Post", J.Obj("type", "task:update", "task", core.Find(foreign).Data));
          Assert(Control<Label>(view, "progressFileName").Text == "first.bin", "Foreign task events cannot replace this window");
          Control<Button>(view, "progressPauseResume").PerformClick();
          Until(() => J.Str(row.Data, "status") == "paused" && Control<Button>(view, "progressPauseResume").Enabled, "Native Pause command changes its own engine task before WebView startup");
          Pump();
          Assert(J.Str(core.Find(foreign).Data, "status") == "queued", "Pause leaves unrelated task untouched");
          Assert(Control<Button>(view, "progressPauseResume").Text == "ادامه", "Actual native task event updates the action to Resume");
          string paused = TransferIdentity(core, own);
          Control<Button>(view, "progressHide").PerformClick(); Pump();
          Assert(!view.Visible && !view.IsDisposed && TransferIdentity(core, own) == paused, "Hide preserves the existing engine task");
          Call(view, "Reveal"); Pump();
          Assert(view.Visible, "The same task window can be revealed without creating another task");

          core.Patch(row, J.Obj("status", "completed", "downloaded", 4096L, "speed", 0L)); Pump();
          Assert(!view.IsDisposed && Control<Label>(view, "progressState").Text == "دانلود تکمیل شد", "A tiny transfer can display completion before its renderer exists");
          Assert(Control<ProgressBar>(view, "progressBar").Value == 1000 && Control<Button>(view, "progressOpenFile").Visible, "Fast completion exposes 100 percent and Open file immediately");
          string completed = TransferIdentity(core, own);
          Call(view, "MarkRendererReady");
          Assert(!view.IsDisposed, "Readiness does not instantly discard the completed result");
          Call(view, "RequestClose"); Until(() => view.IsDisposed, "Explicit close remains immediate even during automatic-close dwell");
          Assert(TransferIdentity(core, own) == completed, "Closing a completed view changes no task state or files");
        }

        using (var finished = Create(core, package, own, row.Data)) {
          finished.Show(); Pump(); Call(finished, "MarkRendererReady");
          var policy = (ProgressCompletion)WindowType.GetField("completion", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(finished);
          Assert(!policy.HasPendingClose, "Actual window reopened from completed task keeps its result available");
          finished.Close(); Pump();
        }

        core.Patch(row, J.Obj("status", "error", "error", "Fixture transfer stopped", "closeProgressOnComplete", false)); Pump();
        using (var failed = Create(core, package, own, row.Data)) {
          failed.Show(); Pump(); Call(failed, "MarkRendererFailed", new InvalidOperationException("fixture-private-runtime-detail"));
          Assert(!failed.IsDisposed && Control<Panel>(failed, "progressNativeView").Visible, "A renderer failure preserves the useful native view");
          Assert(Control<Label>(failed, "progressFallbackError").Text == "Fixture transfer stopped", "Actual download failure remains visible");
          Assert(Control<Button>(failed, "progressPauseResume").Enabled, "Native controls remain available after renderer failure");
          Call(failed, "MarkRendererReady");
          Assert(Control<Panel>(failed, "progressNativeView").Visible, "A late readiness callback cannot hide an established native fallback");
          Call(failed, "Post", J.Obj("type", "settings", "settings", J.Obj("language", "en", "theme", "dark", "githubToken", "fixture-other-secret")));
          Assert(Control<Label>(failed, "progressState").Text == "Download failed" && failed.BackColor == ViewStartup.Background(J.Obj("theme", "dark")), "Live appearance changes update the native status view");
          string beforeRemoval = TransferIdentity(core, own);
          Call(failed, "Post", J.Obj("type", "task:remove", "id", "foreign-id"));
          Assert(!failed.IsDisposed, "Foreign removal cannot close this window");
          Call(failed, "Post", J.Obj("type", "task:remove", "id", own)); Until(() => failed.IsDisposed, "Own removal closes only its view");
          Assert(TransferIdentity(core, own) == beforeRemoval, "Consuming a removal event does not issue another engine removal");
        }
        Console.WriteLine("PASS native progress view: real state and working Pause before controller initialization; fast completion, scoped events, hide/close, reopened results and useful renderer-failure fallback");
        initialization.Release(); held = false; Pump();
      }
      Console.WriteLine("PASS " + checks + " progress-window assertions");
      return 0;
    } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    finally {
      foreach (var view in Views) { if (!view.IsDisposed) view.Close(); view.Dispose(); }
      if (held) { initialization.Release(); Application.DoEvents(); }
    }
  }
}
