# Firefox installation: actual Mozilla signing

## Unsigned 1.0.5 candidate for Baran 2.2.1

The Windows test builds still carry the verified 1.0.4 XPI. Version 1.0.5 adds the `webRequestFilterResponse` permission for supported WordPress and cPanel attachments. When automatic capture is enabled, Firefox sends the original response in chunks to the local desktop app. Review [the privacy notice](../browser-extension/PRIVACY.md) before submitting.

Run these commands from the candidate checkout with Node.js 24 and Python 3. They prepare and lint the unsigned ZIP locally. They do not submit it.

```sh
python3 scripts/package-firefox-submission.py
npx --yes web-ext@10.5.0 lint --source-dir dist/firefox-submission --warnings-as-errors
```

The submission file is `dist/Baran-Firefox-Extension-1.0.5-for-Mozilla.zip`. The native CI artifact `baran-firefox-1.0.5-unsigned-submission` contains this same ZIP. Extract the outer CI archive first. Submit the inner ZIP as a new self-distributed version of the existing Baran add-on. Keep the submitted source commit for verification.

After Mozilla returns an XPI, run this check from that same commit with OpenSSL 3 installed. Replace `returned.xpi` with the actual path.

```sh
node scripts/prepare-firefox.cjs
python3 scripts/verify-firefox-signed.py returned.xpi --source-dir dist/firefox-submission --version 1.0.5
```

Keep the returned XPI intact. Public release requires the verified signed package, matching native and CI package pins, and an explicit release request on main. Update the candidate documentation when those pins change.

<div dir="rtl" lang="fa" align="right">
<h2>نسخهٔ آزمایشی ۱٫۰٫۵ بدون امضا برای باران ۲٫۲٫۱</h2>
<p>بسته‌های آزمایشی ویندوز همچنان فایل تأییدشدهٔ نسخهٔ ۱٫۰٫۴ را به همراه دارند. نسخهٔ ۱٫۰٫۵ مجوز <span dir="ltr">webRequestFilterResponse</span> را برای فایل‌های پیوست پشتیبانی‌شدهٔ وردپرس و سی‌پنل اضافه می‌کند. اگر دریافت خودکار دانلودها فعال باشد، فایرفاکس پاسخ اصلی سایت را به‌تدریج به برنامهٔ محلی می‌فرستد. پیش از ارسال، <a href="../browser-extension/PRIVACY.md">توضیحات حریم خصوصی</a> را بخوانید.</p>
<p>دو دستور اول را با <span dir="ltr">Node.js 24</span> و پایتون ۳ از ریشهٔ همین نسخهٔ مخزن اجرا کنید. این کار زیپ بدون امضا را روی رایانهٔ خودتان می‌سازد و بررسی می‌کند. چیزی برای موزیلا ارسال نمی‌شود. فایل آمادهٔ ارسال <span dir="ltr">dist/Baran-Firefox-Extension-1.0.5-for-Mozilla.zip</span> است. اگر از خروجی <span dir="ltr">baran-firefox-1.0.5-unsigned-submission</span> در گیت‌هاب استفاده می‌کنید، ابتدا بایگانی بیرونی را استخراج کنید. زیپ داخل آن را به‌عنوان نسخهٔ جدید همان افزونهٔ باران برای توزیع مستقل به موزیلا بدهید. شناسهٔ کامیت کد ارسالی را برای بررسی امضا نگه دارید.</p>
<p>پس از دریافت فایل امضاشده از موزیلا، دو دستور بعدی را با <span dir="ltr">OpenSSL 3</span> در همان کامیت اجرا کنید و مسیر واقعی فایل را به‌جای <span dir="ltr">returned.xpi</span> قرار دهید. فایل برگشتی را تغییر ندهید. انتشار عمومی به بستهٔ امضاشده و تأییدشده، تطابق نام و هش بسته در برنامه و فرایند ساخت و درخواست صریح انتشار در شاخهٔ اصلی نیاز دارد. هنگام به‌روزرسانی نام و هش بسته، مستندات نسخهٔ آزمایشی را هم به‌روز کنید.</p>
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

The extension source is at 1.0.5 and the last verified signed package is 1.0.4. After submission, use Mozilla's version management and increment both manifests for subsequent code changes. Do not resubmit changed bytes under the same version.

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
