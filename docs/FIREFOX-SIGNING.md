# Firefox installation and Mozilla signing

## Signed 1.0.5 for Baran 2.2.1–2.2.3

On 2026-12-10 the project owner supplied Mozilla’s signed extension `1.0.5`. Baran `2.2.1` through `2.2.3` bundle the original 53,444-byte [`Baran-Firefox-Extension-1.0.5-signed.xpi`](../browser-extension/signed/Baran-Firefox-Extension-1.0.5-signed.xpi). Its SHA-256 is `4269e78adced6427ed478064c8ac1789fbe1ad195da8971852768c8295606e61`. It requires Firefox `142.0` or later. In Baran, open Settings → Browser integration → Install & connect Firefox, approve the Firefox installation prompt, then use Check connection in the extension.

The returned package matches the submitted source at `a4e1d55`. All six source assets match byte for byte and the manifest matches semantically, giving seven checked files. The verifier checked complete SHA-256 JAR coverage and the detached PKCS7 signature against Mozilla’s pinned production add-on root for `baran-download-manager@mehdiporbaba`. The authenticated JAR also covers the COSE bytes. Independent COSE verification remains a separate check; Firefox installation acceptance is recorded below. The [machine-readable record](../browser-extension/signed/release.json) contains the package and certificate digests.

Version `1.0.5` uses the signed-in tab to request supported same-origin WordPress and cPanel exports. With capture enabled, it sends file contents to the local desktop app in bounded chunks and keeps the login cookies in Firefox. Keep the tab open during transfer. Read the [privacy notice](../browser-extension/PRIVACY.md) for scope. [Windows CI](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500183176) and the [Firefox 161 test](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500182893) passed before signing. These tests use isolated local fixtures and a temporary extension. They do not establish live-account behavior; the separate signed-installation check below verifies Firefox acceptance of the returned package.

At `d56ec8e8feade67f7b814393a5b3bc404afb73f5`, [Firefox acceptance CI](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48534169212) permanently installed the unchanged Mozilla-signed extension `1.0.5` in Firefox `161.0` on Linux with signature enforcement enabled. Firefox reported the extension active, with `signedState: 2`, `location: app-profile` and `temporaryInstall: false`. Unsigned and tampered packages were rejected. The original-response transfer job also passed in the same run using isolated fixtures. This verifies installation in that environment. The owner subsequently confirmed that a fresh WordPress download click succeeds in the installed Baran `2.2.1` package. On 2026-12-11 the owner also confirmed the separately reported CDN failure was resolved by correcting the proxy route. Production cPanel acceptance and other account/profile scenarios remain separate checks.

