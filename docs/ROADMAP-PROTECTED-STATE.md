# Protected request state / محافظت از داده‌های درخواست

New native state, inbox and HTTP sidecars protect request URLs (including signed URLs), headers, mirror URLs, GitHub token and selected credential-related fields using Windows DPAPI for the current user. No new runtime or network service is required. Existing plain JSON records are accepted and migrated when saved. Non-request metadata remains readable. Decryption failures stop loading protected records rather than silently discarding them.

**Compatibility:** the original before-native backup and any previous backup generations are preserved; they may still contain plaintext credentials. This is not a secure-erasure operation or complete log audit. Protected records are not readable by 2.1.4 or another Windows account. Do not downgrade against a migrated live profile; restore an appropriate pre-migration backup instead and preserve partial files. Back up the profile before installed acceptance. Other files (including externally supplied cookie files, torrent metadata and previous logs) are outside this change.

## فارسی

نسخهٔ جدید فایل‌های وضعیت، صندوق لینک و اطلاعات ادامهٔ HTTP را با DPAPI ویندوز برای همان حساب کاربری محافظت می‌کند. نشانی، هدر، آینه‌ها و توکن گیت‌هاب دیگر در رکورد جدید به شکل خوانا نوشته نمی‌شوند. اطلاعات غیرمحرمانهٔ پیشرفت همچنان قابل مشاهده است. داده‌های قدیمی هنگام ذخیره مهاجرت می‌کنند.

**محدودیت:** نسخه‌های پشتیبان قبلی حذف یا پاک‌سازی امن نمی‌شوند و ممکن است اطلاعات خوانا داشته باشند. فایل کوکی بیرونی، متادیتای تورنت و لاگ‌های قبلی مشمول این تغییر نیستند. نسخهٔ ۲.۱.۴ دادهٔ مهاجرت‌یافته را نمی‌خواند؛ برای برگشت از پشتیبان پیش از مهاجرت استفاده شود. تست نصب‌شده و بررسی کامل لاگ‌ها هنوز لازم است.
