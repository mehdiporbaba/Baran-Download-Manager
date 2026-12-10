# Baran browser extension privacy

The extension sends links and visible media URLs to Baran Download Manager on your own computer through Windows Native Messaging. If you enable download capture in Firefox, supported WordPress and cPanel downloads can also send file contents to Baran. The required Firefox data categories describe transfers outside the browser. Baran does not operate an upload or analytics server.

- Clicking a collection action sends the links or media URLs on the active page or selected region.
- Optional **Use Baran for new downloads** observes new HTTP(S) downloads after you enable it and grant the requested permissions. It starts disabled for each browser.
- Private-window downloads, downloads created by another extension, `blob:`/`data:` URLs, passwords, authorization headers and POST request bodies are not transferred. Ordinary collection and automatic capture do not transfer cookies.
- Baran stores the review inbox locally. You can remove inbox items; queued downloads and settings are also kept locally. Downloading a selected file contacts its source server.
- Media tools can use your authorized cookies only when you explicitly choose a browser profile or cookies file in desktop settings. This is separate from the extension's URL collection.
- There is no advertising, telemetry or sale of browsing data in this extension.

This extension is open source under GPL-3.0-or-later. Source and issue tracker: https://github.com/mehdiporbaba/Baran-Download-Manager

## WordPress and cPanel attachments in Firefox

With **Use Baran for new downloads** enabled and access to filter responses (`webRequestFilterResponse`), the extension can send a supported attachment directly to the local desktop app when you request it in a normal tab. This applies to successful `GET` responses (`HTTP 200`) on recognized WordPress admin and cPanel routes. The local app receives the download URL, filename, content type, size if available and the file contents in chunks. The URL can contain temporary access tokens and the file can contain private records or backups. The desktop task keeps only the site origin from this URL, excluding its path and query.

Baran saves the file in your configured download folder. Choose a folder with appropriate access controls. The extension uses the browser's original response without forwarding request cookies, passwords or authorization headers or requesting the file again. Turn off **Use Baran for new downloads** to stop automatic capture. You can also revoke permissions in Firefox. Disabling capture does not delete files already saved.

## Importing a session for one link

A separate, explicitly confirmed action collects a session for one HTTPS link with optional cookies and exact-site host permission. It reads matching nonpartitioned cookies only from the active normal tab's store, checks domain/path/secure/expiry, and sends the bounded header to the local review inbox. Baran protects request state using current-user DPAPI. Session use is restricted to that exact URL and expires after ten minutes. This action requires separate confirmation and does not automatically cancel a browser download. Expired credentials are rejected and scrubbed from live request records; an expired-session marker keeps retries blocked until you deliberately provide a fresh session. Older protected backup generations can remain until normal rotation; deleting a task is not a secure-erasure guarantee. Browser permissions may be revoked in the browser's extension settings.


## Media buttons and recent downloads

Media buttons are enabled only when you choose the popup action for the current normal tab. A local isolated content script watches visible video/audio elements, adds a review button and follows page changes. It stops on navigation or when you turn the buttons off. It sends a URL only when you click a button; it does not inspect network request history or transfer cookies. Hidden, encrypted and `blob:` media are excluded. Plain HLS/DASH source URLs can be collected for the desktop's supported media workflow; collection does not decrypt protected content.

The recent-download list is requested by an explicit refresh in the popup. The local desktop returns at most 20 task names, statuses, byte counts and progress. It does not return file paths, source URLs, request headers or credentials. The list is displayed in the popup and is not saved by the extension.

## Replacing an expired download link

Choose a paused or failed direct download in the desktop and request browser recapture. This creates a five-minute, single-use task ticket in desktop memory. The popup shows the original site origin and task name. Open that site in a normal tab, choose the task and arm the next matching download. The selected ticket is kept only in the browser's session storage; it is removed after successful verification or expiration. Download capture still requires its separate opt-in permission.

For a matching capture the desktop verifies the file identity and existing partial bytes before updating that same task. It keeps the task paused for your review. A failed verification leaves the browser download running and keeps the original task data. A different site cannot consume the ticket. No page script can request session cookies, read desktop task details or arm a replacement; those operations are restricted to the extension popup.