<div dir="rtl" lang="fa" align="right">
<h2>افزونهٔ امضاشدهٔ ۱٫۰٫۵ برای باران ۲٫۲٫۱ تا ۲٫۲٫۳</h2>
<p>مالک پروژه در ۱۰ دسامبر ۲۰۲۶ افزونهٔ نسخهٔ ۱٫۰٫۵ با امضای موزیلا را تحویل داد. باران ۲٫۲٫۱ تا ۲٫۲٫۳ همان فایل ۵۳٬۴۴۴ بایتی را بدون تغییر با نام <a href="../browser-extension/signed/Baran-Firefox-Extension-1.0.5-signed.xpi"><span dir="ltr">Baran-Firefox-Extension-1.0.5-signed.xpi</span></a> همراه دارد. هش <span dir="ltr">SHA-256</span> آن برابر با <span dir="ltr">4269e78adced6427ed478064c8ac1789fbe1ad195da8971852768c8295606e61</span> است. افزونه به فایرفاکس ۱۴۲ یا جدیدتر نیاز دارد. در تنظیمات باران بخش «اتصال مرورگرها» را باز کنید و «نصب و اتصال Firefox» را بزنید. درخواست نصب فایرفاکس را تأیید کنید و سپس در افزونه «بررسی اتصال» را انتخاب کنید.</p>
<p>بستهٔ برگشتی با کد ارسال‌شده در <span dir="ltr">a4e1d55</span> مطابقت دارد. شش فایل منبع بایت‌به‌بایت یکسان‌اند و محتوای مانیفست پس از خواندن با نسخهٔ ارسالی برابر است؛ در مجموع هفت فایل بررسی شدند. ابزار بررسی، پوشش کامل هش‌های <span dir="ltr">SHA-256</span> در مانیفست <span dir="ltr">JAR</span> و امضای جداشدهٔ <span dir="ltr">PKCS7</span> را با گواهی ریشهٔ رسمی افزونه‌های موزیلا برای شناسهٔ <span dir="ltr">baran-download-manager@mehdiporbaba</span> تأیید کرد. امضای معتبر JAR، بایت‌های COSE را نیز پوشش می‌دهد. بررسی مستقل امضای COSE جداگانه باقی می‌ماند؛ نتیجهٔ پذیرش نصب در فایرفاکس در ادامه ثبت شده است. <a href="../browser-extension/signed/release.json">گزارش قابل‌خواندن برای ماشین</a> هش بسته و گواهی‌ها را ثبت کرده است.</p>
<p>نسخهٔ ۱٫۰٫۵ خروجی‌های پشتیبانی‌شدهٔ وردپرس و سی‌پنل را از همان مبدأ در تب واردشده به حساب درخواست می‌کند. با فعال بودن دریافت دانلود، محتوای فایل در قطعه‌های محدود به برنامهٔ محلی فرستاده می‌شود و کوکی‌های ورود در فایرفاکس می‌مانند. تا پایان انتقال، تب را باز نگه دارید. دامنهٔ پشتیبانی در <a href="../browser-extension/PRIVACY.md">توضیحات حریم خصوصی</a> آمده است. <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500183176">آزمون ویندوز</a> و <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48500182893">آزمون فایرفاکس ۱۶۱</a> پیش از امضا موفق بودند. این آزمون‌ها از نمونه‌های محلی جداگانه و افزونهٔ موقت استفاده می‌کنند و عملکرد با حساب واقعی را اثبات نمی‌کنند؛ آزمون جداگانهٔ نصب امضاشده در ادامه، پذیرش بستهٔ برگشتی در فایرفاکس را بررسی کرده است.</p>
<p>در نسخهٔ کد <span dir="ltr"><code>d56ec8e8feade67f7b814393a5b3bc404afb73f5</code></span>، <a href="https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48534169212">آزمون پذیرش فایرفاکس</a> افزونهٔ بدون تغییر <span dir="ltr"><code>1.0.5</code></span> با امضای موزیلا را به‌صورت دائمی در فایرفاکس <span dir="ltr"><code>161.0</code></span> روی لینوکس نصب کرد؛ الزام بررسی امضا فعال بود. فایرفاکس افزونه را فعال گزارش کرد و مقادیر <span dir="ltr"><code>signedState: 2</code></span>، <span dir="ltr"><code>location: app-profile</code></span> و <span dir="ltr"><code>temporaryInstall: false</code></span> ثبت شدند. بسته‌های بدون امضا و دست‌کاری‌شده رد شدند. آزمون انتقال پاسخ اصلی نیز در همان اجرا با نمونه‌های جداگانه موفق بود. این نتیجه، پذیرش نصب در همان محیط را تأیید می‌کند. مالک سپس تأیید کرد که دانلود وردپرس با کلیک تازه در بستهٔ نصب‌شدهٔ باران <span dir="ltr"><code>2.2.1</code></span> موفق است. همچنین در ۱۱ دسامبر ۲۰۲۶ تأیید کرد که خطای جداگانهٔ دانلود CDN با اصلاح مسیر پراکسی برطرف شده است. پذیرش سی‌پنل واقعی و سایر حالت‌های حساب کاربری و پروفایل مرورگر همچنان به بررسی جداگانه نیاز دارند.</p>
</div>

## Reproducing source and verification

Developers can reproduce the submitted source ZIP from the matching checkout using Node.js 24 and Python 3. This ZIP remains an unsigned source artifact for review. Users install the signed XPI above.

```sh
python3 scripts/package-firefox-submission.py
npx --yes web-ext@10.5.0 lint --source-dir dist/firefox-submission --warnings-as-errors
```

The output is `dist/Baran-Firefox-Extension-1.0.5-for-Mozilla.zip`. Native CI preserves the same source ZIP as `baran-firefox-1.0.5-unsigned-submission`. It does not submit the package. Verify the signed package against that source with OpenSSL 3 installed.

```sh
node scripts/prepare-firefox.cjs
python3 scripts/verify-firefox-signed.py browser-extension/signed/Baran-Firefox-Extension-1.0.5-signed.xpi --source-dir dist/firefox-submission --version 1.0.5
```

Keep the signed package intact. A later source change requires a new extension version and its corresponding Mozilla-signed XPI. Match the filename and digest in native installation, packaging and CI before publication.

