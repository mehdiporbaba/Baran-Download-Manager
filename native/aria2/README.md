# Baran aria2 IPv4 transport overlay

This directory contains a GPL-2.0-or-later source overlay for **aria2 1.37.0**,
upstream commit `02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a`. The exact patch digest
is recorded in `source.json`. The source engine keeps aria2's existing torrent
piece picker, hash verification, selected-file handling and single content store.
It does not launch a downloader per adapter or fetch duplicate whole files.

The build recipe is `../aria2-build.ps1`. It records the upstream commit, patch
digest, dependency inventory, build options and resulting executable digest,
and packages the complete corresponding source. A build artifact and a passing
parser fixture alone do not authorize a runtime pin or prove two-uplink behavior.
The native application requires the separately pinned manifest/executable and
the live RPC capability handshake before it enables the policy.

## Explicit policy contract

The opt-in environment variable is `BARAN_ARIA2_ROUTES_FILE`. Its value must be
an absolute Windows drive path to a regular local file, without reparse points.
The file is read once before the engine starts network activity. Missing
environment means normal upstream networking; a present but empty, unreadable,
malformed or unsupported policy fails initialization. The application creates
and holds the profile-owned policy file for the child process lifetime.

The file is ASCII, at most 4,096 bytes, with LF or CRLF separators. It contains
one header and one to eight route rows, with no comments or empty internal rows:

```text
BARAN-ARIA2-IPV4-V1
192.168.10.2|15|000600000000000f|192.168.10.1
10.20.30.40|16|0006000000000010|10.20.30.1,1.1.1.1
```

Each row contains source IPv4, decimal Windows interface index, sixteen-digit
hexadecimal interface LUID and one to three comma-separated numeric IPv4 DNS
servers. These example identities are illustrative, not usable adapter settings.
The application obtains current source/index/LUID/DNS from the selected adapter.
The engine independently requires an up adapter with that exact LUID/index and
a preferred, valid source address. Duplicate source addresses, indices or LUIDs,
noncanonical addresses, loopback/multicast/unspecified sources and DNS names are
rejected. The configured numeric DNS servers are authoritative for that route;
the engine does not ask Windows DNS for a fallback. This also permits an isolated
wire fixture to use its own numeric DNS server without changing host DNS settings.

## Socket behavior

| Transport | Enforced behavior |
| --- | --- |
| Outbound peer and tracker TCP | Round-robin across selected routes; source IPv4 bind plus `IP_UNICAST_IF` before `connect` |
| DNS UDP and TCP | Per-channel selected route; explicit DNS servers; c-ares configuration callback binds source and interface **before** `connect` |
| DHT and UDP trackers | First selected route only, including source bind and interface option |
| Peer listeners and incoming peers | First selected route only; accepted sockets retain and verify its identity |
| RPC | Explicit RPC listener role at `127.0.0.1`; accepted management sockets inherit that role |
| IPv6, LPD and multicast | Disabled/refused while this policy is active |
| Conflicting interface/proxy/public-RPC startup options | Refused |
| Synchronous hostname resolution | Refused; numeric parsing only |

Setting `IP_UNICAST_IF` is followed by `getsockopt` verification. Microsoft
documents the setter's index in network byte order and the getter's result in
host byte order. The backend checks adapter identity and source availability
before socket creation, DNS processing and application data I/O. A policy or
route error permanently closes data transport for that process; it never falls
back to an unselected adapter. Explicit RPC sockets remain available to report
the failure. The parent application also monitors selected adapter identity and
DNS changes and stops its owned child when that policy changes.

The loopback exception is not inferred from a destination address. Only
`HttpListenCommand` requests the RPC role; a peer listener cannot use the RPC
exemption by supplying a loopback address. Existing upstream listener port
selection still operates inside the selected address, so an occupied port does
not cause a wildcard/interface fallback.

WinTLS in active mode performs explicit cached Windows certificate-chain and
SSL policy validation, including server name, server-auth EKU, expiration,
trusted chain and revocation evidence. Automatic issuer/root/CRL/OCSP retrieval
is disabled for that verification because it would bypass aria2's socket policy.
Missing required cached material fails verification. The policy does not enable
`--check-certificate=false`, add trusted roots or edit the owner's certificate
store. The pinned upstream WinTLS backend does not support a custom CA bundle
file. Normal unbound WinTLS behavior remains upstream behavior.

## Capability handshake

The executable's `--version` output contains exactly:

