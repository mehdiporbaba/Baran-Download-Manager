# Native multi-route HTTP engine candidate

Baseline: merged main b2ffa057b5d4ed828e19e68f637d19ab7b94acbe. Native CI 48241730371 passed, including real multipart RAR verification. The new implementation is a candidate, not a released binary.

New HTTP tasks with known size, strong ETag and multiple connections can plan more bounded blocks than workers. Workers claim exclusive disjoint blocks from a shared queue. Existing version-1 sidecars retain their old layout; new block plans use a bounded marker and validate contiguous coverage. Checkpoint flush-before-offset is preserved. The response body idle timer runs only during network reads, not rate-limit waits or disk writes.

Connected services offers opt-in adapter profiles (1–8 IPv4 adapters). Each uses its own authenticated local tunnel and native adapter-bound DNS/TCP. The file's range/ETag and a small sample must agree before a route is admitted. No unselected system route is used while the mode is enabled. Per-route speed caps and session received-body-byte metrics are separate from physical wire-byte accounting. Configuration changes drain and pause active tasks. Exclusive VPN binding, external media helpers and torrents are not supported simultaneously with fusion. Two NICs sharing one uplink do not guarantee additive speed. Signed or IP-bound links may work on only one route. Samples are not a cryptographic substitute for a trusted full-file checksum. The current mode is IPv4 only, no claim of live two-uplink throughput, IPv6, hedging, active in-flight splits, automatic reconnection indefinitely, or complete VPN confinement.

Tests: deterministic 24 MiB block queue with two workers, stalled-body retry with independent SHA-256, actual selected IPv4 adapter on the Windows runner, route metrics, exclusive VPN and proxy conflict. Real two independent Internet uplinks require installed acceptance. No existing release artifacts or signed XPI changed.

<div dir="rtl" lang="fa" align="right">
<h2>موتور چندمسیرهٔ بومی — کاندیدای توسعه</h2>
<p>دانلودهای جدید با اندازهٔ معلوم و ETag قوی به بلوک‌های مستقل تقسیم می‌شوند. کارگرهای محدود از صف مشترک کار می‌گیرند و فقط یک کارگر مالک نوشتن هر بلوک است. داده‌ها و نقشهٔ فایل ناقص قدیمی حفظ می‌شوند. توقف دریافت در زمان انتظار سرعت یا دیسک به‌عنوان قطعی سرور محسوب نمی‌شود.</p>
<p>در سرویس‌های متصل، انتخاب اختیاری یک تا هشت اینترفیس IPv4، نام، رنگ، سقف سرعت و آمار دریافت در دسترس است. قبل از استفاده از هر مسیر، Range، ETag و نمونهٔ بایت فایل بررسی می‌شود؛ مسیر پیش‌فرض انتخاب‌نشده جایگزین نمی‌شود. تغییر مسیر دانلودها را متوقف می‌کند؛ تورنت، ابزار رسانه و VPN انحصاری در این حالت هم‌زمان مجاز نیستند. آمار حجم فقط بایت بدنهٔ دریافت‌شده در نشست جاری است، نه کل هزینه ترافیک. تست دو اینترنت مستقل، IPv6 و بهبودهای باقی‌مانده در کاتالوگ ۶۹ هدف باز هستند.</p>
</div>
