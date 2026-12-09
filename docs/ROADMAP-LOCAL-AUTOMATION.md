# Local CLI and MCP / خط فرمان و MCP محلی

Enable **Local CLI / MCP** in Settings → General in the native Windows build. The service is off by default and requires Baran running. It exposes a distinct current-user Windows named pipe, denies network logons, and accepts only list, status, add HTTP(S), pause and resume. Other processes running as your Windows account can use it once enabled. Disable it when not needed. No listening TCP port, API key, external AI service, telemetry, deletion, arbitrary settings or shell commands are required or exposed. Status responses omit request URLs, headers and paths (file names remain visible).

From the native installation directory:

```powershell
.\baran-cli.exe list
.\baran-cli.exe add "https://example.com/file.zip" --name file.zip
.\baran-cli.exe status DOWNLOAD_ID
.\baran-cli.exe pause DOWNLOAD_ID
.\baran-cli.exe resume DOWNLOAD_ID
```

For an MCP stdio client, use the absolute path to `baran-cli.exe` as its command and `["mcp"]` as its arguments. The server supports initialize, ping, tools/list and tools/call, with five tools. Compatible versions are negotiated for 2024-11-05 and 2025-03-26. Test with your intended client before installed acceptance. Do not configure clients to initiate downloads without user authorization.

## فارسی

در تنظیمات عمومی نسخهٔ Native، گزینهٔ CLI و MCP محلی را روشن کنید. سرویس پیش‌فرض خاموش است و باران باید در حال اجرا باشد. ارتباط از طریق Named Pipe محدود به همان حساب ویندوز انجام می‌شود. پنج عملیات مشاهدهٔ فهرست، وضعیت، افزودن HTTP(S)، توقف و ادامه در دسترس است. حذف فایل، اجرای فرمان دلخواه، تغییر تنظیمات یا ارسال اطلاعات محرمانهٔ درخواست به ابزار مجاز نیست. نام فایل در خروجی وضعیت نمایش داده می‌شود. سایر برنامه‌های همان حساب ویندوز نیز در صورت فعال بودن سرویس به این عملیات دسترسی دارند.

برای MCP از مسیر کامل فایل اجرایی و آرگومان `mcp` در کلاینت محلی استفاده کنید. این قابلیت نیازی به مدل هوش مصنوعی اضافی، مصرف API، سرویس ابری یا پورت شبکه ندارد. این پیاده‌سازی کاندیدای نسخهٔ ویندوز است و هنوز پذیرش نصب‌شده با کلاینت‌های MCP مختلف لازم دارد.
