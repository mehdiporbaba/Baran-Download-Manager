# Changelog

## 2.2.3 — 2026-12-12

- Populate the native download window with the actual filename, status, bytes, speed and basic controls before WebView2 initialization; preserve theme and Persian direction.
- Bootstrap the selected task from memory and load a dedicated progress entry instead of waiting for a full application snapshot, disk-space lookup and media-tool scans.
- Preserve newer completion, failure, removal and language/theme events when an older startup snapshot arrives; ignore unrelated tasks.
- Delay automatic closing until the full view or native fallback can show completion, then retain that state for at least 1.5 seconds. Respect disabled auto-close, immediate explicit Close/Hide and inspection of already completed downloads.
- Keep a useful native view if web initialization fails and record task-correlated window lifecycle stages/durations in bounded local diagnostics.
- Keep the existing download engine, connection policy and Mozilla-signed Firefox 1.0.5 unchanged. Publication requires the focused native/renderer regression tests and the existing final package gates to pass. Complete paired notes: [2.2.3](docs/RELEASE-2.2.3.md).

### فارسی

- پیش از راه‌اندازی WebView2، نام واقعی فایل، وضعیت، حجم، سرعت و کنترل‌های اصلی در پنجرهٔ بومی دانلود نمایش داده می‌شوند؛ تم و جهت فارسی نیز حفظ می‌شوند.
- دادهٔ اولیهٔ همان دانلود از حافظه خوانده می‌شود و ورودی اختصاصی پیشرفت بارگذاری می‌شود؛ نمایش پنجره منتظر اطلاعات کل برنامه، بررسی فضای دیسک و جست‌وجوی ابزارهای رسانه نمی‌ماند.
- اگر اطلاعات اولیه با تأخیر برسد، رویداد تازه‌ترِ تکمیل، خطا، حذف و تغییر زبان یا تم حفظ می‌شود؛ دانلودهای نامرتبط نادیده گرفته می‌شوند.
- بسته‌شدن خودکار تا نمایش تکمیل در نمای کامل یا بومی جایگزین صبر می‌کند و سپس آن وضعیت را دست‌کم ۱٫۵ ثانیه نگه می‌دارد. غیرفعال‌بودن بسته‌شدن خودکار، فرمان فوری بستن یا پنهان‌کردن و بررسی دانلودهای از قبل تکمیل‌شده رعایت می‌شوند.
- اگر راه‌اندازی وب ناموفق شود، نمای بومی قابل استفاده باقی می‌ماند. مرحله‌ها و مدت‌های چرخهٔ پنجره با شناسهٔ مرتبط با دانلود در گزارش محدود محلی ثبت می‌شوند.
- موتور دانلود، سیاست اتصال و افزونهٔ فایرفاکس ۱٫۰٫۵ با امضای موزیلا حفظ شده‌اند. انتشار به موفقیت آزمون‌های متمرکز بومی و رابط و بررسی‌های نهایی بسته‌ها وابسته است. توضیحات کامل دوزبانه: [۲٫۲٫۳](docs/RELEASE-2.2.3.md).

## 2.2.2 — 2026-12-11

- Report internal response-header deadlines as timeouts instead of user cancellation. Add one bounded ordinary GET fallback when the initial byte-range probe times out or returns HTTP 400, 405, 416 or 501, while preserving the configured route, scoped headers, authentication refusals and integrity checks.
- Include the 2.2.1 corrections: visible single/group context-menu imports, cold-start and stale-response handling, shared Analyze/start headers, original Firefox panel-response transfer and the unchanged Mozilla-signed Firefox 1.0.5 package.
- Include bounded local JSONL diagnostics, visible failure reasons and task/general exports. Add a native probe regression gate immediately after the Windows build. The implementation passed the native Windows build, Windows/Linux source checks, Firefox signature/panel tests and Gitleaks, including 3,521 diagnostic assertions.
- The owner confirmed successful fresh-click WordPress downloads and resolution of the reported CDN download after correcting the proxy configuration. The ordinary-GET fallback is a separate compatibility improvement; production cPanel acceptance remains separate.
- Complete paired release notes and installation information: [2.2.2](docs/RELEASE-2.2.2.md). Stable packages are built and verified from the merged main commit by the release workflow.

### فارسی

