<!-- Generated from docs/releases/v2.2.1.json; edit paired translations there. -->
<a id="en-v2-2-1"></a>

# Baran Download Manager `2.2.1` — WordPress and cPanel downloads

[فارسی](#fa-v2-2-1)

In this release candidate, Baran can save supported WordPress admin exports and cPanel downloads directly from Firefox. The browser requests the file once using your existing sign-in. Baran receives the original response over a local connection. This avoids a second request that could fail with `HTTP 400` or `HTTP 404` when a session or a single-use link is required.

## How to download an export

- Connect Firefox extension `1.0.5` to Baran `2.2.1`. Enable **Use Baran for new downloads** and grant the requested permissions, including `webRequestFilterResponse`. Open a normal tab, sign in and click Export or Download in the panel. Pasting the URL into Baran cannot transfer the existing browser response.

- For recognized panel links, the extension streams supported `GET` attachments with status `HTTP 200` to Baran without copying login cookies. Follow progress in Baran. The file goes directly into your configured download folder. If the name is taken, Baran adds a number. Firefox displays a short message in the tab.

- If the transfer is interrupted after it starts, click the download button in the panel again. Baran cannot recover a file when the original request returns an error or a login page. Private windows, `POST` forms, unsupported file types and custom panel paths may be outside this workflow. Public files such as those in `wp-content/uploads` still download normally.

## Install or upgrade on Windows

Back up your profile. Pause active transfers and quit Baran from its tray menu. On Windows 10 or 11 x64, run `Baran-Download-Manager-Native-Setup-2.2.1-x64.exe` or extract `Baran-Download-Manager-Native-Portable-2.2.1-x64.zip` and run `Baran Download Manager.exe`. Use Repair connection after moving a Portable installation. The desktop app requires .NET Framework 4.6.2 or newer and Microsoft WebView2 Evergreen.

The test builds still include the Mozilla-signed Firefox extension `1.0.4`. The transfer feature requires Firefox `142.0` or later and extension `1.0.5`. The new ZIP is for Mozilla review only. Public release requires a verified Mozilla signature. Install Windows builds manually and verify them against `SHA256SUMS-Native-2.2.1.txt`. The Windows installer lacks an Authenticode publisher signature.

## Checks and limitations

The desktop supports up to four simultaneous panel transfers, up to 1 TiB per file, and cleans up transfers after 90 seconds of inactivity. Tests use simulated downloads. No live WordPress or cPanel account was used. Results depend on the browser permissions and the response sent by each site.

## Source and license

Baran is an independently maintained fork of [Pulse Download Manager](https://github.com/TheGreatAzizi/Pulse-Download-Manager) under [GNU GPL v3 or later](https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE). Original attribution and third-party licenses remain in the [source repository](https://github.com/mehdiporbaba/Baran-Download-Manager).

<a id="fa-v2-2-1"></a>

<div dir="rtl" lang="fa" align="right">
<h2 align="right">باران دانلود منیجر <span dir="ltr"><code>2.2.1</code></span> — دانلود از وردپرس و سی‌پنل</h2>
<p align="right"><a href="#en-v2-2-1" dir="ltr">English</a></p>
<p align="right">در این نسخهٔ آزمایشی، باران می‌تواند فایل‌های پشتیبانی‌شدهٔ پیشخوان وردپرس و سی‌پنل را مستقیم از فایرفاکس بگیرد و ذخیره کند. مرورگر با همان حسابی که واردش شده‌اید یک بار فایل را درخواست می‌کند و باران پاسخ اصلی را از طریق ارتباط محلی دریافت می‌کند. در نتیجه درخواست دومی در کار نیست که به‌خاطر نبودن نشست ورود یا یک‌بارمصرف بودن لینک با خطای <span dir="ltr"><code>HTTP 400</code></span> یا <span dir="ltr"><code>HTTP 404</code></span> روبه‌رو شود.</p>
<h3 align="right">روش دریافت فایل خروجی</h3>
<ul>
<li align="right">افزونهٔ <span dir="ltr"><code>1.0.5</code></span> فایرفاکس را به باران <span dir="ltr"><code>2.2.1</code></span> وصل کنید. گزینهٔ <strong>Use Baran for new downloads</strong> را فعال کنید و مجوزهای درخواستی از جمله <span dir="ltr"><code>webRequestFilterResponse</code></span> را بدهید. در یک تب عادی وارد حساب شوید و در پنل روی «خروجی گرفتن» یا «دانلود» کلیک کنید. با چسباندن لینک در باران نمی‌توان پاسخی را که مرورگر دریافت کرده است به برنامه منتقل کرد.</li>
<li align="right">برای لینک‌های شناسایی‌شدهٔ پنل، افزونه فایل‌های پیوست پشتیبانی‌شده را که با درخواست <span dir="ltr"><code>GET</code></span> و پاسخ <span dir="ltr"><code>HTTP 200</code></span> دریافت شده‌اند، بدون کپی کردن کوکی‌های ورود به‌تدریج به باران می‌فرستد. پیشرفت دانلود را در باران ببینید. فایل مستقیماً در پوشهٔ دانلودی که تعیین کرده‌اید ذخیره می‌شود. اگر فایلی به همین نام وجود داشته باشد، باران عددی به نام فایل جدید اضافه می‌کند. فایرفاکس پیام کوتاهی در تب نشان می‌دهد.</li>
<li align="right">اگر انتقال پس از شروع قطع شد، دوباره در پنل روی دکمهٔ دانلود کلیک کنید. اگر پاسخ اولیهٔ سایت خطا یا صفحهٔ ورود باشد، باران نمی‌تواند فایل را دریافت کند. پنجره‌های خصوصی، فرم‌های <span dir="ltr"><code>POST</code></span>، انواع فایل پشتیبانی‌نشده و مسیرهای سفارشی پنل ممکن است مشمول این روش نشوند. فایل‌های عمومی مانند فایل‌های مسیر <span dir="ltr"><code>wp-content/uploads</code></span> همچنان به روش عادی دانلود می‌شوند.</li>
</ul>

<h3 align="right">نصب یا ارتقا در ویندوز</h3>
<p align="right">از پروفایل خود پشتیبان بگیرید. دانلودهای فعال را متوقف کنید و از منوی باران کنار ساعت ویندوز از برنامه خارج شوید. در ویندوز ۱۰ یا ۱۱ نسخهٔ ۶۴ بیتی، فایل <span dir="ltr"><code>Baran-Download-Manager-Native-Setup-2.2.1-x64.exe</code></span> را اجرا کنید یا <span dir="ltr"><code>Baran-Download-Manager-Native-Portable-2.2.1-x64.zip</code></span> را استخراج و <span dir="ltr"><code>Baran Download Manager.exe</code></span> را اجرا کنید. پس از جابه‌جایی نسخهٔ قابل‌حمل، «تعمیر اتصال» را بزنید. برنامه به ‎.NET Framework نسخهٔ ۴٫۶٫۲ یا جدیدتر و Microsoft WebView2 Evergreen نیاز دارد.</p>
<p align="right">نسخه‌های آزمایشی همچنان افزونهٔ فایرفاکس <span dir="ltr"><code>1.0.4</code></span> با امضای موزیلا را به همراه دارند. قابلیت انتقال فایل از پنل به فایرفاکس <span dir="ltr"><code>142.0</code></span> یا جدیدتر و افزونهٔ <span dir="ltr"><code>1.0.5</code></span> نیاز دارد. فایل زیپ جدید فقط برای بررسی موزیلا تهیه شده است. انتشار عمومی به تأیید صحت امضای موزیلا نیاز دارد. فایل‌های نسخهٔ ویندوز را با <span dir="ltr"><code>SHA256SUMS-Native-2.2.1.txt</code></span> تطبیق دهید و به‌صورت دستی نصب کنید. نصب‌کنندهٔ ویندوز امضای ناشر Authenticode ندارد.</p>
<h3 align="right">آزمون‌ها و محدودیت‌ها</h3>
<p align="right">برنامهٔ دسکتاپ هم‌زمان تا چهار فایل را از پنل دریافت می‌کند. سقف حجم هر فایل یک تبی‌بایت است و برنامه پس از ۹۰ ثانیه بی‌فعالیتی انتقال را پاک‌سازی می‌کند. در آزمون‌ها از دانلودهای شبیه‌سازی‌شده استفاده شده است. آزمایش با حساب واقعی وردپرس یا سی‌پنل انجام نشده است. نتیجه به مجوزهای مرورگر و پاسخ هر سایت بستگی دارد.</p>
<h3 align="right">کد منبع و مجوز</h3>
<p align="right">باران انشعابی مستقل از <a href="https://github.com/TheGreatAzizi/Pulse-Download-Manager">Pulse Download Manager</a> است و با <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/blob/main/LICENSE">مجوز عمومی همگانی گنو نسخهٔ ۳ یا بالاتر</a> عرضه می‌شود. نام پدیدآورندگان اصلی و مجوزهای اجزای جانبی در <a href="https://github.com/mehdiporbaba/Baran-Download-Manager">مخزن کد منبع</a> حفظ شده‌اند.</p>

</div>
