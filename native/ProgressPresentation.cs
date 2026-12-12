using System;
using System.Globalization;

namespace Baran {
  // The download can complete before its controller or renderer exists. Keep
  // automatic closing separate from transfer state and from explicit close/hide.
  public sealed class ProgressCompletion {
    public const long MinVisibleMilliseconds = 1500;
    bool armed, enabled, presented;
    string state;
    long completionVisibleAt = -1;
    public ProgressCompletion(object initialTask) {
      state = J.Str(initialTask, "status");
      armed = state != "completed";
      enabled = J.Bool(initialTask, "closeProgressOnComplete", true);
    }
    public bool IsPresented { get { return presented; } }
    public bool HasPendingClose { get { return armed && enabled && state == "completed"; } }
    public long CompletionVisibleAt { get { return completionVisibleAt; } }
    public void Observe(object task, long now) {
      state = J.Str(task, "status");
      enabled = J.Bool(task, "closeProgressOnComplete", true);
      if (state != "completed") armed = true;
      if (!HasPendingClose) completionVisibleAt = -1;
      else if (presented && completionVisibleAt < 0) completionVisibleAt = now;
    }
    public void Present(long now) {
      presented = true;
      if (HasPendingClose && completionVisibleAt < 0) completionVisibleAt = now;
    }
    public bool ShouldClose(long now) {
      return presented && HasPendingClose && completionVisibleAt >= 0 && now - completionVisibleAt >= MinVisibleMilliseconds;
    }
  }

  public static class ProgressText {
    // Keep a complete numeric/unit value together inside a Persian label.
    // Explicit LTR embedding is also supported by WinForms' GDI text renderer.
    public static string Value(string value, bool persian) {
      return persian ? "\u202a" + value + "\u202c" : value;
    }
    public static string Bytes(long bytes) {
      double value = Math.Max(0, bytes);
      string[] units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
      int unit = 0;
      while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
      return value.ToString(unit == 0 ? "0" : "0.#", CultureInfo.InvariantCulture) + " " + units[unit];
    }
    public static string State(string value, bool persian) {
      switch (value) {
        case "queued": return persian ? "در صف دانلود" : "Queued";
        case "connecting": return persian ? "در حال اتصال" : "Connecting";
        case "downloading": return persian ? "در حال دانلود" : "Downloading";
        case "verifying": return persian ? "در حال بررسی فایل" : "Verifying";
        case "completed": return persian ? "دانلود تکمیل شد" : "Download complete";
        case "paused": return persian ? "متوقف‌شده" : "Paused";
        case "canceled": return persian ? "لغوشده" : "Stopped";
        case "error": return persian ? "دانلود ناموفق" : "Download failed";
        default: return persian ? "دانلود" : "Download";
      }
    }
    public static string Origin(object task) {
      Uri uri;
      if (!Uri.TryCreate(J.Str(task, "url"), UriKind.Absolute, out uri) || String.IsNullOrEmpty(uri.Host)) return "";
      // Never display a query, path, embedded login or session value here.
      string host = uri.HostNameType == UriHostNameType.IPv6 ? "[" + uri.IdnHost.Trim('[', ']') + "]" : uri.IdnHost;
      return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture));
    }
  }
}
