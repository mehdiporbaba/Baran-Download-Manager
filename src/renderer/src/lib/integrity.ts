import type { DownloadTask } from '@shared/types'

export function integrityNotices(task: DownloadTask, lang: string): string[] {
  const fa = lang === 'fa'
  const result: string[] = []
  if (task.status === 'completed' && task.sizeVerified === false) result.push(fa ? 'حجم منبع تأیید نشد' : 'Source size unconfirmed')
  if (task.sourceChecksumVerified === true) result.push(fa ? 'SHA-256 اعلام‌شده سرور مطابق است' : 'Server SHA-256 matched')
  if (task.sourceChecksumVerified === false) result.push(fa ? 'SHA-256 سرور مطابقت ندارد' : 'Server SHA-256 mismatch')
  if (task.webMarkStatus === 'unavailable') result.push(fa ? 'ثبت نشان منشأ اینترنت ممکن نبود' : 'Internet provenance mark unavailable')
  const labels: Record<string, [string,string]> = {
    verified: ['سلامت ساختار آرشیو بررسی شد', 'Archive tested'],
    group_verified: ['مجموعهٔ آرشیو چندپارته بررسی شد', 'Multipart archive set tested'],
    group_damaged: ['مجموعهٔ آرشیو معیوب؛ فایل‌ها حفظ شدند', 'Damaged multipart set; files kept'],
    damaged: ['آرشیو معیوب؛ فایل موقت حفظ شد', 'Damaged archive; partial kept'],
    unverified_missing_tool: ['آرشیو بررسی نشد؛ 7-Zip نصب نیست', 'Archive unchecked: 7-Zip missing'],
    unverified_multipart: ['آرشیو چندپارته؛ بررسی مجموعه باقی است', 'Multipart archive: set unchecked'],
    unverified_password: ['آرشیو رمزدار؛ بررسی نشده', 'Password required: unchecked'],
    unverified_limit: ['آرشیو بزرگ‌تر از سقف بررسی', 'Archive above test size limit'],
    unverified_disabled: ['بررسی آرشیو غیرفعال است', 'Archive testing disabled'],
    unverified_tool_error: ['آزمون آرشیو نتیجه قطعی نداشت', 'Archive test inconclusive']
  }
  const label = task.archiveVerification && labels[task.archiveVerification]
  if (label) result.push(label[fa ? 0 : 1])
  return result
}
