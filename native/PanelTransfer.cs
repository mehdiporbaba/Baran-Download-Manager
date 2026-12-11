using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Baran {
  // Baran consumes the browser's response once and keeps just its origin in history.
  public sealed class PanelTransfer : IDisposable {
    const int MaxChunk = 96 * 1024, MaxActive = 4, IdleMs = 90000;
    const long MaxSize = 1L << 40;
    const string Interrupted = "The browser transfer stopped before completion. / انتقال از مرورگر پیش از تکمیل متوقف شد.";
    static readonly HashSet<string> Extensions = new HashSet<string>(
      ("csv tsv txt log sql db sqlite xml json jsonl ndjson yaml yml md pdf doc docx xls xlsx ppt pptx odt ods rtf " +
       "zip 7z rar gz tgz tar bz2 tbz2 xz txz zst wpress bak backup dat bin jpg jpeg png gif bmp tif tiff webp avif " +
       "heic mp3 m4a wav flac ogg mp4 mkv webm avi mov m4v").Split(' '), StringComparer.OrdinalIgnoreCase);

    sealed class Transfer {
      public string Id, Name, Part;
      public long Expected, Received, Updated, Reported;
      public FileStream Output;
      public readonly byte[] Prefix = new byte[8192];
    }

    readonly Core core;
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    readonly Dictionary<string, Transfer> pending = new Dictionary<string, Transfer>();
    readonly Timer timer;
    bool closed;

    public PanelTransfer(Core app) {
      core = app;
      timer = new Timer(Expire, null, 5000, 5000);
    }

    static long Number(object value) {
      // Do not round fractions or coerce missing offsets, strings or bools.
      if (value is int || value is long) return Convert.ToInt64(value);
      throw new InvalidDataException("Expected an integer byte count");
    }

    static string FileName(string name) {
      if (String.IsNullOrWhiteSpace(name) || name.Length > 180 || name != J.SafeName(name) ||
          name.StartsWith(".") || name != Path.GetFileName(name) ||
          Regex.IsMatch(name, @"[\u202a-\u202e\u2066-\u2069]|^(?:CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³]) *\.", RegexOptions.IgnoreCase) ||
          !Extensions.Contains(Path.GetExtension(name).TrimStart('.')))
        throw new InvalidDataException("Unsupported panel download filename or extension");
      return name;
    }

    Dictionary<string,object> Start(object request) {
      if (pending.Count >= MaxActive) throw new InvalidOperationException("Too many concurrent browser transfers");
      var url = J.Url(J.Str(request, "url"));
      var finalUrl = J.Url(J.Str(request, "finalUrl", url.AbsoluteUri));
      if (!BrowserSessionPolicy.RequiresBrowser(url.AbsoluteUri) ||
          !url.GetLeftPart(UriPartial.Authority).Equals(finalUrl.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
          BrowserSessionPolicy.GoogleVerification(url) || BrowserSessionPolicy.GoogleVerification(finalUrl) ||
          BrowserSessionPolicy.IsSignIn(url) || BrowserSessionPolicy.IsSignIn(finalUrl))
        throw new InvalidDataException("Expected a same-origin WordPress or cPanel download");
      string type = J.Str(request, "contentType");
      if (type.Length > 512 || type.Any(Char.IsControl)) throw new InvalidDataException("Invalid content type");
      BrowserSessionPolicy.ValidateResponse(url, type);
      string name = FileName(J.Str(request, "fileName"));
      long size = Number(J.Get(request, "size", -1));
      if (size < -1 || size > MaxSize) throw new InvalidDataException("Invalid panel download size");

      // The sender cannot supply a folder or even a relative subdirectory.
      string folder = J.Str(core.Store.Settings, "downloadDir");
      if (!Path.IsPathRooted(folder)) throw new InvalidDataException("Select a downloads folder");
      folder = Path.GetFullPath(folder);
      DestinationRule.CheckFolder(folder);
      Directory.CreateDirectory(folder);
      DestinationRule.CheckFolder(folder);
      string token = Guid.NewGuid().ToString("N");
      string part = Path.Combine(folder, ".baran-panel-" + Guid.NewGuid().ToString("N") + ".part");
      var item = new Transfer {
        Name = name, Expected = size, Part = part,
        Output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true)
      };
      try {
        item.Id = core.BeginPanel(url.GetLeftPart(UriPartial.Authority), name, size);
        item.Updated = J.Now();
        pending.Add(token, item);
        return J.Obj("ok", true, "token", token, "offset", 0);
      } catch {
        Discard(token, item);
        throw;
      }
    }

    // MIME can be wrong on expired sessions. Inspect a bounded prefix across
    // chunks. Only this copy is decoded; original bytes go to disk unchanged.
    static void CheckPrefix(Transfer item, byte[] bytes) {
      if (item.Received >= item.Prefix.Length) return;
      int at = (int)item.Received, count = Math.Min(bytes.Length, item.Prefix.Length - at);
      Buffer.BlockCopy(bytes, 0, item.Prefix, at, count);
      string text = Encoding.UTF8.GetString(item.Prefix, 0, at + count).Replace("\0", "").TrimStart('\ufeff', '\ufffd').TrimStart();
      if (!text.StartsWith("<", StringComparison.Ordinal)) return;
      if (Regex.IsMatch(text, @"^(?:<!--[\s\S]*?-->\s*|<\?xml[^>]*>\s*)*<(?:!doctype\s+html|html|head|body|title|meta|script|form|input|iframe|div)\b",
          RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)))
        throw new InvalidDataException(BrowserSessionPolicy.BrowserMessage);
    }

    async Task Append(Transfer item, object request) {
      string data = J.Get(request, "data") as string;
      if (String.IsNullOrEmpty(data) || data.Length > MaxChunk / 3 * 4 || data.Length % 4 != 0)
        throw new InvalidDataException("Invalid panel chunk length");
      byte[] bytes;
      try { bytes = Convert.FromBase64String(data); }
      catch (FormatException) { throw new InvalidDataException("Invalid panel chunk encoding"); }
      if (bytes.Length == 0 || bytes.Length > MaxChunk || Convert.ToBase64String(bytes) != data ||
          item.Received + bytes.Length > (item.Expected < 0 ? MaxSize : item.Expected))
        throw new InvalidDataException("Invalid chunk encoding or panel download size");
      CheckPrefix(item, bytes);
      await item.Output.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
      item.Received += bytes.Length;
      item.Updated = J.Now();
      if (item.Updated - item.Reported >= 250) {
        core.UpdatePanel(item.Id, item.Received, null, null);
        item.Reported = item.Updated;
      }
    }

    string Publish(Transfer item) {
      if (item.Received == 0 || (item.Expected >= 0 && item.Expected != item.Received))
        throw new InvalidDataException("Incomplete panel download");
      item.Output.Flush(true);
      item.Output.Dispose();
      string folder = Path.GetDirectoryName(item.Part);
      DestinationRule.CheckFolder(folder);
      if ((File.GetAttributes(item.Part) & FileAttributes.ReparsePoint) != 0)
        throw new InvalidDataException("Invalid panel download path");
      if (Environment.OSVersion.Platform == PlatformID.Win32NT) InternetMark.Apply(item.Part);

      // Move within the download folder. File.Move cannot overwrite a file
      // created by a second download between the existence checks and rename.
      string stem = Path.GetFileNameWithoutExtension(item.Name), ext = Path.GetExtension(item.Name);
      for (int n = 0; n < 10000; n++) {
        string path = Path.Combine(folder, n == 0 ? item.Name : stem + " (" + n + ")" + ext);
        if (File.Exists(path) || Directory.Exists(path) || File.Exists(path + ".pulse-part") || File.Exists(path + ".pulse-meta")) continue;
        if (!core.PanelActive(item.Id)) throw new OperationCanceledException("Panel transfer canceled");
        try { File.Move(item.Part, path); return path; }
        catch (IOException) { if (!File.Exists(path) && !Directory.Exists(path)) throw; }
      }
      throw new IOException("Cannot find an available panel download filename");
    }

    public async Task<Dictionary<string,object>> Handle(object request) {
      await gate.WaitAsync().ConfigureAwait(false);
      try {
        if (closed) throw new ObjectDisposedException("PanelTransfer");
        string action = J.Str(request, "action");
        if (action == "panelStart") return Start(request);
        string token = J.Str(request, "token");
        Transfer item;
        if (token.Length != 32 || !pending.TryGetValue(token, out item))
          throw new InvalidOperationException("Unknown or expired panel transfer");
        try {
          if (action == "panelAbort") {
            Discard(token, item);
            return J.Obj("ok", true);
          }
          if (J.Now() - item.Updated >= IdleMs || !core.PanelActive(item.Id))
            throw new OperationCanceledException("Panel transfer canceled or expired");
          if (Number(J.Get(request, "offset")) != item.Received)
            throw new InvalidDataException("Unexpected panel transfer offset");
          if (action == "panelChunk") {
            await Append(item, request).ConfigureAwait(false);
            return J.Obj("ok", true, "offset", item.Received);
          }
          if (action != "panelEnd") throw new InvalidDataException("Unsupported panel command");
          string finalPath = Publish(item);
          pending.Remove(token);
          core.UpdatePanel(item.Id, item.Received, finalPath, null);
          return J.Obj("ok", true, "complete", true, "offset", item.Received);
        } catch {
          if (pending.ContainsKey(token)) Discard(token, item);
          throw;
        }
      } finally { gate.Release(); }
    }

    void Discard(string token, Transfer item) {
      pending.Remove(token);
      try { item.Output.Dispose(); } catch (IOException) { }
      try { File.Delete(item.Part); } catch (IOException) { } catch (UnauthorizedAccessException) { }
      if (item.Id != null) {
        try { core.UpdatePanel(item.Id, item.Received, null, Interrupted); }
        catch (Exception) { /* A failed settings save must not strand other streams. */ }
      }
    }

    void Expire(object state) {
      if (!gate.Wait(0)) return;
      try {
        foreach (var pair in pending.ToArray())
          if (J.Now() - pair.Value.Updated >= IdleMs || !core.PanelActive(pair.Value.Id))
            Discard(pair.Key, pair.Value);
      } finally { gate.Release(); }
    }

    public void Dispose() {
      timer.Dispose();
      gate.Wait();
      try {
        closed = true;
        foreach (var pair in pending.ToArray()) Discard(pair.Key, pair.Value);
      } finally { gate.Release(); }
    }
  }
}