<div dir="rtl" lang="fa" align="right">
<h2>دریافت فایل از وردپرس و سی‌پنل در فایرفاکس</h2>
<p>افزونه از طریق ارتباط محلی ویندوز، لینک‌ها و آدرس رسانه‌های قابل‌مشاهده را به باران روی رایانهٔ خودتان می‌فرستد. دریافت خودکار دانلودها در ابتدا غیرفعال است. اگر گزینهٔ <span dir="ltr">Use Baran for new downloads</span> را فعال کنید و مجوز بررسی پاسخ‌ها <span dir="ltr">(webRequestFilterResponse)</span> را بدهید، افزونه می‌تواند فایل پیوست پشتیبانی‌شده را هنگام درخواست شما در یک تب عادی مستقیماً به برنامهٔ باران بفرستد. این قابلیت برای پاسخ‌های موفق <span dir="ltr">HTTP 200</span> به درخواست‌های <span dir="ltr">GET</span> در مسیرهای شناسایی‌شدهٔ پیشخوان وردپرس و سی‌پنل است. برنامهٔ محلی آدرس دانلود، نام فایل، نوع محتوا، اندازهٔ فایل در صورت مشخص بودن و محتوای فایل را به‌تدریج دریافت می‌کند. آدرس ممکن است حاوی کد موقت دسترسی باشد و فایل ممکن است اطلاعات خصوصی یا نسخهٔ پشتیبان داشته باشد. باران از این آدرس تنها مبدأ سایت را در سابقهٔ دانلود ثبت می‌کند و مسیر و پارامترهای آن را کنار می‌گذارد.</p>
<p>باران فایل را در پوشهٔ دانلودی که تعیین کرده‌اید ذخیره می‌کند. پوشه‌ای را انتخاب کنید که فقط افراد مجاز به آن دسترسی داشته باشند. افزونه از پاسخ اصلی مرورگر استفاده می‌کند، فایل را دوباره درخواست نمی‌کند و کوکی‌ها، گذرواژه یا هدر مجوزدهی درخواست را نمی‌فرستد. برای توقف دریافت خودکار، گزینهٔ <span dir="ltr">Use Baran for new downloads</span> را خاموش کنید. می‌توانید مجوزها را هم در تنظیمات فایرفاکس لغو کنید. این کار فایل‌های ذخیره‌شدهٔ قبلی را حذف نمی‌کند. باران سروری برای دریافت فایل‌ها یا تحلیل رفتار کاربران ندارد.</p>
<h2>دریافت اطلاعات نشست برای یک لینک</h2>
<p>دریافت اطلاعات نشست برای یک لینک <span dir="ltr">HTTPS</span> قابلیت جداگانه‌ای است. با تأیید صریح شما و مجوز دسترسی به کوکی‌ها و همان سایت، افزونه کوکی‌های منطبق و تفکیک‌نشده را فقط از محل نگهداری کوکی‌های تب عادی فعال می‌خواند. پس از کنترل دامنه، مسیر، امنیت و انقضا، هدر کوکی با اندازهٔ محدود را به صندوق بررسی محلی می‌فرستد. باران با <span dir="ltr">DPAPI</span> ویندوز از اطلاعات درخواست برای کاربر جاری محافظت می‌کند. اعتبار نشست فقط برای همان آدرس و به مدت ده دقیقه است. این کار دانلود مرورگر را خودکار لغو نمی‌کند.</p>
<h2>دکمهٔ رسانه و دانلودهای اخیر</h2>
<p>دکمه‌های رسانه فقط با انتخاب شما در پنجرهٔ افزونه و برای تب عادی فعلی فعال می‌شوند. کد محلی و جدا از اسکریپت‌های صفحه، ویدیو و صوت قابل‌مشاهده را بررسی می‌کند، دکمهٔ ارسال برای بررسی را نشان می‌دهد و تغییرات صفحه را دنبال می‌کند. با خروج از صفحه یا خاموش‌کردن دکمه‌ها، این بررسی متوقف می‌شود. فقط هنگام کلیک شما آدرس رسانه فرستاده می‌شود؛ سابقهٔ درخواست‌های شبکه بررسی نمی‌شود و کوکی ارسال نمی‌شود. رسانهٔ مخفی، رمزگذاری‌شده و آدرس blob کنار گذاشته می‌شود. آدرس مستقیم HLS یا DASH برای مسیر رسانهٔ پشتیبانی‌شده در برنامه قابل جمع‌آوری است؛ این کار محتوای حفاظت‌شده را رمزگشایی نمی‌کند.</p>
<p>فهرست دانلودهای اخیر فقط با زدن دکمهٔ به‌روزرسانی خوانده می‌شود. برنامهٔ محلی حداکثر نام، وضعیت، تعداد بایت و پیشرفت ۲۰ دانلود را برمی‌گرداند. مسیر فایل، آدرس مبدأ، هدر درخواست و اطلاعات ورود برگردانده نمی‌شود. فهرست در پنجرهٔ افزونه نمایش داده می‌شود و افزونه آن را ذخیره نمی‌کند.</p>
<h2>جایگزینی لینک منقضی</h2>
<p>در برنامهٔ باران، دانلود مستقیم متوقف‌شده یا خطادار را انتخاب کنید و دریافت دوبارهٔ لینک از مرورگر را بخواهید. مجوز یک‌بارمصرف با اعتبار پنج دقیقه در حافظهٔ برنامه ساخته می‌شود. افزونه نام دانلود و مبدأ سایت اصلی را نشان می‌دهد. سایت را در تب عادی باز کنید، دانلود را انتخاب کنید و دریافت لینک بعدی همان سایت را فعال کنید. مجوز انتخاب‌شده فقط در حافظهٔ نشست مرورگر نگه‌داری می‌شود و پس از موفقیت یا انقضا حذف می‌شود. دریافت خودکار دانلود همچنان به اجازهٔ جداگانهٔ شما نیاز دارد.</p>
<p>برای لینک منطبق، باران پیش از جایگزینی لینک همان دانلود، هویت فایل و بایت‌های دریافت‌شده را بررسی می‌کند. دانلود برای بررسی شما متوقف باقی می‌ماند. اگر بررسی موفق نباشد، دانلود مرورگر ادامه می‌یابد و دادهٔ دانلود اصلی حفظ می‌شود. سایت دیگری نمی‌تواند این مجوز را مصرف کند. اسکریپت صفحه نمی‌تواند کوکی نشست بخواهد، جزئیات دانلودهای باران را بخواند یا جایگزینی را فعال کند؛ این عملیات فقط از پنجرهٔ خود افزونه پذیرفته می‌شود.</p>
<p>کوکی‌های نشست منقضی از دادهٔ زندهٔ درخواست پاک می‌شوند و نشانهٔ انقضا، تلاش مجدد را تا دریافت صریح نشست تازه مسدود نگه می‌دارد. نسخه‌های پشتیبان رمزگذاری‌شدهٔ قدیمی ممکن است تا گردش معمول پشتیبان باقی بمانند؛ حذف دانلود به معنای تضمین پاک‌سازی غیرقابل‌بازگشت نیست.</p>
</div>