<div dir="rtl" lang="fa" align="right">
<h2>بازسازی سورس و بررسی امضا</h2>
<p>توسعه‌دهندگان می‌توانند با <span dir="ltr">Node.js 24</span> و پایتون ۳، فایل زیپ سورس ارسال‌شده را از همان نسخهٔ کد بازسازی کنند. این زیپ، خروجی بدون امضای کد برای بازبینی است. کاربران فایل XPI امضاشدهٔ بالا را نصب می‌کنند.</p>
<p>دو دستور اول، فایل <span dir="ltr">dist/Baran-Firefox-Extension-1.0.5-for-Mozilla.zip</span> را تولید و بررسی می‌کنند. فرایند ساخت بومی، همین زیپ سورس را با نام <span dir="ltr">baran-firefox-1.0.5-unsigned-submission</span> نگه می‌دارد. بسته برای موزیلا ارسال نمی‌شود. پس از نصب <span dir="ltr">OpenSSL 3</span>، با دو دستور بعدی فایل امضاشده را با این سورس تطبیق دهید.</p>
<p>فایل امضاشده را دست‌نخورده نگه دارید. تغییر بعدی کد به شماره نسخهٔ جدید افزونه و فایل XPI با امضای موزیلای همان نسخه نیاز دارد. پیش از انتشار، نام فایل و هش آن را در نصب افزونه، بسته‌بندی و فرایند ساخت هماهنگ کنید.</p>
</div>

## Signed 1.0.4 for Baran 2.2.0

On 2026-12-10 the project owner supplied the Mozilla-signed extension for Firefox 142.0 or later. Baran bundles the original 49,214 bytes at [`Baran-Firefox-Extension-1.0.4-signed.xpi`](../browser-extension/signed/Baran-Firefox-Extension-1.0.4-signed.xpi). Its SHA-256 is `f1062537f68065a2eb66843b0b773c219941af7dba38a047fbba547630dd2877`. Version 1.0.4 adds browser capture rules, explicit review of session data for one link and selection of visible media.

The verifier checked the PKCS#7 signature against Mozilla’s production add-on root and the extension ID `baran-download-manager@mehdiporbaba`. It checked the SHA-256 digests in the JAR manifest, including the COSE files. All six source assets matched byte for byte and the parsed manifest matched the submitted JSON. Independent COSE verification and installation and capture tests in a live Firefox profile remain outstanding.

<div dir="rtl" lang="fa" align="right">
<h2>افزونهٔ امضاشدهٔ ۱٫۰٫۴ برای باران ۲٫۲٫۰</h2>
<p>مالک پروژه در ۱۰ دسامبر ۲۰۲۶ افزونهٔ دارای امضای موزیلا را برای فایرفاکس ۱۴۲ یا جدیدتر تحویل داد. باران همان فایل ۴۹٬۲۱۴ بایتی را بدون تغییر با نام <a href="../browser-extension/signed/Baran-Firefox-Extension-1.0.4-signed.xpi"><span dir="ltr">Baran-Firefox-Extension-1.0.4-signed.xpi</span></a> در بسته قرار می‌دهد. مقدار <span dir="ltr">SHA-256</span> فایل برابر است با <span dir="ltr">f1062537f68065a2eb66843b0b773c219941af7dba38a047fbba547630dd2877</span>. نسخهٔ ۱٫۰٫۴ امکان تنظیم قواعد دریافت دانلود از مرورگر، بررسی و تأیید اطلاعات نشست برای یک لینک و انتخاب رسانه‌های قابل مشاهده را اضافه می‌کند.</p>
<p>ابزار بررسی، امضای <span dir="ltr">PKCS#7</span> را با گواهی ریشهٔ رسمی افزونه‌های موزیلا و شناسهٔ افزونهٔ <span dir="ltr">baran-download-manager@mehdiporbaba</span> تأیید کرد. هش‌های <span dir="ltr">SHA-256</span> در مانیفست <span dir="ltr">JAR</span>، از جمله هش فایل‌های <span dir="ltr">COSE</span>، بررسی شدند. هر شش فایل با سورس ارسالی بایت به بایت یکسان بودند و محتوای مانیفست پس از خواندن <span dir="ltr">JSON</span> با نسخهٔ ارسالی تطابق داشت. بررسی مستقل امضای <span dir="ltr">COSE</span> و آزمون نصب و دریافت دانلود در پروفایل واقعی فایرفاکس هنوز انجام نشده‌اند.</p>
</div>

## Historical signed 1.0.3