- پایان مهلت داخلی دریافت سرآیند پاسخ، به‌صورت اتمام مهلت نمایش داده می‌شود و با لغو از طرف کاربر اشتباه نمی‌شود. اگر بررسی اولیهٔ بازهٔ بایتی به پایان مهلت برسد یا پاسخ HTTP 400، 405، 416 یا 501 دریافت کند، یک تلاش محدود با GET عادی انجام می‌شود؛ مسیر تنظیم‌شده، سرآیندهای محدود به مبدأ مجاز، رد احراز هویت و بررسی سلامت حفظ می‌شوند.
- اصلاحات ۲٫۲٫۱ را نیز شامل می‌شود: ورود قابل مشاهدهٔ لینک تکی و گروهی از راست‌کلیک، مدیریت شروع سرد و پاسخ دیررس، سرآیند مشترک تحلیل و شروع، انتقال پاسخ اصلی پنل از فایرفاکس و بستهٔ بدون تغییر افزونهٔ فایرفاکس ۱٫۰٫۵ با امضای موزیلا.
- گزارش محلی و محدود JSONL، نمایش علت خطا و خروجی گزارش تکی و عمومی حفظ شده‌اند. آزمون بازگشت بررسی اولیهٔ شبکه بلافاصله پس از ساخت ویندوز اضافه شده است. پیاده‌سازی، ساخت بومی ویندوز، بررسی کد ویندوز و لینوکس، آزمون امضا و انتقال پنل فایرفاکس و Gitleaks را گذرانده است؛ ۳٬۵۲۱ بررسی گزارش‌گیری نیز موفق شدند.
- مالک موفقیت دانلود وردپرس با کلیک تازه و رفع مشکل دانلود CDN گزارش‌شده با اصلاح تنظیم پراکسی را تأیید کرد. تلاش جایگزین با GET عادی، بهبود جداگانه‌ای برای سازگاری است؛ پذیرش سی‌پنل واقعی همچنان جداست.
- توضیحات کامل دوزبانه و اطلاعات نصب: [۲٫۲٫۲](docs/RELEASE-2.2.2.md). گردش انتشار، بسته‌های پایدار را از کامیت ادغام‌شده در main می‌سازد و بررسی می‌کند.

## 2.1.0-beta.2

- Bundle the pinned Mozilla-signed XPI and add Install & connect Firefox, using installed Firefox directly and registering its native host. Firefox retains its final permission prompt. Keep Repair connection for existing installations.
- Add package tamper/launch-argument tests, current-version runtime inventory stamping, and clean Chrome store submission packaging/documentation. Chrome publication still requires an owner account, registration fee and Google review.

## 2.1.0-beta.1

- Mozilla-signed Firefox 1.0.1 package and a direct installation link; repeatable owner-controlled signing workflow.
- Native Connected services: DPAPI-protected Real-Debrid token/account/link flow, scoped paired LAN mobile control, and opt-in Windows WakeToRun tasks using Gregorian invariant timestamps.
- Experimental IPv4 HTTP/interface binding, including bound DNS and disconnect closure. External media/torrent traffic is blocked in this mode; this is not a system-wide kill switch.
- Local contract/security-boundary tests and actual Windows task registration/removal. Live provider, physical sleep/wake, phone/firewall and full VPN leak acceptance remain pending; desktop 2.0.0 stays stable.

## 2.0.0 — native Windows

- Replace the packaged Electron runtime with a C#/.NET Framework WebView2 app; reuse the installed Evergreen runtime and ship a compact native installer/Portable ZIP.
- Native segmented HTTP engine, shared rate limit, verified expired-link replacement, preserved legacy partial offsets and a pre-migration state backup.
- Native scheduler, bounded scanner, persistent Inbox and optional media tool integration; aria2 handles torrents with independent rate controls.
- All downloads on launch, collapsed/timed navigation with pinning, in-app browser host registration and optional browser download handoff.
- SHA-256-pinned build inputs, runtime component inventory, packaged dependency licenses and a trusted-certificate signing hook. Windows binaries remain unsigned without an owner-supplied signing identity; browser store signing/listings remain pending.
- Validate native behavior with a local HTTP server, HTTP/SOCKS5h proxies, private torrent tracker/seeder, media CLI fixtures and full-process Inbox restart tests.

## 1.0.1 — unreleased

- Open All downloads on every launch. Navigation starts collapsed, opens from the hamburger icon and closes after 15 seconds outside; a persisted setting keeps it open.

- Smaller Electron packaging: maximum compression, four supported runtime languages and removal of duplicated app resources and Electron's demo app.
- Firefox Manifest V3 background support, stable add-on identity and a separate unsigned XPI for Mozilla signing.
- In-app Windows Native Messaging registration for Firefox, Chrome and Edge.
- Optional browser download handoff, with browser resume when the native app cannot acknowledge receipt. No automatic disabling of other download-manager extensions.
- Verified expired-link replacement for paused/error HTTP downloads: matching size, strong ETag and stored segment boundaries; preserve partial data on 401/403 and rejected byte ranges.
- Wait for every segment writer to stop before saving or replacing its partial metadata.

## 1.0.0 — 2026-11-14

First Baran Download Manager release, based on Pulse Download Manager.

- Custom blue cloud/download identity, home dashboard, bilingual project page and compact display-aware window bounds.
- Separate Link Grabber and Instagram workspaces. Group link input, TXT import, filtering, selection and availability checks.
- Folder/page scanning with bounded traversal, cancellation, path/origin limits and review before download.
- Persistent scheduled start times, a Scheduled view and a rescheduling dialog that works at compact window widths.
- Independent HTTP/video, torrent-download and torrent-upload/seeding speed controls.
- Direct, system/PAC and manual web proxy routing, applied to HTTP, scanner, GitHub and media tools.
- Instagram integration through gallery-dl for accessible photos, reels, posts/carousels and stories; public content is attempted without requiring a login first.
- Chrome/Edge extension for links and page media, with a Windows Native Messaging host.
- Installed Windows startup, minimize/close to tray, optional continued seeding, and original multilingual/RTL support.
- Windows x64 Setup and Portable packages, extension ZIP, source and checksums.

Known limits: optional media tools, source-site access requirements, session-only review inbox, no remote folder recreation, no web-proxy tunneling of torrent peers, manual extension registration, unsigned Windows binaries, and inherited dependency audit findings. See docs/GUIDE.md and docs/VALIDATION.md.
