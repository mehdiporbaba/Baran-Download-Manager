<!-- Generated from docs/releases/v2.2.1.json; edit paired translations there. -->
<a id="en-v2-2-1"></a>

# Baran Download Manager `2.2.1` — WordPress, cPanel and download diagnostics

[فارسی](#fa-v2-2-1)

In this release candidate, Baran can save supported WordPress admin exports and cPanel downloads directly from Firefox. The browser requests the file once using your existing sign-in. Baran receives the original response over a local connection. This avoids a second request that could fail with `HTTP 400` or `HTTP 404` when a session or a single-use link is required.

## How to download an export

- Connect Firefox extension `1.0.5` to Baran `2.2.1`. Enable **Use Baran for new downloads** and grant the requested permissions. Open a normal tab, sign in and click Export or Download in the panel. Pasting the URL into Baran cannot transfer the existing browser response.

- For recognized same-origin panel links, the extension streams supported `GET` attachments with status `HTTP 200` to Baran without copying login cookies. Follow progress in Baran. The file goes directly into your configured download folder. If the name is taken, Baran adds a number. Keep the signed-in tab open while the transfer is in progress.

- If the transfer is interrupted after it starts, click the download button in the panel again. Baran cannot recover a file when the original request returns an error or a login page. Private windows, `POST` forms, unsupported file types and custom panel paths may be outside this workflow. Public files such as those in `wp-content/uploads` still download normally.

`Analyze` and download start now use the same entered `Referer`, `User-Agent` and `Cookie` headers. A newly opened form probes with an empty header snapshot so an earlier form cannot supply its credentials. `FTP` credential values retain their existing handling. This fixes a definite request inconsistency; it does not establish the cause of the reported CDN failure.

Single and grouped browser context-menu sends now populate the visible `Link Grabber` input and select their stored rows, including existing links sent again. Cold-start imports wait for the renderer; rapid imports are combined. Search and package/extension filters reset for incoming links, and older list responses cannot overwrite newer rows. Existing draft text and complete URL queries are preserved, and the review table appears before advanced tools.

## Download errors and diagnostic reports

The native Windows build automatically records download diagnostics in size-limited, rotating `JSONL` files. Each task records its stages, error categories, available HTTP status codes, connection routing mode, retries and transferred bytes. Sanitized server names identify the destination; complete links, URL queries, cookie contents and personal folder paths are omitted.

The failure reason appears at the top of the download window and task details, and directly in the download list. Choose **Export diagnostics** beside the error to save a report for that task, or open **Settings → General → Export diagnostics** for a general report. Choose a local file in the save dialog. Baran confirms a successful save; cancelling does not produce an error. Reports are never sent automatically. Send the saved `JSONL` file yourself when requesting support.

Diagnostics start with this update and cannot reconstruct events from older versions. After installing the candidate, repeat the failed download once, then export its report. Records already removed by log rotation are also unavailable. A missing detailed error is shown explicitly instead of leaving an unexplained Failed status.

## Install or upgrade on Windows

Back up your profile. Pause active transfers and quit Baran from its tray menu. On Windows 10 or 11 x64, run `Baran-Download-Manager-Native-Setup-2.2.1-x64.exe` or extract `Baran-Download-Manager-Native-Portable-2.2.1-x64.zip` and run `Baran Download Manager.exe`. Use Repair connection after moving a Portable installation. The desktop app requires .NET Framework 4.6.2 or newer and Microsoft WebView2 Evergreen.

The Windows packages include `Baran-Firefox-Extension-1.0.5-signed.xpi`, verified against Mozilla’s production add-on root and the submitted source. Install this extension in Firefox `142.0` or later through Baran’s Browser integration settings. Install Windows builds manually and verify them against `SHA256SUMS-Native-2.2.1.txt`. The Windows installer lacks an Authenticode publisher signature.

## Checks and limitations

The desktop supports up to four simultaneous panel transfers, up to 1 TiB per file, and cleans up transfers after 90 seconds of inactivity. [Windows CI](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500183176) passed 38 unit tests and native file-transfer checks. The [Firefox 161 test](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500182893) received 2,097,408 matching bytes from each local WordPress/cPanel fixture with a single authenticated request, including a compressed response. These tests used a temporary extension and synthetic sessions. A live WordPress or cPanel account test remains a separate check. Results depend on browser permissions and the response sent by each site.

At `d56ec8e8feade67f7b814393a5b3bc404afb73f5`, [Firefox acceptance CI](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48534169212) permanently installed the unchanged Mozilla-signed extension `1.0.5` in Firefox `161.0` on Linux with signature enforcement enabled. Firefox reported the extension active, with `signedState: 2`, `location: app-profile` and `temporaryInstall: false`. Unsigned and tampered packages were rejected. The original-response transfer job also passed in the same run using isolated fixtures. This verifies installation in that environment; the owner’s production account, Windows browser profile and network remain separate acceptance checks.

## Source and license

Baran is an independently maintained fork of [Pulse Download Manager](https://github.com/TheGreatAzizi/Pulse-Download-Manager) under [GNU GPL v3 or later](https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE). Original attribution and third-party licenses remain in the [source repository](https://github.com/mehdiporbaba/Baran-Download-Manager).

<a id="fa-v2-2-1"></a>

<div dir="rtl" lang="fa" align="right">
<h2 align="right">باران دانلود منیجر <span dir="ltr"><code>2.2.1</code></span> — دانلود از وردپرس و سی‌پنل و گزارش عیب‌یابی</h2>
<p align="right"><a href="#en-v2-2-1" dir="ltr">English</a></p>
<p align="right">در این نسخهٔ آزمایشی، باران می‌تواند فایل‌های پشتیبانی‌شدهٔ پیشخوان وردپرس و سی‌پنل را مستقیم از فایرفاکس بگیرد و ذخیره کند. مرورگر با همان حسابی که واردش شده‌اید یک بار فایل را درخواست می‌کند و باران پاسخ اصلی را از طریق ارتباط محلی دریافت می‌کند. در نتیجه درخواست دومی در کار نیست که به‌خاطر نبودن نشست ورود یا یک‌بارمصرف بودن لینک با خطای <span dir="ltr"><code>HTTP 400</code></span> یا <span dir="ltr"><code>HTTP 404</code></span> روبه‌رو شود.</p>
<h3 align="right">روش دریافت فایل خروجی</h3>
<ul>
<li align="right">افزونهٔ <span dir="ltr"><code>1.0.5</code></span> فایرفاکس را به باران <span dir="ltr"><code>2.2.1</code></span> وصل کنید. گزینهٔ <strong>Use Baran for new downloads</strong> را فعال کنید و مجوزهای درخواستی را بدهید. در یک تب عادی وارد حساب شوید و در پنل روی «خروجی گرفتن» یا «دانلود» کلیک کنید. با چسباندن لینک در باران نمی‌توان پاسخی را که مرورگر دریافت کرده است به برنامه منتقل کرد.</li>
<li align="right">برای لینک‌های شناسایی‌شده از همان مبدأ پنل، افزونه فایل‌های پیوست پشتیبانی‌شده را که با درخواست <span dir="ltr"><code>GET</code></span> و پاسخ <span dir="ltr"><code>HTTP 200</code></span> دریافت شده‌اند، بدون کپی کردن کوکی‌های ورود به‌تدریج به باران می‌فرستد. پیشرفت دانلود را در باران ببینید. فایل مستقیماً در پوشهٔ دانلودی که تعیین کرده‌اید ذخیره می‌شود. اگر فایلی به همین نام وجود داشته باشد، باران عددی به نام فایل جدید اضافه می‌کند. تا پایان انتقال، تب پنل را باز نگه دارید.</li>
<li align="right">اگر انتقال پس از شروع قطع شد، دوباره در پنل روی دکمهٔ دانلود کلیک کنید. اگر پاسخ اولیهٔ سایت خطا یا صفحهٔ ورود باشد، باران نمی‌تواند فایل را دریافت کند. پنجره‌های خصوصی، فرم‌های <span dir="ltr"><code>POST</code></span>، انواع فایل پشتیبانی‌نشده و مسیرهای سفارشی پنل ممکن است مشمول این روش نشوند. فایل‌های عمومی مانند فایل‌های مسیر <span dir="ltr"><code>wp-content/uploads</code></span> همچنان به روش عادی دانلود می‌شوند.</li>
</ul>

<p align="right">دکمهٔ <span dir="ltr"><code>Analyze</code></span> و شروع دانلود اکنون از همان سرآیندهای واردشدهٔ <span dir="ltr"><code>Referer</code></span>، <span dir="ltr"><code>User-Agent</code></span> و <span dir="ltr"><code>Cookie</code></span> استفاده می‌کنند. تحلیل خودکار فرم تازه با سرآیندهای خالی انجام می‌شود تا اطلاعات ورود فرم قبلی به آن راه پیدا نکند. شیوهٔ استفاده از مقادیر اطلاعات ورود <span dir="ltr"><code>FTP</code></span> حفظ شده است. این تغییر یک ناسازگاری قطعی در درخواست‌ها را رفع می‌کند؛ علت شکست گزارش‌شده در CDN همچنان باید بررسی شود.</p>
<p align="right">ارسال تکی و گروهی از منوی راست‌کلیک مرورگر اکنون کادر قابل مشاهدهٔ <span dir="ltr"><code>Link Grabber</code></span> را پر و ردیف‌های ذخیره‌شده را انتخاب می‌کند؛ ارسال دوبارهٔ لینک موجود نیز ردیف آن را نشان می‌دهد. ورود لینک هنگام شروع برنامه تا آماده‌شدن رابط نگه داشته و ارسال‌های سریع با هم ترکیب می‌شوند. جست‌وجو و فیلترهای بسته و پسوند برای لینک‌های تازه پاک می‌شوند و پاسخ قدیمی فهرست نمی‌تواند ردیف‌های جدید را بازنویسی کند. متن قبلی کادر و Query کامل لینک حفظ می‌شود و جدول بررسی پیش از ابزارهای پیشرفته نمایش داده می‌شود.</p>
<h3 align="right">خطاهای دانلود و گزارش عیب‌یابی</h3>
<p align="right">نسخهٔ بومی ویندوز، رویدادهای عیب‌یابی دانلود را خودکار در فایل‌های <span dir="ltr"><code>JSONL</code></span> با حجم محدود ثبت می‌کند و فایل‌های قدیمی را به‌نوبت جایگزین می‌کند. برای هر دانلود، مرحله‌های اجرا، نوع خطا، کد وضعیت HTTP در صورت دریافت پاسخ، حالت مسیریابی اتصال، تلاش‌های مجدد و بایت‌های منتقل‌شده ثبت می‌شوند. نام پالایش‌شدهٔ سرور، مقصد را مشخص می‌کند؛ لینک کامل، پارامترهای نشانی، محتوای کوکی و مسیر پوشه‌های شخصی در گزارش قرار نمی‌گیرند.</p>
<p align="right">علت خطا در بالای پنجرهٔ دانلود و بخش جزئیات وظیفه، و مستقیماً در فهرست دانلودها نمایش داده می‌شود. برای ذخیرهٔ گزارش همان دانلود، کنار خطا گزینهٔ <strong>ذخیرهٔ گزارش عیب‌یابی</strong> را بزنید؛ برای گزارش کلی به <strong>تنظیمات ← عمومی ← ذخیرهٔ گزارش عیب‌یابی</strong> بروید. در پنجرهٔ ذخیره، یک فایل روی رایانه انتخاب کنید. باران ذخیرهٔ موفق را تأیید می‌کند و لغو پنجره خطا محسوب نمی‌شود. گزارش خودکار ارسال نمی‌شود. هنگام درخواست پشتیبانی، فایل <span dir="ltr"><code>JSONL</code></span> ذخیره‌شده را خودتان بفرستید.</p>
<p align="right">ثبت گزارش با این به‌روزرسانی شروع می‌شود و رویدادهای نسخه‌های قبلی قابل بازسازی نیستند. پس از نصب نسخهٔ آزمایشی، دانلود ناموفق را یک بار دوباره اجرا کنید و سپس گزارش آن را ذخیره کنید. رویدادهایی که با جایگزینی فایل‌های قدیمی حذف شده‌اند نیز در دسترس نیستند. اگر جزئیات خطا موجود نباشد، این موضوع صریحاً نمایش داده می‌شود و وضعیت «ناموفق» بدون توضیح باقی نمی‌ماند.</p>
<h3 align="right">نصب یا ارتقا در ویندوز</h3>
<p align="right">از پروفایل خود پشتیبان بگیرید. دانلودهای فعال را متوقف کنید و از منوی باران کنار ساعت ویندوز از برنامه خارج شوید. در ویندوز ۱۰ یا ۱۱ نسخهٔ ۶۴ بیتی، فایل <span dir="ltr"><code>Baran-Download-Manager-Native-Setup-2.2.1-x64.exe</code></span> را اجرا کنید یا <span dir="ltr"><code>Baran-Download-Manager-Native-Portable-2.2.1-x64.zip</code></span> را استخراج و <span dir="ltr"><code>Baran Download Manager.exe</code></span> را اجرا کنید. پس از جابه‌جایی نسخهٔ قابل‌حمل، «تعمیر اتصال» را بزنید. برنامه به ‎.NET Framework نسخهٔ ۴٫۶٫۲ یا جدیدتر و Microsoft WebView2 Evergreen نیاز دارد.</p>
<p align="right">بسته‌های ویندوز فایل <span dir="ltr"><code>Baran-Firefox-Extension-1.0.5-signed.xpi</code></span> را به همراه دارند. امضای آن با گواهی ریشهٔ رسمی افزونه‌های موزیلا و محتوای آن با کد ارسال‌شده تطبیق داده شده است. این افزونه را در فایرفاکس <span dir="ltr"><code>142.0</code></span> یا جدیدتر از بخش «اتصال مرورگرها» در تنظیمات باران نصب کنید. فایل‌های نسخهٔ ویندوز را با <span dir="ltr"><code>SHA256SUMS-Native-2.2.1.txt</code></span> تطبیق دهید و به‌صورت دستی نصب کنید. نصب‌کنندهٔ ویندوز امضای ناشر Authenticode ندارد.</p>
<h3 align="right">آزمون‌ها و محدودیت‌ها</h3>
<p align="right">برنامهٔ دسکتاپ هم‌زمان تا چهار فایل را از پنل دریافت می‌کند. سقف حجم هر فایل یک تبی‌بایت است و برنامه پس از ۹۰ ثانیه بی‌فعالیتی انتقال را پاک‌سازی می‌کند. <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500183176">آزمون ویندوز</a> شامل ۳۸ تست واحد و بررسی انتقال فایل در برنامهٔ بومی موفق بود. <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500182893">آزمون فایرفاکس ۱۶۱</a> از هر نمونهٔ محلی وردپرس و سی‌پنل ۲٬۰۹۷٬۴۰۸ بایت منطبق را با یک درخواست احرازهویت‌شده دریافت کرد. پاسخ فشرده نیز آزموده شد. این آزمون‌ها با افزونهٔ موقت و نشست‌های ساختگی انجام شدند. آزمایش با حساب واقعی وردپرس یا سی‌پنل همچنان یک بررسی جداگانه است. نتیجه به مجوزهای مرورگر و پاسخ هر سایت بستگی دارد.</p>
<p align="right">در نسخهٔ کد <span dir="ltr"><code>d56ec8e8feade67f7b814393a5b3bc404afb73f5</code></span>، <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48534169212">آزمون پذیرش فایرفاکس</a> افزونهٔ بدون تغییر <span dir="ltr"><code>1.0.5</code></span> با امضای موزیلا را به‌صورت دائمی در فایرفاکس <span dir="ltr"><code>161.0</code></span> روی لینوکس نصب کرد؛ الزام بررسی امضا فعال بود. فایرفاکس افزونه را فعال گزارش کرد و مقادیر <span dir="ltr"><code>signedState: 2</code></span>، <span dir="ltr"><code>location: app-profile</code></span> و <span dir="ltr"><code>temporaryInstall: false</code></span> ثبت شدند. بسته‌های بدون امضا و دست‌کاری‌شده رد شدند. آزمون انتقال پاسخ اصلی نیز در همان اجرا با نمونه‌های جداگانه موفق بود. این نتیجه، پذیرش نصب در همان محیط را تأیید می‌کند؛ حساب واقعی مالک، پروفایل مرورگر ویندوز او و شبکهٔ مورد استفاده همچنان به آزمون پذیرش جداگانه نیاز دارند.</p>
<h3 align="right">کد منبع و مجوز</h3>
<p align="right">باران انشعابی مستقل از <a href="https://github.com/TheGreatAzizi/Pulse-Download-Manager">Pulse Download Manager</a> است و با <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE">مجوز عمومی همگانی گنو نسخهٔ ۳ یا بالاتر</a> عرضه می‌شود. نام پدیدآورندگان اصلی و مجوزهای اجزای جانبی در <a href="https://github.com/mehdiporbaba/Baran-Download-Manager">مخزن کد منبع</a> حفظ شده‌اند.</p>

</div>