The owner provided Mozilla's returned 1.0.3 package on 2026-11-17. Preserved file: browser-extension/signed/Baran-Firefox-Extension-1.0.3-signed.xpi, 38,615 bytes, SHA-256 4e237fb53fea0f73e5876827885e53d46cc91a39fe1f2d52c1ceff2df4b2ac6f. JavaScript/HTML/icon bytes match the prepared source, and manifest JSON matches semantically. SHA-256 JAR manifest hashes cover the archive payload; detached PKCS7 verifies against mozilla.sf. The signer is the fixed Baran extension ID with Mozilla production issuer. This is not independent Firefox trust-store acceptance or proof of live ZIP capture. Version-management context: [Mozilla 6723664](https://addons.mozilla.org/en-US/developers/addon/9981089fe8f345dfab31/versions/6723664). Baran 2.1.4 bundled 1.0.3. Older signed packages remain intact. Never edit signed bytes.

<div dir="rtl" lang="fa" align="right"><h2>نسخهٔ امضاشدهٔ ۱٫۰٫۳؛ دریافت و بررسی شد</h2><p>مالک در ۲۰۲۶/۱۱/۱۷ فایل ۱٫۰٫۳ برگشتی موزیلا را ارائه کرد. فایل حفظ‌شده: <span dir="ltr">browser-extension/signed/Baran-Firefox-Extension-1.0.3-signed.xpi</span>، حجم ۳۸٬۶۱۵ بایت و SHA-256 برابر <span dir="ltr">4e237fb53fea0f73e5876827885e53d46cc91a39fe1f2d52c1ceff2df4b2ac6f</span>. بایت جاوااسکریپت/HTML/آیکون با سورس آماده برابر و JSON مانیفست از نظر محتوا یکسان است. هش SHA-256 مانیفست JAR محتوای آرشیو را پوشش می‌دهد و PKCS7 جداشده نسبت به mozilla.sf تأیید شد. امضاکننده، شناسهٔ ثابت باران با صادرکنندهٔ production موزیلا است. این، پذیرش مستقل مخزن اعتماد فایرفاکس یا اثبات دریافت زندهٔ ZIP نیست. زمینهٔ مدیریت نسخه: <a href="https://addons.mozilla.org/en-US/developers/addon/9981089fe8f345dfab31/versions/6723664">موزیلا 6723664</a>. باران ۲٫۱٫۴ افزونهٔ ۱٫۰٫۳ را به همراه داشت. بسته‌های امضاشدهٔ قبلی دست‌نخورده‌اند. بایت امضاشده را ویرایش نکنید.</p></div>

## Historical signed 1.0.2

