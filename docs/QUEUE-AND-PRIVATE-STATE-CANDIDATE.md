# Queue and local protected-state candidate

Named queues and per-queue start limits share the global limit. Priorities order ready work. Recurring Windows-local weekday/time windows support overnight intervals; a window constrains new starts, not forced interruption. Equal endpoints mean the selected whole day. A queue cannot be deleted while referenced. Link Grabber accepted batches produce one terminal summary. File checks and shell launches no longer run on the WinForms UI thread.

Native state and inbox version 2 use Windows CurrentUser DPAPI for request headers, GitHub token and query-bearing top-level URLs; protected partial URLs use version 2. Version 1 is readable; the legacy Electron runtime must not overwrite v2. Original migration and recovery backups can still contain previously stored plaintext; they are retained and require separate explicit cleanup if desired. A different Windows account cannot decrypt the protected state; fail closed. Nested metadata and complete log audit are not yet covered.

<div dir="rtl" lang="fa" align="right">
<p>صف مستقل، اولویت و سقف هر صف با سقف کلی، بازه شروع براساس روز هفته و ساعت محلی ویندوز، و جابه‌جایی وظیفه غیرفعال افزوده شدند. بازه فقط شروع کار جدید را کنترل می‌کند و دانلود فعال را قطع نمی‌کند. اعلان گروه لینک‌گیر پس از وضعیت نهایی اعضای پذیرفته‌شده یک بار نمایش داده می‌شود. بررسی فایل و اجرای پوسته از ترد UI جدا شد.</p>
<p>نسخه ۲ وضعیت و صندوق از DPAPI همان حساب ویندوز برای هدر، توکن گیت‌هاب و URLهای سطح اول دارای query استفاده می‌کند. نسخه ۱ خوانده می‌شود؛ موتور قدیمی نباید نسخه جدید را بازنویسی کند. نسخه‌های پشتیبان قدیمی ممکن است اطلاعات قبلی را بدون رمزگذاری داشته باشند و عمداً حذف نشده‌اند. همهٔ داده‌های تودرتو یا لاگ‌ها هنوز تحت این سیاست نیستند. تست جدید، CI و پذیرش واقعی ویندوز لازم‌اند.</p>
</div>
