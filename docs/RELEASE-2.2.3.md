<!-- Generated from docs/releases/v2.2.3.json; edit paired translations there. -->
<a id="en-v2-2-3"></a>

# Baran Download Manager `2.2.3` — useful download status from window startup

[فارسی](#fa-v2-2-3)

Version `2.2.3` corrects the startup of the per-download window. A transfer could already be running while the window displayed a dark `Preparing` view, and a small file could complete before the full interface appeared. The window now receives its selected task before the web interface starts and shows useful native status while that interface initializes.

## Download-window startup

- The first native view contains the filename, current state, received and total bytes, progress and speed, with task-specific pause/resume, completed-file, folder and hide controls. Live task events update this view before WebView2 is ready. It follows the selected light/dark theme and Persian text direction.

- A task-scoped in-memory snapshot replaces the full-application snapshot on the progress window’s startup path. Showing one download no longer waits for all task rows, free-disk-space queries or media-tool discovery. The renderer bootstrap contains only that task’s public fields and its language/theme preferences; protected request headers and unrelated settings are excluded.

- The window loads a dedicated `progress.html` entry point instead of the full application entry. Its first React render can use the native bootstrap immediately, while a task-scoped refresh runs separately. The existing native engine and WebView2 environment stay shared between windows; opening a view does not create another download.

- A delayed startup snapshot cannot replace a completion, failure, removal or language/theme update received after the view subscribed to events. Foreign-task events are ignored by the selected progress view. This prevents a finished small file from reverting to an older downloading state.

## Completion and window controls

- Automatic closing waits for the full view to become ready, or for the native fallback if web initialization fails, and keeps the completed state visible for at least 1.5 seconds before closing. A file that finishes during startup can therefore show its result instead of disappearing from a preparation-only screen. Opening an already completed task for inspection leaves that view available.

- The per-task setting that disables automatic closing remains respected. Explicit Close or Hide stays immediate and does not pause, cancel or remove the download. If WebView2 initialization fails, the useful native status and basic controls remain available instead of automatically dismissing an active task window.

## Startup diagnostics

The existing bounded local diagnostics now include progress-window lifecycle stages and elapsed durations, correlated with the task. This separates controller startup and view readiness from the transfer itself when investigating a slow window. These records do not add filenames, complete URLs, request headers or unrelated settings, and reports are not uploaded automatically.

## Browser integration

The Mozilla-signed Firefox extension remains `1.0.5`; this desktop correction does not require a new extension signature. Setup and Portable retain the original `Baran-Firefox-Extension-1.0.5-signed.xpi`, 53,444 bytes, with SHA-256 `4269e78adced6427ed478064c8ac1789fbe1ad195da8971852768c8295606e61`. Firefox `142.0` or later is required. Existing authenticated panel transfers, browser imports, proxy policy and integrity checks remain in place. [Firefox installation and signing record](https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/docs/FIREFOX-SIGNING.md).

## Install or upgrade

Back up your profile, finish or pause active transfers and quit Baran from its tray menu. On Windows 10 or 11 x64, run `Baran-Download-Manager-Native-Setup-2.2.3-x64.exe`, or extract `Baran-Download-Manager-Native-Portable-2.2.3-x64.zip` and open `Baran Download Manager.exe`. Check the files against `SHA256SUMS-Native-2.2.3.txt`. After moving a Portable installation, use Repair connection. The app requires .NET Framework 4.6.2 or newer and Microsoft WebView2 Evergreen. Install manually; the Windows installer has no Authenticode publisher signature.

## Validation and acceptance

The release pipeline compiles the native Windows app and runs focused checks for the real first-view controls before controller creation, task-scoped public snapshots, completion during startup, automatic versus explicit closing, and older snapshots arriving after live task/settings events. The actual renderer build graph is checked for its dedicated progress entry, and the React UI is exercised in isolated Edge sessions. Publication requires these checks, the existing integration gates, Windows/Linux source validation, security scanning, genuine Firefox signature verification and final package checksums to succeed for the release commit.

These changes remove unrelated work from the first-render path and provide a usable native view while WebView2 loads. They do not promise a fixed startup time on every PC. The owner’s observed first-paint timing, mixed-DPI displays and installed WebView2 behavior still require acceptance on that machine. The previously confirmed CDN proxy correction and fresh WordPress-click success remain recorded separately; this release addresses window presentation.

## Source and license

Baran is an independently maintained fork of [Pulse Download Manager](https://github.com/TheGreatAzizi/Pulse-Download-Manager) under [GNU GPL v3 or later](https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE). Original attribution and third-party licenses remain in the [source repository](https://github.com/mehdiporbaba/Baran-Download-Manager).

<a id="fa-v2-2-3"></a>

<div dir="rtl" lang="fa" align="right">
<h2 align="right">باران دانلود منیجر <span dir="ltr"><code>2.2.3</code></span> — نمایش وضعیت دانلود از شروع پنجره</h2>
<p align="right"><a href="#en-v2-2-3" dir="ltr">English</a></p>
<p align="right">نسخهٔ <span dir="ltr"><code>2.2.3</code></span> شروع نمایش پنجرهٔ هر دانلود را اصلاح می‌کند. ممکن بود انتقال فایل در حال اجرا باشد، اما پنجره نمای تیرهٔ <span dir="ltr"><code>Preparing</code></span> را نشان دهد؛ فایل کوچک نیز می‌توانست پیش از ظاهرشدن رابط کامل، تمام شود. اکنون پنجره پیش از شروع رابط وب، اطلاعات همان دانلود را دریافت می‌کند و هنگام آماده‌شدن رابط، وضعیت واقعی را در نمای بومی نشان می‌دهد.</p>
<h3 align="right">شروع نمایش پنجرهٔ دانلود</h3>
<ul>
<li align="right">نمای بومی اولیه، نام فایل، وضعیت فعلی، حجم دریافت‌شده و کل، پیشرفت و سرعت را همراه کنترل‌های مخصوص همان دانلود برای توقف موقت و ادامه، بازکردن فایل تکمیل‌شده، پوشه و پنهان‌کردن نشان می‌دهد. رویدادهای زندهٔ دانلود، این نما را پیش از آماده‌شدن WebView2 به‌روز می‌کنند. تم روشن یا تیره و جهت متن فارسی انتخاب‌شده نیز رعایت می‌شوند.</li>
<li align="right">در مسیر شروع پنجرهٔ پیشرفت، اطلاعات همان دانلود مستقیماً از حافظه خوانده می‌شود و جای دریافت اطلاعات کل برنامه را می‌گیرد. نمایش یک دانلود دیگر منتظر همهٔ ردیف‌های دانلود، پرس‌وجوی فضای خالی دیسک یا شناسایی ابزارهای رسانه نمی‌ماند. دادهٔ اولیهٔ رابط فقط شامل فیلدهای عمومی همان دانلود و تنظیم زبان و تم آن است؛ سرآیندهای محافظت‌شدهٔ درخواست و تنظیمات نامرتبط در آن قرار نمی‌گیرند.</li>
<li align="right">پنجره به‌جای ورودی کامل برنامه، ورودی اختصاصی <span dir="ltr"><code>progress.html</code></span> را بارگذاری می‌کند. نخستین نمایش React می‌تواند بلافاصله از دادهٔ اولیهٔ بومی استفاده کند و تازه‌سازی اطلاعات همان دانلود جداگانه انجام می‌شود. موتور بومی و محیط WebView2 موجود همچنان میان پنجره‌ها مشترک‌اند؛ بازکردن نما، دانلود دیگری ایجاد نمی‌کند.</li>
<li align="right">اطلاعات اولیه‌ای که با تأخیر می‌رسد، نمی‌تواند جای رویداد تکمیل، خطا، حذف یا تغییر زبان و تم را بگیرد که پس از شروع دریافت رویدادها به نما رسیده است. نمای پیشرفت انتخاب‌شده، رویداد دانلودهای دیگر را نادیده می‌گیرد. در نتیجه فایل کوچکی که تمام شده است، دوباره با وضعیت قدیمیِ در حال دانلود نمایش داده نمی‌شود.</li>
</ul>

<h3 align="right">پایان دانلود و کنترل پنجره</h3>
<ul>
<li align="right">بسته‌شدن خودکار تا آماده‌شدن نمای کامل، یا آماده‌بودن نمای بومی جایگزین در صورت شکست راه‌اندازی وب، صبر می‌کند و پیش از بسته‌شدن، وضعیت تکمیل را دست‌کم ۱٫۵ ثانیه نشان می‌دهد. بنابراین فایلی که هنگام شروع پنجره تمام می‌شود، می‌تواند نتیجه‌اش را نشان دهد و از صفحه‌ای که فقط آماده‌سازی را نمایش می‌دهد ناپدید نمی‌شود. اگر کاربر دانلودی را که از قبل تمام شده است برای بررسی باز کند، آن نما باز می‌ماند.</li>
<li align="right">تنظیم هر دانلود برای غیرفعال‌کردن بسته‌شدن خودکار همچنان رعایت می‌شود. فرمان صریح بستن یا پنهان‌کردن پنجره فوری است و دانلود را متوقف، لغو یا حذف نمی‌کند. اگر راه‌اندازی WebView2 ناموفق شود، وضعیت کاربردی و کنترل‌های اصلی در نمای بومی باقی می‌مانند و پنجرهٔ دانلود فعال خودکار کنار گذاشته نمی‌شود.</li>
</ul>

<h3 align="right">گزارش‌گیری شروع پنجره</h3>
<p align="right">گزارش‌گیری محلی و محدود موجود، اکنون مرحله‌های چرخهٔ پنجرهٔ پیشرفت و مدت سپری‌شدهٔ آن‌ها را با شناسهٔ مرتبط با دانلود ثبت می‌کند. هنگام بررسی کندی پنجره، این اطلاعات راه‌اندازی کنترل‌کننده و آماده‌شدن نما را از خود انتقال فایل جدا می‌کند. این رکوردها نام فایل، آدرس کامل، سرآیند درخواست یا تنظیمات نامرتبط را اضافه نمی‌کنند و گزارش‌ها خودکار بارگذاری نمی‌شوند.</p>
<h3 align="right">اتصال مرورگر</h3>
<p align="right">افزونهٔ فایرفاکس با امضای موزیلا همچنان نسخهٔ <span dir="ltr"><code>1.0.5</code></span> است؛ این اصلاح برنامهٔ دسکتاپ به امضای جدید افزونه نیاز ندارد. فایل نصب و Portable همان فایل اصلی <span dir="ltr"><code>Baran-Firefox-Extension-1.0.5-signed.xpi</code></span> با حجم ۵۳٬۴۴۴ بایت و هش SHA-256 برابر با <span dir="ltr"><code>4269e78adced6427ed478064c8ac1789fbe1ad195da8971852768c8295606e61</code></span> را همراه دارند. فایرفاکس <span dir="ltr"><code>142.0</code></span> یا جدیدتر لازم است. انتقال پنل‌های دارای ورود کاربری، ورود لینک از مرورگر، سیاست پراکسی و بررسی سلامت قبلی برقرارند. <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/docs/FIREFOX-SIGNING.md">راهنمای نصب فایرفاکس و سابقهٔ امضا</a>.</p>
<h3 align="right">نصب یا ارتقا</h3>
<p align="right">از پروفایل پشتیبان بگیرید، انتقال‌های فعال را تمام یا متوقف کنید و از منوی باران کنار ساعت ویندوز از برنامه خارج شوید. در ویندوز ۱۰ یا ۱۱ نسخهٔ ۶۴ بیتی، <span dir="ltr"><code>Baran-Download-Manager-Native-Setup-2.2.3-x64.exe</code></span> را اجرا کنید یا <span dir="ltr"><code>Baran-Download-Manager-Native-Portable-2.2.3-x64.zip</code></span> را استخراج و <span dir="ltr"><code>Baran Download Manager.exe</code></span> را باز کنید. فایل‌ها را با <span dir="ltr"><code>SHA256SUMS-Native-2.2.3.txt</code></span> تطبیق دهید. پس از جابه‌جایی نسخهٔ قابل‌حمل، «تعمیر اتصال» را بزنید. برنامه به .NET Framework نسخهٔ ۴٫۶٫۲ یا جدیدتر و Microsoft WebView2 Evergreen نیاز دارد. نصب را دستی انجام دهید؛ نصب‌کنندهٔ ویندوز امضای ناشر Authenticode ندارد.</p>
<h3 align="right">اعتبارسنجی و پذیرش</h3>
<p align="right">گردش انتشار، برنامهٔ بومی ویندوز را کامپایل می‌کند و کنترل‌های واقعی نمای اولیه پیش از ایجاد کنترل‌کننده، اطلاعات عمومی محدود به همان دانلود، تکمیل هنگام شروع پنجره، بسته‌شدن خودکار و فرمان صریح کاربر و رسیدن اطلاعات اولیهٔ قدیمی پس از رویداد زندهٔ دانلود یا تنظیمات را بررسی می‌کند. وابستگی‌های خروجی واقعی رابط برای ورودی اختصاصی پیشرفت کنترل می‌شوند و رابط React در نشست‌های جداگانهٔ Edge آزموده می‌شود. انتشار به موفقیت این بررسی‌ها، آزمون‌های یکپارچهٔ موجود، اعتبارسنجی کد در ویندوز و لینوکس، اسکن امنیتی، بررسی امضای واقعی فایرفاکس و چک‌سام بسته‌های نهایی برای کامیت انتشار وابسته است.</p>
<p align="right">این تغییرات کارهای نامرتبط را از مسیر نخستین نمایش حذف می‌کنند و هنگام بارگذاری WebView2 یک نمای بومی قابل استفاده فراهم می‌کنند. زمان شروع ثابتی برای همهٔ رایانه‌ها تضمین نمی‌شود. زمان نخستین نمایش مشاهده‌شده توسط مالک، نمایشگرهای با تراکم متفاوت و رفتار WebView2 نصب‌شده همچنان به بررسی پذیرش روی همان دستگاه نیاز دارند. اصلاح پراکسی CDN و موفقیت کلیک تازهٔ وردپرس که پیش‌تر تأیید شده‌اند، جداگانه ثبت شده‌اند؛ موضوع این نسخه نمایش پنجره است.</p>
<h3 align="right">کد منبع و مجوز</h3>
<p align="right">باران انشعابی مستقل از <a href="https://github.com/TheGreatAzizi/Pulse-Download-Manager">Pulse Download Manager</a> است و با <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE">مجوز عمومی همگانی گنو نسخهٔ ۳ یا بالاتر</a> عرضه می‌شود. نام پدیدآورندگان اصلی و مجوزهای اجزای جانبی در <a href="https://github.com/mehdiporbaba/Baran-Download-Manager">مخزن کد منبع</a> حفظ شده‌اند.</p>

</div>
