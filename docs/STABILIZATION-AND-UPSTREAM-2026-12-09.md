# Stabilization and upstream adaptation — 2026-12-09

Source baseline: released v2.1.4 (6f35caca46332dd7c5a4e2a5fe0f15691f688a41); main (52a7b793147ea504dfee315f002b3afc96cd2189) had only the Persian author-name correction after their common ancestor. Preserve that correction in both generated README and its bilingual JSON source. No existing release tag or binary is modified.

## Owner-reported problems / source-only changes

| Priority | Problem | Candidate fix and acceptance |
| --- | --- | --- |
| P0 | Windows login shows the main window | Background Run command, scheduled wake, invisible first paint and tray startup; manual launch and browser handoff still reveal. Confirm on installed Windows 10/11 after logout/login, and with an existing process. |
| P0 | Completion window stays open / X fails | Default close-on-completion (explicit per-task false respected), defer callback close, rely on modeless Form disposal, serialize WebView2 controller initialization. Test native X/taskbar close both running and complete; verify transfer survives closing. |
| P0 | Fourth or later download errors | Three slots are the existing default, not a valid reason for a task error. Add a five-task queue/byte fixture and isolate window creation from engine. Actual fourth-task error not reproduced yet. Test 3 and 5 active slots, same/different hosts, browser capture and WebView windows. Record exact HTTP/UI exception and retry behavior. |
| P0 | RAR archive corruption | Strong ETag required for segmented/resumable transfer; otherwise single full-body request. Refuse mismatched/missing validators, encoded representations, unexpected Content-Length, malformed range probes, invalid partial coverage, HTML in non-HTML downloads, whole-body retries at nonzero offsets. Preserve partial files; no claim to identify every bad server or detect archive CRC errors yet. Verify with a real RAR sample, published checksum and corrupt range fixtures. |

Existing partials without strong validators are intentionally not resumed; this prioritizes integrity and does not delete them. The 1-byte FileStream buffer removes managed buffering between writes and sidecar updates, but power-loss durability is not proven. Strong ETags and lengths do not prove content correctness on a lying origin; final trusted SHA-256 or archive tests are still required. Unknown-length clean EOF without a size remains unconfirmed. Keep the signed Firefox XPI unchanged.

## Pinned upstream references

- [Plexo](https://github.com/anmolkapil/plexo/tree/a5f97209a0a5253d783894819800c22146a36c45), MIT. [Concurrency policy](https://github.com/anmolkapil/plexo/blob/a5f97209a0a5253d783894819800c22146a36c45/src/main/download/concurrency.ts), [version checking](https://github.com/anmolkapil/plexo/blob/a5f97209a0a5253d783894819800c22146a36c45/src/main/download/fileVersion.ts), [device binding](https://github.com/anmolkapil/plexo/blob/a5f97209a0a5253d783894819800c22146a36c45/src/main/network/deviceBinding.ts).
- [Mister Download Manager](https://github.com/anefzaoui/misterdownloadmanager/tree/eb2b4ca8db32023cf18a03fadc5552865f2fecfd), GPL-3.0. [Archive verification](https://github.com/anefzaoui/misterdownloadmanager/blob/eb2b4ca8db32023cf18a03fadc5552865f2fecfd/changes/075-archives-tested-when-their-download-completes.md), [group completion windows](https://github.com/anefzaoui/misterdownloadmanager/blob/eb2b4ca8db32023cf18a03fadc5552865f2fecfd/changes/113-fewer-download-complete-windows.md), [unknown-length completion](https://github.com/anefzaoui/misterdownloadmanager/blob/eb2b4ca8db32023cf18a03fadc5552865f2fecfd/changes/203-a-download-cut-short-is-no-longer-shown-as.md).

No upstream code or visual assets are copied in this change. Preserve upstream license notices if code is later adapted.

## Planned integration (not implemented)

1. P0: optional local 7-Zip/RAR/ZIP integrity test before completion; explicit unverified/encrypted/missing-volume outcomes; only test multipart sets when all volumes exist; retain data and offer redownload; bounded cancellable tool execution with no automatic password guesses; checksum and corrupt archive fixtures.
2. P0: unknown-size tail verification; indicate unverified size when impossible; safe whole-body restart only with explicit preservation policy. Per-origin shared connection budget, adaptive reductions for 429/503 and transient refusals, bounded backoff, stalled-stream watchdog, and disk-aware scaling. Reproduce actual fifth-task behavior before closing.
3. P1: opt-in multi-NIC HTTP chunks on independent routes; use native C# Windows adapter-specific sockets/DNS, not Node or Electron. Verify each route and file version, fail closed for VPN, avoid fallback or leaking credentials across origins, prevent duplicate writes when racing slow chunks; interface disconnect and reconnect fixtures, per-route live metrics/limits.
4. P1: safe multiple mirrors, sampled identity checks plus trusted checksum; authenticated browser context with explicit per-site permissions and bounded volatile credential retention; Mozilla signature required for changed extension.
5. P1/P2: grouped completion, named queues, recurring scheduler, data budgets/slow mode, destination rules, safe multipart grouping/extraction, explicit archive and filename policies.
6. P3: NZB/Usenet after engine stability; torrent multi-network binding only with a tested fail-closed architecture.

Windows real-browser, real-window and archive acceptance is outstanding. Do not publish these candidate changes as v2.1.4; after tests and owner acceptance, create a new version with matching bilingual notes.

<div dir="rtl" lang="fa" align="right">
<h2>تثبیت باران و اقتباس از پروژه‌های مرجع</h2>
<p>مبنای کار نسخهٔ منتشرشدهٔ ۲٫۱٫۴ است. اصلاح نام مالک در شاخهٔ اصلی در منبع و خروجی README حفظ می‌شود. هیچ تگ یا فایل انتشار قبلی تغییر نمی‌کند.</p>
<p><strong>اصلاحات پیشنهادی سورس:</strong> اجرای خودکار در پس‌زمینه و Tray؛ بستن پیش‌فرض پنجره پس از تکمیل با حفظ انتخاب صریح کاربر؛ بستن غیرهم‌زمان پنجره و راه‌اندازی نوبتی WebView2؛ آزمون پنج دانلود با سه جایگاه هم‌زمان؛ رد بازه‌های فاقد ETag قوی، پاسخ‌های تغییرکرده و تلاش مجددِ فایل کامل در موقعیت غیرصفر. فایل‌های ناقص حذف نمی‌شوند. علت خطای چهارمین پنجره و خرابی واقعی RAR هنوز بازتولید نشده و تست ویندوز انجام نشده است.</p>
<p><strong>مرحله‌های بعدی:</strong> تست محلی صحت آرشیو قبل از اعلام تکمیل با تشخیص فایل رمزدار یا چندپارتهٔ ناقص، تأیید انتهای فایل با حجم نامعلوم، محدودیت تطبیقی اتصال‌های هر میزبان، سپس اتصال هم‌زمان چند شبکه با DNS و مسیریابی مستقل و عدم نشت VPN، آینه‌های دانلود، انتقال نشست مجاز مرورگر، اعلان گروهی، صف‌های مستقل، زمان‌بندی و سهمیه، استخراج امن و در پایان NZB. هیچ موتور یا رابط upstream به باران وارد نشده است؛ فقط الگوهای عملکردی بررسی شده‌اند.</p>
<p>تا عبور از آزمون‌ها و پذیرش واقعی ویندوز نسخهٔ جدید منتشر نشود؛ بستهٔ قبلی و افزونهٔ امضاشدهٔ فایرفاکس بدون تغییر می‌مانند.</p>
</div>
