import { useId, useState } from 'react'
import { AlertCircle, FileDown, Loader2 } from 'lucide-react'
import type { DownloadTask, Language } from '@shared/types'
import { useApp } from '../state'

const labels = {
  en: {
    export: 'Export diagnostics', saving: 'Saving report…',
    saved: 'Diagnostic report saved.', error: 'Download error',
    unavailable: 'The download engine did not provide a detailed reason for this failure.',
    hint: 'Saves a local report with server names and download events. Cookies, complete links and personal folder paths are omitted. Nothing is sent automatically.',
    taskHint: 'Saves a local report containing only this download’s events and server names. Cookies, complete links and personal folder paths are omitted. Nothing is sent automatically.'
  },
  fa: {
    export: 'ذخیرهٔ گزارش عیب‌یابی', saving: 'در حال ذخیرهٔ گزارش…',
    saved: 'گزارش عیب‌یابی ذخیره شد.', error: 'خطای دانلود',
    unavailable: 'موتور دانلود علت دقیق این خطا را اعلام نکرده است.',
    hint: 'گزارش شامل نام سرورها و رویدادهای دانلود، روی رایانه ذخیره می‌شود. کوکی‌ها، لینک کامل و مسیر پوشه‌های شخصی در آن قرار نمی‌گیرند. هیچ فایلی خودکار ارسال نمی‌شود.',
    taskHint: 'گزارش فقط شامل رویدادها و نام سرورهای همین دانلود است و روی رایانه ذخیره می‌شود. کوکی‌ها، لینک کامل و مسیر پوشه‌های شخصی در آن قرار نمی‌گیرند. هیچ فایلی خودکار ارسال نمی‌شود.'
  }
}

export function taskFailureReason(task: DownloadTask, lang: Language): string {
  const reason = task.error?.trim()
  return reason && !/^(?:0|failed|error)$/i.test(reason) ? reason : labels[lang === 'fa' ? 'fa' : 'en'].unavailable
}

export function DiagnosticsExport({ taskId, showHint = true }: { taskId?: string; showHint?: boolean }): React.JSX.Element | null {
  const { lang, pushToast } = useApp()
  const text = labels[lang === 'fa' ? 'fa' : 'en']
  const [busy, setBusy] = useState(false)
  const [feedback, setFeedback] = useState<{ level: 'success' | 'error'; message: string } | null>(null)
  const hintId = useId()
  const exportReport = window.pulse.exportDiagnostics
  if (!exportReport) return null
  const save = async (): Promise<void> => {
    if (busy) return
    setBusy(true)
    setFeedback(null)
    try {
      const report = await exportReport(taskId)
      if (report?.path) {
        setFeedback({ level: 'success', message: text.saved })
        pushToast('success', text.saved)
      }
    } catch (error) {
      const message = error instanceof Error ? error.message : String(error)
      setFeedback({ level: 'error', message })
      pushToast('error', message)
    } finally { setBusy(false) }
  }
  return <div className="space-y-2">
    <button type="button" className="btn btn-ghost" disabled={busy} aria-busy={busy} aria-describedby={showHint ? hintId : undefined} onClick={() => void save()}>
      {busy ? <Loader2 size={14} className="animate-spin" aria-hidden="true"/> : <FileDown size={14} aria-hidden="true"/>}
      {busy ? text.saving : text.export}
    </button>
    {feedback && <p role={feedback.level === 'error' ? 'alert' : 'status'} className={`break-words text-xs leading-relaxed ${feedback.level === 'error' ? 'text-bad' : 'text-ok'}`} dir="auto">{feedback.message}</p>}
    {showHint && <p id={hintId} className="text-[11px] leading-relaxed text-muted">{taskId ? text.taskHint : text.hint}</p>}
  </div>
}

export function TaskErrorNotice({ task }: { task: DownloadTask }): React.JSX.Element | null {
  const { lang } = useApp()
  if (task.status !== 'error' && !task.error) return null
  const text = labels[lang === 'fa' ? 'fa' : 'en']
  return <section className="space-y-3 rounded-xl border border-bad/40 bg-bad/10 p-3" aria-label={text.error}>
    <div role="alert" className="text-bad">
      <h2 className="mb-1 flex items-center gap-2 text-sm font-semibold"><AlertCircle size={16} aria-hidden="true"/>{text.error}</h2>
      <p className="max-h-28 overflow-y-auto whitespace-pre-wrap break-words text-xs leading-relaxed" dir="auto">{taskFailureReason(task, lang)}</p>
    </div>
    <DiagnosticsExport key={task.id} taskId={task.id}/>
  </section>
}