Mozilla approved **1.0.2** on **2026-11-16**, version ID **6715167**, file ID **5259252**, with **0 errors and 0 warnings**. The returned signed package is preserved at `browser-extension/signed/Baran-Firefox-Extension-1.0.2-signed.xpi` (38,311 bytes), SHA-256 `884b395779a9af2a90b12eb2ce81b54c275c45c664c4d5be7af18359bb897120`. JavaScript/HTML/icon bytes exactly match the prepared source; manifest JSON is semantically identical. Signature containers are present. Native builds at that time bundled this pinned file. The existing beta.2 desktop and `firefox-v1.0.1` release remain unchanged; a 1.0.2 GitHub release and installed-browser acceptance are not implied. [Mozilla approval record](https://addons.mozilla.org/en-US/developers/addon/9981089fe8f345dfab31/versions/6715167).

<div dir="rtl" lang="fa" align="right">
<p>موزیلا نسخهٔ <span dir="ltr">1.0.2</span> را در ۲۰۲۶/۱۱/۱۶ با شناسهٔ نسخهٔ <span dir="ltr">6715167</span> و شناسهٔ فایل <span dir="ltr">5259252</span> و <strong>صفر خطا و صفر هشدار</strong> تأیید کرد. بستهٔ امضاشدهٔ دریافت‌شده در <span dir="ltr">browser-extension/signed/Baran-Firefox-Extension-1.0.2-signed.xpi</span> با حجم ۳۸٬۳۱۱ بایت نگه‌داری می‌شود؛ هش <span dir="ltr">SHA-256: 884b395779a9af2a90b12eb2ce81b54c275c45c664c4d5be7af18359bb897120</span> است. بایت‌های کد جاوااسکریپت، HTML و آیکون دقیقاً با سورس آماده برابرند و JSON مانیفست از نظر محتوا یکسان است. فایل‌های امضا وجود دارند. در آن زمان، نسخه‌های بومی برنامه همین فایل را با هش ثابت در بسته می‌گذاشتند. نسخهٔ دسکتاپ beta.2 و انتشار <span dir="ltr">firefox-v1.0.1</span> موجود تغییر نکرده‌اند؛ این بررسی به معنای انتشار گیت‌هاب نسخهٔ ۱.۰.۲ یا پذیرش عملی در مرورگر نصب‌شده نیست. <a href="https://addons.mozilla.org/en-US/developers/addon/9981089fe8f345dfab31/versions/6715167">سابقهٔ تأیید موزیلا</a>.</p>
</div>

## Previous published package

Mozilla approved **1.0.1** on **2026-11-15**, version ID 6711549/file ID 5255635. The exact signed file is preserved at `browser-extension/signed/Baran-Firefox-Extension-1.0.1-signed.xpi`; SHA-256: `908de928372ff98ca24f021907b175ceeb686e269db2b605b793d8676dbbc0c8`. This is unlisted/self-distributed, not a public AMO listing. `Publish Mozilla-signed Firefox installer` publishes that pinned file on GitHub `firefox-v1.0.1`. Ordinary Firefox end-to-end installation/handoff acceptance remains; Mozilla approval is not a tested native-host flow.

An unsigned XPI is a development artifact. It cannot be installed permanently in ordinary Firefox Release/Beta. Renaming a ZIP, registering the native host, creating our own certificate, or changing `xpinstall.signatures.required` in Firefox Release does not solve this.

Mozilla's advanced instructions apply to ESR, Developer Edition, Nightly and unbranded builds. They are not the onboarding path for ordinary Baran users. No browser signature protection is changed by Baran.

## Fastest normal-user path: signed, self-distributed XPI

1. Sign in as the project owner at <https://addons.mozilla.org/developers/addon/submit/distribution>. Complete the developer agreement yourself if prompted.
2. Select **On your own** (unlisted/self-distributed). A public store listing is not required for Mozilla signing.
3. Run `python3 scripts/package-firefox-submission.py`. The resulting ZIP contains `manifest.json` at its root, readable JavaScript and no Windows executable.
4. Upload it, select Windows compatibility, supply the privacy notice from `browser-extension/PRIVACY.md`, and submit. Review notes: native host `com.baran.downloadmanager`; fixed extension ID `baran-download-manager@mehdiporbaba`; the desktop app's Settings → Browser integration → Firefox → Connect browser registers the host. Without the desktop app, the extension displays a connection error and resumes a paused browser download.
5. Wait for Mozilla's result and download the **signed** XPI. Only that returned file is a normal-user installer. Test in Firefox Release with signature protection enabled, then publish the signed file and its SHA-256 on GitHub. Do not label the current unsigned file as an ordinary installer.
6. Users install the signed XPI through Firefox's file installer or open its download, accept Firefox's permission prompt, then connect the native host inside Baran. Updates for an unlisted extension need a new signed package; automatic update hosting is not yet configured.

For a public AMO listing select **On this site** instead and provide a complete listing. Do not invent an AMO install URL before approval.

## Repeatable signing

After the owner accepts Mozilla's developer agreement, create owner API credentials at <https://addons.mozilla.org/developers/addon/api/key/>. Put the issuer and secret into GitHub **Actions secrets** named `AMO_JWT_ISSUER` and `AMO_JWT_SECRET`; do not paste them into chat, source code, issues or build arguments. Run **Sign Firefox extension with Mozilla**. The workflow uses official `web-ext sign --channel unlisted`, downloads the returned signed XPI and stores it as an artifact. It fails if credentials are missing, review has not returned a signed package, or a signature container is absent. Container presence is a packaging check, not a substitute for acceptance testing by Firefox.

The extension source and last verified signed package are both at 1.0.5. The permanent-installation CI result above confirms Firefox signature acceptance for that unchanged package. After submission, use Mozilla's version management and increment both manifests for subsequent code changes. Do not resubmit changed bytes under the same version.

Official references:
- <https://support.mozilla.org/en-US/kb/add-on-signing-in-firefox>
- <https://extensionworkshop.com/documentation/publish/signing-and-distribution-overview/>
- <https://extensionworkshop.com/documentation/publish/submitting-an-add-on/>

## Reproduce the 1.0.4 verification

Run from a checkout of `v2.2.0` with Node.js, Python 3 and OpenSSL 3 installed. Keep the signed XPI intact. The publisher requires the signed file, version, source, and native hash to match.

```sh
node scripts/prepare-firefox.cjs
python3 scripts/verify-firefox-signed.py browser-extension/signed/Baran-Firefox-Extension-1.0.4-signed.xpi --source-dir dist/firefox-submission --version 1.0.4
```