```text
Baran route protocol: BARAN-ARIA2-IPV4-V1
```

`aria2.getVersion` additionally returns:

```json
{
  "baranRouteProtocol": "BARAN-ARIA2-IPV4-V1",
  "baranRoutePolicyActive": true,
  "baranRouteCount": 2
}
```

Without an active policy the boolean is `false` and the count is zero. The
application checks actual JSON types, active state and exact requested count,
as well as the independently pinned artifact identity. A marker string alone
is not sufficient to accept a binary.

## Verification and limits

`route-config-test.cc` compiles against `BaranRouteConfig.h` from the applied
upstream tree. Its 44 checks cover canonical identities, row/size/count limits,
duplicates, malformed ASCII, invalid source/DNS ranges and boundary indices.

`route-socket-probe.cc` compiles the **same** `BaranRoute.cc` with a standalone
exception dependency. It changes no routing behavior. On Windows and with an
active policy it inspects actual Winsock TCP rotation, source addresses and
`IP_UNICAST_IF`, verifies primary UDP/listener binding, proves explicit RPC role
separation, then deliberately trips permanent transport refusal. It makes no
outbound connection and changes no NIC, route, DNS or firewall setting.

`tests/aria2-route.integration.mjs` performs the separate real-engine wire gate:
local selected-address DNS/trackers/peer traffic, actual torrent bytes and refusal
cases. The native application policy fixture exercises parent/child lifetime
and runtime identity checks. Test output, artifact hashes and CI results must
be recorded before runtime enablement.

Two distinct physical uplinks, public peers/DHT, interface disappearance under
load and installed behavior still need their corresponding environment. UDP,
DHT and listeners intentionally use the first route; this is not DHT bandwidth
aggregation. TCP connections are distributed across selected routes within one
torrent session. Throughput improvement depends on available independent paths
and peer capacity and is not guaranteed by the scheduler or local fixtures.

## Primary API and source references

