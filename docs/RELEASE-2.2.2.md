<!-- Generated from docs/releases/v2.2.2.json; edit paired translations there. -->
<a id="en-v2-2-2"></a>

# Baran Download Manager `2.2.2` — HTTP probe recovery and clear timeout errors

[فارسی](#fa-v2-2-2)

Version `2.2.2` adds bounded recovery when a server or proxy refuses the initial byte-range probe or does not return its headers in time. It also includes the browser import, Firefox panel transfer, signed extension and diagnostic improvements prepared in `2.2.1`.

## HTTP requests and failures

- An internal deadline while waiting for response headers is reported as a timeout instead of suggesting that the user cancelled the request. Actual pause, stop and caller cancellation keep their existing meaning.

- If the initial `Range: bytes=0-0` probe times out or returns `HTTP 400`, `HTTP 405`, `HTTP 416` or `HTTP 501`, Baran can try one ordinary `GET` without a range. A valid full response lets the engine use a single stream without requiring range support. The fallback is bounded; it is not an unlimited retry loop.

- The ordinary request keeps the configured route and scoped request headers. Baran does not silently bypass a proxy, VPN binding, TLS validation or authentication refusal. An invalid `HTTP 206` response remains an error. Existing range, source identity, partial-file and final integrity checks remain in force.

- `Analyze` and download start use the same entered `Referer`, `User-Agent` and `Cookie` headers. A newly opened form uses an empty header snapshot for its initial analysis so credentials from an earlier form cannot carry over. Existing `FTP` credential handling is preserved.

## Browser imports and signed Firefox integration

- Single and grouped context-menu sends populate the visible `Link Grabber` input and select their stored rows, including existing links sent again. Cold-start messages wait for renderer readiness, rapid sends merge, hiding filters are cleared and stale snapshots cannot replace newer rows. Existing draft text and signed query parameters are preserved. Downloads start only after the user chooses them.

- Firefox extension `1.0.5` transfers supported same-origin WordPress and cPanel `GET` attachments with `HTTP 200` from the original authenticated browser response into a Baran task. It does not copy login cookies or issue a second probe for that transferred response. Keep the signed-in tab open during the transfer. Up to four simultaneous panel transfers, a 1 TiB per-file limit and 90-second inactivity cleanup are retained.

Resuming an existing URL-only task cannot recover the browser response or sign-in context that was never attached to it. A response containing an error or login page is not a downloadable attachment. Private windows, `POST` forms, unsupported file types and custom panel paths may remain outside the original-response workflow. Public uploaded files continue through normal HTTP downloading.

Setup and Portable retain the exact Mozilla-signed `Baran-Firefox-Extension-1.0.5-signed.xpi` for Firefox `142.0` or later. Its source and signature pins are unchanged. Install through Settings → Browser integration → Install & connect Firefox, approve the Firefox prompt and check the connection. No new unsigned extension replaces the signed package.

## Local diagnostic reports

Automatic `JSONL` records correlate commands, browser imports, request and response stages, route flags, retries, disk operations, integrity checks and typed failures by session and task. The writer is bounded and retains at most five files of 2 MiB each. Credential values, complete URLs, query strings, response bodies and personal filesystem paths are omitted. Reports are not uploaded automatically. Reports distinguish a resumed URL-only task from a live browser response and record the resolved proxy type, port and a credential-free endpoint fingerprint without exposing its address.

Error reasons and **Export diagnostics** appear at the top of a failed task window. That export contains the selected task. **Settings → General → Export diagnostics** saves retained history across tasks and includes browser import counters. Choose a local filename, then attach the saved `JSONL` when requesting support. Export does not reconstruct events from older versions or records removed by rotation.

## Install or upgrade

Back up your profile, pause active transfers and quit Baran from its tray menu. On Windows 10 or 11 x64, run `Baran-Download-Manager-Native-Setup-2.2.2-x64.exe`, or extract `Baran-Download-Manager-Native-Portable-2.2.2-x64.zip` and open `Baran Download Manager.exe`. Verify files against `SHA256SUMS-Native-2.2.2.txt`. Use Repair connection after moving a Portable installation. The app requires .NET Framework 4.6.2 or newer and Microsoft WebView2 Evergreen. Install manually; the Windows installer has no Authenticode publisher signature.

## Validation and remaining acceptance

Runtime commit `4e247d16fe93419fa56cb3cd19563423f404d0b4` passed the [native Windows build and package gates](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062297), [Windows/Linux source validation](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062102), [Firefox signature installation and panel transfer](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062131) and [Gitleaks](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062242). The new native probe regression verified actual published file bytes and SHA-256 after range refusal or timeout, empty-file recovery, bounded fallback, cancellation, proxy preservation and cross-origin credential stripping. All 3,521 diagnostic assertions and the retained native, browser-import UI, route and integrity checks passed. The stable release workflow builds and verifies the packages from the merged `main` commit; each package has its own build identity and checksums.

On 2026-12-11, the owner confirmed that correcting the proxy configuration resolved the reported CDN download. Firefox had been using No proxy while Baran recorded a system proxy. This is owner-reported acceptance on the installed Windows network; the bounded ordinary-GET recovery is a separate compatibility improvement. The owner also confirmed that a fresh WordPress click downloads successfully in the installed `2.2.1` build. Earlier failures when resuming URL-only tasks do not contradict that fresh-click result. Task-filtered reports do not establish browser-import behavior, and cPanel production acceptance remains separate.

## Source and license

Baran is an independently maintained fork of [Pulse Download Manager](https://github.com/TheGreatAzizi/Pulse-Download-Manager) under [GNU GPL v3 or later](https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE). Original attribution and third-party licenses remain in the [source repository](https://github.com/mehdiporbaba/Baran-Download-Manager).

<a id="fa-v2-2-2"></a>

<div dir="rtl" lang="fa" align="right">
<h2 align="right">باران دانلود منیجر <span dir="ltr"><code>2.2.2</code></span> — بازیابی بررسی اولیهٔ HTTP و نمایش روشن خطای مهلت اتصال</h2>
<p align="right"><a href="#en-v2-2-2" dir="ltr">English</a></p>
<p align="right">نسخهٔ <span dir="ltr"><code>2.2.2</code></span>، بازیابی محدود را برای زمانی اضافه می‌کند که سرور یا پراکسی بررسی اولیهٔ بازهٔ بایتی را رد کند یا سرآیند پاسخ آن در مهلت مقرر نرسد. اصلاح ورود لینک از مرورگر، انتقال پاسخ پنل از فایرفاکس، افزونهٔ امضاشده و بهبودهای گزارش‌گیری آماده‌شده در <span dir="ltr"><code>2.2.1</code></span> نیز در این نسخه قرار دارند.</p>
<h3 align="right">درخواست‌های HTTP و خطاها</h3>
<ul>
<li align="right">پایان مهلت داخلی هنگام انتظار برای سرآیند پاسخ، به‌صورت خطای اتمام مهلت گزارش می‌شود و به‌اشتباه لغو درخواست از طرف کاربر نمایش داده نمی‌شود. معنی واقعی توقف موقت، توقف کامل و لغو از طرف فراخواننده حفظ می‌شود.</li>
<li align="right">اگر بررسی اولیه با <span dir="ltr"><code>Range: bytes=0-0</code></span> به پایان مهلت برسد یا پاسخ <span dir="ltr"><code>HTTP 400</code></span>، <span dir="ltr"><code>HTTP 405</code></span>، <span dir="ltr"><code>HTTP 416</code></span> یا <span dir="ltr"><code>HTTP 501</code></span> دریافت کند، باران می‌تواند یک درخواست عادی <span dir="ltr"><code>GET</code></span> بدون بازه را امتحان کند. پاسخ کامل معتبر به موتور اجازه می‌دهد بدون نیاز به پشتیبانی از بازه، از یک جریان استفاده کند. این تلاش جایگزین محدود است و چرخهٔ بی‌پایان تکرار درخواست ایجاد نمی‌کند.</li>
<li align="right">درخواست عادی، مسیر اتصال تنظیم‌شده و سرآیندهای محدود به مبدأ مجاز را حفظ می‌کند. باران پراکسی، اتصال مقید به VPN، بررسی TLS یا رد احراز هویت را پنهانی دور نمی‌زند. پاسخ نامعتبر <span dir="ltr"><code>HTTP 206</code></span> همچنان خطاست. بررسی‌های قبلی بازه، هویت منبع، فایل ناقص و سلامت نهایی همچنان برقرارند.</li>
<li align="right">دکمهٔ <span dir="ltr"><code>Analyze</code></span> و شروع دانلود از همان سرآیندهای واردشدهٔ <span dir="ltr"><code>Referer</code></span>، <span dir="ltr"><code>User-Agent</code></span> و <span dir="ltr"><code>Cookie</code></span> استفاده می‌کنند. فرم تازه برای تحلیل اولیه از مجموعهٔ خالی سرآیندها استفاده می‌کند تا اطلاعات ورود فرم قبلی منتقل نشود. شیوهٔ قبلی استفاده از اطلاعات ورود <span dir="ltr"><code>FTP</code></span> حفظ شده است.</li>
</ul>

<h3 align="right">ورود لینک از مرورگر و اتصال فایرفاکس امضاشده</h3>
<ul>
<li align="right">ارسال تکی و گروهی از منوی راست‌کلیک، کادر قابل مشاهدهٔ <span dir="ltr"><code>Link Grabber</code></span> را پر و ردیف‌های ذخیره‌شده را انتخاب می‌کند؛ لینک موجودی که دوباره ارسال شود نیز انتخاب می‌شود. پیام شروع سرد تا آماده‌شدن رابط نگه داشته می‌شود، ارسال‌های سریع ادغام می‌شوند، فیلترهای پنهان‌کننده پاک می‌شوند و پاسخ‌های قدیمی جای ردیف‌های جدید را نمی‌گیرند. متن قبلی کادر و پارامترهای امضاشدهٔ آدرس حفظ می‌شوند. دانلود فقط پس از انتخاب کاربر آغاز می‌شود.</li>
<li align="right">افزونهٔ فایرفاکس <span dir="ltr"><code>1.0.5</code></span> پیوست‌های پشتیبانی‌شدهٔ <span dir="ltr"><code>GET</code></span> با پاسخ <span dir="ltr"><code>HTTP 200</code></span> از همان مبدأ وردپرس و سی‌پنل را از پاسخ اصلی مرورگرِ واردشده به حساب، به یک دانلود باران منتقل می‌کند. کوکی ورود کپی نمی‌شود و برای پاسخ منتقل‌شده بررسی اولیهٔ دیگری فرستاده نمی‌شود. هنگام انتقال، تب واردشده به حساب را باز نگه دارید. سقف چهار انتقال هم‌زمان از پنل، محدودیت یک تبی‌بایت برای هر فایل و پاک‌سازی پس از ۹۰ ثانیه بی‌فعالیتی حفظ شده‌اند.</li>
</ul>

<p align="right">ادامهٔ دانلود موجودی که فقط آدرس را دارد، پاسخ مرورگر یا نشست ورودی را که هرگز به آن متصل نبوده بازیابی نمی‌کند. پاسخ خطا یا صفحهٔ ورود، فایل پیوست قابل دانلود نیست. پنجرهٔ خصوصی، فرم <span dir="ltr"><code>POST</code></span>، نوع فایل پشتیبانی‌نشده و مسیر سفارشی پنل ممکن است خارج از روش انتقال پاسخ اصلی باشند. فایل‌های عمومی بارگذاری‌شده همچنان با دانلود عادی HTTP دریافت می‌شوند.</p>
<p align="right">فایل نصب و نسخهٔ قابل‌حمل، همان فایل اصلی <span dir="ltr"><code>Baran-Firefox-Extension-1.0.5-signed.xpi</code></span> با امضای موزیلا را برای فایرفاکس <span dir="ltr"><code>142.0</code></span> یا جدیدتر حفظ می‌کنند. کد منبع و مقادیر تثبیت‌شدهٔ بررسی امضا تغییر نمی‌کنند. از تنظیمات ← اتصال مرورگرها ← نصب و اتصال Firefox استفاده کنید، درخواست فایرفاکس را تأیید و اتصال را بررسی کنید. افزونهٔ جدید بدون امضا جای بستهٔ امضاشده را نمی‌گیرد.</p>
<h3 align="right">گزارش‌های عیب‌یابی محلی</h3>
<p align="right">رکوردهای خودکار <span dir="ltr"><code>JSONL</code></span>، فرمان‌ها، ورود لینک از مرورگر، مراحل درخواست و پاسخ، مشخصات مسیر اتصال، تلاش مجدد، عملیات دیسک، بررسی سلامت و نوع خطاها را با شناسهٔ نشست و دانلود مرتبط می‌کنند. نوشتن گزارش محدود است و حداکثر پنج فایل، هرکدام تا ۲ مگابایت دودویی، نگهداری می‌شود. مقدار اطلاعات ورود، آدرس کامل، پارامترهای آدرس، بدنهٔ پاسخ و مسیرهای شخصی فایل‌سیستم ثبت نمی‌شوند. گزارش‌ها خودکار بارگذاری نمی‌شوند. گزارش، ادامهٔ دانلودی با آدرس تنها را از پاسخ زندهٔ مرورگر متمایز می‌کند و نوع پراکسی استفاده‌شده، درگاه و اثرانگشت نشانی آن را بدون اطلاعات ورود یا افشای خود نشانی ثبت می‌کند.</p>
<p align="right">علت خطا و گزینهٔ <strong>ذخیرهٔ گزارش عیب‌یابی</strong> در بالای پنجرهٔ دانلود ناموفق دیده می‌شوند. خروجی این قسمت فقط همان دانلود را در بر می‌گیرد. <strong>تنظیمات ← عمومی ← ذخیرهٔ گزارش عیب‌یابی</strong>، تاریخچهٔ موجود وظیفه‌ها و شمارنده‌های ورود لینک از مرورگر را ذخیره می‌کند. نام فایل محلی را انتخاب و هنگام درخواست پشتیبانی، فایل <span dir="ltr"><code>JSONL</code></span> ذخیره‌شده را پیوست کنید. خروجی گزارش، رویدادهای نسخه‌های قدیمی یا رکوردهای حذف‌شده با چرخش فایل‌ها را بازسازی نمی‌کند.</p>
<h3 align="right">نصب یا ارتقا</h3>
<p align="right">از پروفایل پشتیبان بگیرید، دانلودهای فعال را متوقف کنید و از منوی باران کنار ساعت ویندوز از برنامه خارج شوید. در ویندوز ۱۰ یا ۱۱ نسخهٔ ۶۴ بیتی، <span dir="ltr"><code>Baran-Download-Manager-Native-Setup-2.2.2-x64.exe</code></span> را اجرا کنید یا <span dir="ltr"><code>Baran-Download-Manager-Native-Portable-2.2.2-x64.zip</code></span> را استخراج و <span dir="ltr"><code>Baran Download Manager.exe</code></span> را باز کنید. فایل‌ها را با <span dir="ltr"><code>SHA256SUMS-Native-2.2.2.txt</code></span> تطبیق دهید. پس از جابه‌جایی نسخهٔ قابل‌حمل، «تعمیر اتصال» را بزنید. برنامه به .NET Framework نسخهٔ ۴٫۶٫۲ یا جدیدتر و Microsoft WebView2 Evergreen نیاز دارد. نصب را دستی انجام دهید؛ نصب‌کنندهٔ ویندوز امضای ناشر Authenticode ندارد.</p>
<h3 align="right">اعتبارسنجی و پذیرش باقی‌مانده</h3>
<p align="right">کامیت کد اجرایی <span dir="ltr"><code>4e247d16fe93419fa56cb3cd19563423f404d0b4</code></span> در <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062297">ساخت بومی ویندوز و بررسی بسته‌ها</a>، <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062102">اعتبارسنجی کد در ویندوز و لینوکس</a>، <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062131">نصب افزونهٔ امضاشده و انتقال پاسخ پنل در فایرفاکس</a> و <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48575062242">Gitleaks</a> موفق شد. آزمون جدید بررسی اولیهٔ شبکه، بایت‌های واقعی فایل نهایی و SHA-256 را پس از رد بازه یا اتمام مهلت، بازیابی فایل خالی، محدودبودن تلاش جایگزین، لغو کاربر، حفظ پراکسی و حذف اطلاعات ورود در تغییر مبدأ تأیید کرد. هر ۳٬۵۲۱ بررسی گزارش‌گیری و آزمون‌های قبلی موتور بومی، رابط ورود لینک از مرورگر، مسیر اتصال و سلامت فایل موفق شدند. گردش انتشار پایدار، بسته‌ها را از کامیت ادغام‌شده در <span dir="ltr"><code>main</code></span> می‌سازد و بررسی می‌کند؛ هر بسته شناسهٔ ساخت و چک‌سام‌های خودش را دارد.</p>
<p align="right">در ۱۱ دسامبر ۲۰۲۶، مالک تأیید کرد که با اصلاح تنظیم پراکسی، مشکل دانلود CDN گزارش‌شده برطرف شده است. فایرفاکس روی «بدون پراکسی» بود، درحالی‌که گزارش باران استفاده از پراکسی سیستم را نشان می‌داد. این نتیجه، تأیید مالک از عملکرد روی شبکهٔ ویندوز نصب‌شده است؛ بازیابی محدود با GET عادی، بهبود جداگانه‌ای برای سازگاری است. مالک همچنین موفقیت دانلود وردپرس با کلیک تازه را در نسخهٔ نصب‌شدهٔ <span dir="ltr"><code>2.2.1</code></span> تأیید کرد. خطاهای قبلی هنگام ادامهٔ دانلودهای دارای آدرس تنها، با موفقیت این کلیک تازه تناقضی ندارند. گزارش محدود به یک دانلود، رفتار ورود لینک از مرورگر را مشخص نمی‌کند و پذیرش سی‌پنل واقعی همچنان جداست.</p>
<h3 align="right">کد منبع و مجوز</h3>
<p align="right">باران انشعابی مستقل از <a href="https://github.com/TheGreatAzizi/Pulse-Download-Manager">Pulse Download Manager</a> است و با <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE">مجوز عمومی همگانی گنو نسخهٔ ۳ یا بالاتر</a> عرضه می‌شود. نام پدیدآورندگان اصلی و مجوزهای اجزای جانبی در <a href="https://github.com/mehdiporbaba/Baran-Download-Manager">مخزن کد منبع</a> حفظ شده‌اند.</p>

</div>
