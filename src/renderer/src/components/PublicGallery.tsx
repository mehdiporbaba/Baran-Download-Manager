import { useEffect, useState } from 'react'
import { useApp } from '../state'

type Preview = { previewId: string; entries: Array<{ id: number; url: string; fileName: string }> }
type Watch = { id: string; url: string; enabled: boolean; intervalMinutes: number; nextCheck: number; added: number; known: number; error: string }

export function PublicGallery(): React.JSX.Element | null {
  const { settings, pushToast } = useApp()
  const fa = settings.language === 'fa', api = window.pulse.connected
  const [url, setUrl] = useState(''), [preview, setPreview] = useState<Preview>(), [selected, setSelected] = useState<number[]>([])
  const [busy, setBusy] = useState(false), [watches, setWatches] = useState<Watch[]>([])
  const [interval, setInterval] = useState(60), [consent, setConsent] = useState(false)
  useEffect(() => { if (api) void api('galleryWatch', { action: 'list' }).then(value => setWatches(value as Watch[])).catch(error => pushToast('error', error.message)) }, [])
  if (!api) return null
  async function run(work: () => Promise<void>): Promise<void> {
    setBusy(true)
    try { await work() } catch (error) { pushToast('error', (error as Error).message) } finally { setBusy(false) }
  }
  async function watch(action: string, input: Record<string, unknown> = {}): Promise<void> {
    setWatches(await api!('galleryWatch', { action, ...input }) as Watch[])
  }
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa ? 'گالری عمومی و عکس‌های جدید' : 'Public galleries and new media'}</h3>
    <p className="text-xs text-muted">{fa ? 'گالری عمومی را بدون کوکی حساب بررسی کن. حداکثر ۱۰۰ رسانه نمایش داده می‌شود و انتخاب‌ها وارد لینک‌گیر می‌شوند.' : 'Inspect a public gallery without account cookies. Preview up to 100 media entries and send selected links to the review inbox.'}</p>
    <input className="field w-full px-3 py-2" dir="ltr" aria-label={fa ? 'نشانی گالری' : 'Gallery URL'} value={url} onChange={event => { setUrl(event.target.value); setPreview(undefined); setSelected([]); setConsent(false) }} />
    <button className="btn btn-primary" disabled={busy || !url.trim()} onClick={() => void run(async () => { setPreview(await api('galleryPreview', { url: url.trim() }) as Preview); setSelected([]); setConsent(false) })}>{busy ? (fa ? 'در حال بررسی…' : 'Inspecting…') : (fa ? 'پیش‌نمایش' : 'Preview')}</button>
    {preview && <>
      <div className="max-h-60 overflow-auto">{preview.entries.map(entry => <label key={entry.id} className="flex gap-2 border-b border-line p-2 text-xs">
        <input type="checkbox" checked={selected.includes(entry.id)} onChange={event => setSelected(old => event.target.checked ? [...old, entry.id] : old.filter(id => id !== entry.id))} />
        <span className="break-all" dir="auto">{entry.fileName}</span>
      </label>)}</div>
      <button className="btn btn-primary" disabled={busy || !selected.length} onClick={() => void run(async () => { const result = await api('galleryCollect', { previewId: preview.previewId, ids: selected }) as { added: number }; pushToast('success', fa ? `لینک‌های منتخب افزوده شد: ${result.added}` : `Selected links added: ${result.added}`); setSelected([]) })}>{fa ? 'افزودن انتخاب‌شده‌ها به لینک‌گیر' : 'Collect selected'}</button>
      <fieldset className="space-y-2 border-t border-line pt-3">
        <legend className="text-sm font-medium">{fa ? 'بررسی دوره‌ای عکس‌های جدید' : 'Check for new media'}</legend>
        <p className="text-xs text-muted">{fa ? 'رسانه‌های فعلی مبنا قرار می‌گیرند. فقط موارد جدید در بررسی‌های بعدی به لینک‌گیر می‌آیند؛ دانلود آن‌ها با انتخاب شما شروع می‌شود. برنامه باید در حال اجرا باشد.' : 'Current media becomes the baseline. Later checks add only new items to the inbox; downloads start when you choose. Baran must be running.'}</p>
        <label className="flex items-center gap-2">{fa ? 'فاصله بررسی، دقیقه' : 'Interval, minutes'}<input type="number" min={15} max={1440} step={15} className="field w-24 px-2 py-1" value={interval} onChange={event => setInterval(Number(event.target.value))} /></label>
        <label className="flex gap-2"><input type="checkbox" checked={consent} onChange={event => setConsent(event.target.checked)} />{fa ? 'با درخواست‌های دوره‌ای به این گالری عمومی موافقم.' : 'Allow periodic requests to this public gallery.'}</label>
        <button className="btn btn-ghost" disabled={busy || !consent || !Number.isInteger(interval) || interval < 15 || interval > 1440} onClick={() => void run(async () => { await watch('add', { previewId: preview.previewId, intervalMinutes: interval, confirm: true }); setConsent(false) })}>{fa ? 'شروع بررسی دوره‌ای' : 'Monitor this gallery'}</button>
      </fieldset>
    </>}
    {watches.length > 0 && <div className="space-y-3 border-t border-line pt-3">
      <div className="flex items-center justify-between"><h4 className="font-medium">{fa ? 'گالری‌های ذخیره‌شده' : 'Saved galleries'}</h4><button className="btn btn-ghost" disabled={busy} onClick={() => void run(() => watch('list'))}>{fa ? 'تازه‌سازی' : 'Refresh'}</button></div>
      {watches.map(item => <article key={item.id} className="space-y-2 rounded-lg border border-line p-3">
        <p dir="ltr" className="break-all text-xs">{item.url}</p>
        <p className="text-xs text-muted">{fa ? `${item.enabled ? 'فعال' : 'متوقف'} · هر ${item.intervalMinutes} دقیقه · ${item.added} لینک جدید` : `${item.enabled ? 'Enabled' : 'Paused'} · every ${item.intervalMinutes} minutes · ${item.added} new links`}</p>
        {item.error && <p role="status" className="text-xs text-bad">{fa ? 'آخرین بررسی موفق نبود. نشانی عمومی و تنظیمات ابزار را بررسی کن.' : item.error}</p>}
        <div className="flex flex-wrap gap-2">
          <button className="btn btn-ghost" disabled={busy} onClick={() => void run(() => watch('check', { id: item.id }))}>{fa ? 'بررسی اکنون' : 'Check now'}</button>
          <button className="btn btn-ghost" disabled={busy} onClick={() => void run(() => watch('enabled', { id: item.id, enabled: !item.enabled, confirm: true }))}>{item.enabled ? (fa ? 'توقف بررسی' : 'Pause checks') : (fa ? 'ادامه بررسی' : 'Resume checks')}</button>
          <button className="btn btn-ghost" disabled={busy} onClick={() => void run(() => watch('remove', { id: item.id }))}>{fa ? 'حذف از فهرست' : 'Remove subscription'}</button>
        </div>
      </article>)}
    </div>}
  </section>
}