- [Pinned aria2 source](https://github.com/aria2/aria2/tree/02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a)
- [Windows IPv4 socket options](https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-ip-socket-options)
- [c-ares pre-connect socket configuration callback](https://c-ares.org/docs/ares_set_socket_configure_callback.html)
- [c-ares creation callback ordering](https://c-ares.org/docs/ares_set_socket_callback.html)
- [Windows certificate chain retrieval and cache-only flags](https://learn.microsoft.com/en-us/windows/win32/api/wincrypt/nf-wincrypt-certgetcertificatechain)
- [Windows Schannel credential behavior](https://learn.microsoft.com/en-us/windows/win32/api/schannel/ns-schannel-schannel_cred)

---

<div dir="rtl" lang="fa" align="right">

# وصلهٔ انتقال IPv4 باران برای aria2

این پوشه وصلهٔ سورس **aria2 1.37.0** را با مجوز
<span dir="ltr">GPL-2.0-or-later</span> در بر دارد. وصله روی کامیت مشخص پروژهٔ اصلی،
<span dir="ltr"><code>02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a</code></span>، اعمال می‌شود
و هش دقیق آن در <span dir="ltr"><code>source.json</code></span> ثبت شده است.
موتور همچنان از انتخاب‌گر قطعه‌های تورنت، بررسی هش، مدیریت فایل‌های انتخاب‌شده و
محل ذخیرهٔ مشترک خود aria2 استفاده می‌کند. برای هر آداپتور دانلودر جداگانه‌ای اجرا
نمی‌شود و نسخه‌های کامل و تکراری فایل دریافت نمی‌شوند.

دستور ساخت در <span dir="ltr"><code>../aria2-build.ps1</code></span> قرار دارد.
این فرایند کامیت مبنا، هش وصله، فهرست وابستگی‌ها، گزینه‌های ساخت و هش فایل اجرایی
نهایی را ثبت می‌کند و سورس کامل متناظر را نیز در بسته می‌گذارد. صرف ساخته‌شدن یک
فایل اجرایی و موفقیت آزمون تجزیه‌گر، برای تثبیت هویت فایل اجرایی در برنامه یا
اثبات عملکرد روی دو اتصال بالادستی کافی نیست. برنامهٔ بومی، پیش از فعال‌کردن این
سیاست، هم فهرست مشخصات و فایل اجرایی با هویت از پیش تثبیت‌شده را بررسی می‌کند و
هم قابلیت‌ها را از طریق ارتباط زندهٔ RPC تأیید می‌کند.

## قرارداد صریح سیاست

فعال‌سازی اختیاری با متغیر محیطی
<span dir="ltr"><code>BARAN_ARIA2_ROUTES_FILE</code></span> انجام می‌شود.
مقدار آن باید مسیر مطلق یک فایل عادی و محلی در درایو ویندوز باشد و مسیر نباید
شامل پیوند یا نقطهٔ بازتفسیر فایل‌سیستم باشد. فایل فقط یک بار، پیش از شروع
فعالیت شبکهٔ موتور، خوانده می‌شود. نبودن این متغیر یعنی استفاده از رفتار معمول
شبکه در نسخهٔ اصلی. اگر متغیر وجود داشته باشد ولی فایل یا مقدار آن خالی،
خواندنش ناممکن، قالبش نامعتبر یا سیاست آن پشتیبانی‌نشده باشد، راه‌اندازی شکست
می‌خورد. برنامه فایل سیاست را در محدودهٔ پروفایل خودش می‌سازد و تا پایان عمر
فرایند فرزند آن را باز نگه می‌دارد.

فایل باید ASCII، حداکثر ۴۰۹۶ بایت و دارای جداکنندهٔ خط LF یا CRLF باشد. یک سطر
عنوان و یک تا هشت سطر مسیر دارد؛ توضیح اضافی و سطر خالی میان آن‌ها مجاز نیست:

<div dir="ltr" align="left">

```text
BARAN-ARIA2-IPV4-V1
192.168.10.2|15|000600000000000f|192.168.10.1
10.20.30.40|16|0006000000000010|10.20.30.1,1.1.1.1
```

</div>

هر سطر شامل نشانی IPv4 مبدأ، شاخص عددی رابط ویندوز در مبنای ده، شناسهٔ LUID
رابط در قالب شانزده رقم مبنای شانزده و یک تا سه نشانی عددی IPv4 برای سرورهای DNS
است که با ویرگول جدا می‌شوند. شناسه‌های نمونه فقط برای توضیح قالب هستند و
تنظیمات قابل استفادهٔ آداپتور محسوب نمی‌شوند. برنامه مبدأ، شاخص، LUID و DNS
فعلی را از آداپتور انتخاب‌شده می‌گیرد. موتور نیز مستقلاً بررسی می‌کند که آداپتور
فعال باشد، شاخص و LUID دقیقاً مطابقت داشته باشند و نشانی مبدأ معتبر و در وضعیت
ترجیح‌داده‌شده باشد. مبدأ، شاخص یا LUID تکراری، نشانی با قالب غیرمعیار، مبدأ
حلقهٔ محلی، چندپخشی یا نامشخص و نام دامنه به‌جای نشانی عددی DNS رد می‌شوند.
فقط سرورهای عددی DNS داخل همان سطر برای آن مسیر معتبرند و موتور در صورت شکست
سراغ DNS ویندوز نمی‌رود. این قرارداد به آزمون مستقل ترافیک واقعی نیز اجازه
می‌دهد بدون تغییر تنظیمات DNS میزبان، از سرور DNS عددی خودش استفاده کند.

## رفتار سوکت‌ها

| نوع ارتباط | رفتار اعمال‌شده |
| --- | --- |
| TCP خروجی به همتاها و ردیاب‌ها | چرخش نوبتی میان مسیرهای انتخاب‌شده؛ اتصال سوکت به IPv4 مبدأ و اعمال <span dir="ltr"><code>IP_UNICAST_IF</code></span> پیش از <span dir="ltr"><code>connect</code></span> |
| UDP و TCP مربوط به DNS | مسیر انتخاب‌شده برای هر کانال، سرورهای DNS صریح و اتصال مبدأ و رابط در تابع تنظیم سوکت c-ares، **پیش از** <span dir="ltr"><code>connect</code></span> |
| DHT و ردیاب‌های UDP | فقط نخستین مسیر انتخاب‌شده، همراه با اتصال به مبدأ و اعمال گزینهٔ رابط |
| سوکت‌های شنوندهٔ همتا و همتاهای ورودی | فقط نخستین مسیر انتخاب‌شده؛ سوکت پذیرفته‌شده همان هویت را حفظ و بررسی می‌کند |
| RPC | نقش صریح شنوندهٔ RPC روی <span dir="ltr"><code>127.0.0.1</code></span>؛ سوکت‌های مدیریتی پذیرفته‌شده این نقش را به ارث می‌برند |
| IPv6، کشف همتای محلی LPD و چندپخشی | در زمان فعال‌بودن سیاست غیرفعال یا رد می‌شوند |
| گزینه‌های متعارض رابط، پراکسی یا RPC عمومی هنگام راه‌اندازی | رد می‌شوند |
| تبدیل همگام نام میزبان به نشانی | رد می‌شود؛ فقط تجزیهٔ نشانی عددی مجاز است |

پس از تنظیم <span dir="ltr"><code>IP_UNICAST_IF</code></span>، مقدار واقعی با
<span dir="ltr"><code>getsockopt</code></span> بررسی می‌شود. طبق مستندات مایکروسافت،
شاخص ورودی تابع تنظیم باید با ترتیب بایت شبکه باشد، اما نتیجهٔ تابع خواندن با
ترتیب بایت میزبان برمی‌گردد. بخش شبکه، هویت آداپتور و در دسترس بودن مبدأ را
پیش از ایجاد ارتباط سوکت، پردازش DNS و خواندن یا نوشتن دادهٔ برنامه بررسی می‌کند.
خطای سیاست یا مسیر، انتقال داده را برای آن فرایند تا پایان عمرش متوقف می‌کند و
باعث استفاده از آداپتور انتخاب‌نشده نمی‌شود. سوکت‌های صریح RPC برای گزارش خطا
در دسترس می‌مانند. برنامهٔ والد نیز تغییر هویت آداپتور انتخاب‌شده و DNS را
پایش می‌کند و با تغییر سیاست، فرایند فرزندی را که خودش اجرا کرده متوقف می‌کند.

استثنای حلقهٔ محلی از روی نشانی مقصد حدس زده نمی‌شود. فقط
<span dir="ltr"><code>HttpListenCommand</code></span> نقش RPC را درخواست می‌کند.
شنوندهٔ همتا نمی‌تواند با دادن نشانی حلقهٔ محلی از این استثنا استفاده کند.
انتخاب پورت شنونده در نسخهٔ اصلی همچنان فقط در همان نشانی انتخاب‌شده انجام
می‌شود؛ بنابراین اشغال‌بودن یک پورت، موتور را به نشانی عمومی یا رابط دیگری
منتقل نمی‌کند.

WinTLS در حالت فعال، زنجیرهٔ گواهی ویندوز و سیاست SSL را به‌طور صریح و فقط با
اطلاعات موجود در حافظهٔ نهان بررسی می‌کند. این بررسی شامل نام سرور، کاربرد
گواهی برای احراز هویت سرور یا EKU، انقضا، اعتماد به زنجیره و شواهد ابطال است.
دریافت خودکار صادرکننده، ریشه، CRL یا OCSP برای این بررسی غیرفعال است، زیرا
چنین دریافت‌هایی از سیاست سوکت aria2 عبور نمی‌کنند. نبودن اطلاعات لازم در
حافظهٔ نهان باعث شکست بررسی می‌شود. این سیاست
<span dir="ltr"><code>--check-certificate=false</code></span> را فعال نمی‌کند،
ریشهٔ مورد اعتماد اضافه نمی‌کند و مخزن گواهی صاحب سیستم را تغییر نمی‌دهد.
بخش WinTLS نسخهٔ اصلیِ تثبیت‌شده، فایل مجموعهٔ CA سفارشی را پشتیبانی نمی‌کند.
رفتار WinTLS بدون سیاست اتصال به رابط، همان رفتار نسخهٔ اصلی باقی می‌ماند.

## تأیید قابلیت‌ها

خروجی <span dir="ltr"><code>--version</code></span> فایل اجرایی دقیقاً این سطر
را در بر دارد:

<div dir="ltr" align="left">

```text
Baran route protocol: BARAN-ARIA2-IPV4-V1
```

</div>

پاسخ <span dir="ltr"><code>aria2.getVersion</code></span> این فیلدهای اضافه را
نیز برمی‌گرداند:

<div dir="ltr" align="left">

```json
{
  "baranRouteProtocol": "BARAN-ARIA2-IPV4-V1",
  "baranRoutePolicyActive": true,
  "baranRouteCount": 2
}
```

</div>

وقتی سیاست فعال نیست، مقدار بولی <span dir="ltr"><code>false</code></span>
و تعداد مسیرها صفر است. برنامه علاوه بر هویت تثبیت‌شدهٔ فایل ساخته‌شده، نوع
واقعی مقادیر JSON، فعال‌بودن سیاست و برابر بودن دقیق تعداد مسیرها با درخواست
خودش را بررسی می‌کند. وجود یک رشتهٔ نشانگر به‌تنهایی برای پذیرفتن فایل اجرایی
کافی نیست.

## آزمون‌ها و محدودیت‌ها

فایل <span dir="ltr"><code>route-config-test.cc</code></span> با هدر
<span dir="ltr"><code>BaranRouteConfig.h</code></span> از سورس اصلیِ وصله‌شده
کامپایل می‌شود. ۴۴ بررسی آن، هویت‌های معتبر با قالب معیار، محدودیت تعداد سطر،
حجم و تعداد مسیر، مقادیر تکراری، ASCII نامعتبر، بازه‌های نامعتبر مبدأ و DNS و
مقادیر مرزی شاخص رابط را پوشش می‌دهند.

فایل <span dir="ltr"><code>route-socket-probe.cc</code></span> **همان**
<span dir="ltr"><code>BaranRoute.cc</code></span> را با وابستگی مستقل برای
گزارش استثنا کامپایل می‌کند؛ رفتار مسیریابی تغییر نمی‌کند. در ویندوز و با
سیاست فعال، این آزمون چرخش واقعی سوکت‌های TCP، نشانی مبدأ و
<span dir="ltr"><code>IP_UNICAST_IF</code></span> را در Winsock می‌خواند،
اتصال UDP و شنونده به مسیر نخست را بررسی می‌کند، جدابودن نقش صریح RPC را
می‌آزماید و سپس عمداً توقف دائمی انتقال بر اثر خطای سیاست را فعال می‌کند.
این آزمون ارتباط خروجی برقرار نمی‌کند و تنظیم آداپتور، مسیر، DNS یا دیوارهٔ
آتش را تغییر نمی‌دهد.

آزمون <span dir="ltr"><code>tests/aria2-route.integration.mjs</code></span>
مرحلهٔ مستقل تأیید ترافیک موتور واقعی را اجرا می‌کند: ترافیک محلی DNS، ردیاب
و همتا روی نشانی انتخاب‌شده، دریافت بایت‌های واقعی تورنت و حالت‌های رد درخواست.
آزمون سیاست برنامهٔ بومی نیز عمر فرایند والد و فرزند و بررسی هویت در زمان
اجرا را پوشش می‌دهد. پیش از فعال‌سازی در برنامه، باید خروجی آزمون‌ها، هش
فایل‌های ساخته‌شده و نتیجهٔ CI ثبت شوند.

دو اتصال فیزیکی بالادستی مجزا، همتاها و DHT عمومی، ناپدیدشدن رابط زیر بار و
رفتار نسخهٔ نصب‌شده همچنان به محیط متناظر خودشان نیاز دارند. UDP، DHT و
شنونده‌ها عمداً از نخستین مسیر استفاده می‌کنند؛ این روش پهنای باند DHT را
تجمیع نمی‌کند. ارتباط‌های TCP در یک نشست تورنت بین مسیرهای انتخاب‌شده پخش
می‌شوند. افزایش سرعت به وجود مسیرهای مستقل قابل استفاده و ظرفیت همتاها
وابسته است و زمان‌بند یا آزمون محلی آن را تضمین نمی‌کند.

## مستندات اصلی API و سورس

- [سورس aria2 با کامیت تثبیت‌شده](https://github.com/aria2/aria2/tree/02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a)
- [گزینه‌های سوکت IPv4 در ویندوز](https://learn.microsoft.com/en-us/windows/win32/winsock/ipproto-ip-socket-options)
- [تابع تنظیم سوکت c-ares پیش از برقراری ارتباط](https://c-ares.org/docs/ares_set_socket_configure_callback.html)
- [ترتیب اجرای تابع ایجاد سوکت در c-ares](https://c-ares.org/docs/ares_set_socket_callback.html)
- [دریافت زنجیرهٔ گواهی و پرچم‌های استفادهٔ انحصاری از حافظهٔ نهان در ویندوز](https://learn.microsoft.com/en-us/windows/win32/api/wincrypt/nf-wincrypt-certgetcertificatechain)
- [رفتار اعتبارنامه‌های Schannel در ویندوز](https://learn.microsoft.com/en-us/windows/win32/api/schannel/ns-schannel-schannel_cred)

</div>
