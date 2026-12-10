import { useEffect, useMemo, useRef, useState } from 'react'
import { Download, Link2, Search, Square, Trash2 } from 'lucide-react'
import type { CollectedLink, ScanSummary } from '@shared/types'
import { useApp } from '../state'
import { formatBytes } from '../lib/format'
import { ScheduleField, scheduledTime } from './ScheduleField'

export function LinkGrabber(): React.JSX.Element {
  const { lang, settings, pushToast, query, tasks, linkImport, acknowledgeLinkImport } = useApp()
  const fa = lang === 'fa'
  const tr = (en: string, persian: string): string => fa ? persian : en
  const [links, setLinks] = useState<CollectedLink[]>([])
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [text, setText] = useState('')
  const [url, setUrl] = useState('')
  const [depth, setDepth] = useState(2)
  const [maxPages, setMaxPages] = useState(30)
  const [filter, setFilter] = useState('')
  const [dir, setDir] = useState(settings.downloadDir)
  const [busy, setBusy] = useState(false)
  const [scanning, setScanning] = useState(false)
  const [summary, setSummary] = useState<ScanSummary | null>(null)
  const [message, setMessage] = useState('')
  const [startAt, setStartAt] = useState('')
  const [packageName,setPackageName]=useState('')
  const [packageFilter,setPackageFilter]=useState('')
  const [packageText,setPackageText]=useState('')
  const [replacementTask,setReplacementTask]=useState('')
  const [loadError, setLoadError] = useState('')
  const container = useRef<HTMLElement>(null)
  const paste = useRef<HTMLTextAreaElement>(null)
  const importRevision = linkImport?.revision || 0

  useEffect(() => {
    let disposed = false
    let request = 0
    let focusFrame = 0
    let applyImport = importRevision > 0
    const importedIds = new Set(linkImport?.linkIds || [])
    if (applyImport) {
      setFilter('')
      setPackageFilter('')
      setSummary(null)
    }
    const refresh = (): void => {
      const current = ++request
      void window.pulse.linksList().then(rows => {
        if (disposed || current !== request) return
        setLoadError('')
        const generic = rows.filter(row => importedIds.has(row.id) || !/^https?:\/\/(www\.)?instagram\.com\//i.test(row.source || ''))
        setLinks(generic)
        const ids = new Set(generic.map(row => row.id))
        if (applyImport) {
          applyImport = false
          const incoming = generic.filter(row => importedIds.has(row.id))
          if (importedIds.size) {
            setSelected(new Set(incoming.map(row => row.id)))
            // The Inbox supplies canonical URLs. Preserve their complete
            // query strings and the user's draft; repeated sends add no text.
            setText(previous => {
              const known = new Set(previous.match(/(?:https?|ftps?):\/\/[^\s<>"']+/gi) || [])
              const added = incoming.map(row => row.url).filter(url => { if (known.has(url)) return false; known.add(url); return true })
              return added.length ? previous + (previous && !previous.endsWith('\n') ? '\n' : '') + added.join('\n') : previous
            })
            setMessage(tr(`${incoming.length} browser links inserted and selected for review.`, `${incoming.length} لینک مرورگر وارد و برای بررسی انتخاب شد.`))
          } else setSelected(previous => new Set([...previous].filter(id => ids.has(id))))
          acknowledgeLinkImport(importRevision)
          focusFrame = requestAnimationFrame(() => {
            if (disposed) return
            container.current?.scrollTo({ top: 0 })
            paste.current?.focus({ preventScroll: true })
          })
        } else setSelected(previous => new Set([...previous].filter(id => ids.has(id))))
      }).catch(error => {
        if (disposed || current !== request) return
        const value = error instanceof Error ? error.message : String(error)
        setLoadError(value)
        pushToast('error', value)
      })
    }
    // Subscribe before reading so an import during the initial request always
    // triggers a newer snapshot; only the newest response may update the view.
    const unsubscribe = window.pulse.subscribe(event => { if (event.type === 'links:changed') refresh() })
    refresh()
    return () => { disposed = true; cancelAnimationFrame(focusFrame); unsubscribe() }
    // Acknowledging an import clears its queued IDs without replaying it.
  }, [pushToast, importRevision, acknowledgeLinkImport])

  const visible = useMemo(() => links.filter(link => {
    const haystack = `${link.fileName} ${link.url}`.toLowerCase()
    return (!packageFilter||link.packageName===packageFilter) && haystack.includes(query.toLowerCase()) && (!filter || link.fileName.toLowerCase().endsWith(filter.toLowerCase().replace(/^\*?/, '')))
  }), [links, query, filter,packageFilter])
  const selectedIds = visible.filter(link => selected.has(link.id)).map(link => link.id)
  const allSelected = visible.length > 0 && selectedIds.length === visible.length

  async function run(action: () => Promise<void>): Promise<void> {
    setBusy(true)
    setMessage('')
    try { await action() }
    catch (error) { const value = (error as Error).message; setMessage(value); pushToast('error', value) }
    finally { setBusy(false) }
  }
  async function scan(): Promise<void> {
    setScanning(true)
    setSummary(null)
    setMessage('')
    try { setSummary(await window.pulse.scanStart({ url, depth, maxPages })) }
    catch (error) { setMessage((error as Error).message) }
    finally { setScanning(false) }
  }
  const status = (link: CollectedLink): string => ({
    new: tr('Not checked', 'بررسی نشده'), checking: tr('Checking…', 'در حال بررسی…'),
    ready: tr('Available', 'در دسترس'), error: tr('Check failed', 'خطا در بررسی')
  })[link.status]

  return <section ref={container} className="scroll-y flex min-h-0 flex-1 flex-col gap-4 p-4 text-[12px]">
    <div className="flex items-center gap-2 text-muted"><Link2 size={18} /><p>{tr('Collect, review and select files before downloading. The native version saves this inbox on your computer.', 'لینک‌ها را جمع‌آوری و بررسی کن، سپس فایل‌های دلخواه را دانلود کن. نسخهٔ بومی این فهرست را روی کامپیوترت ذخیره می‌کند.')}</p></div>
    <div className="space-y-2 rounded-xl border border-line bg-panel p-4">
      <label className="block font-semibold" htmlFor="link-text">{tr('Paste links or text', 'متن یا لینک‌ها')}</label>
      <textarea ref={paste} id="link-text" className="field min-h-24 w-full p-3" dir="ltr" value={text} maxLength={2_000_000} onChange={event => setText(event.target.value)} placeholder="https://example.com/file.zip" />
      <div className="flex flex-wrap gap-2">
        <button className="btn btn-primary" disabled={busy || !text.trim()} onClick={() => void run(async () => {
          const count = await window.pulse.linksImport(text)
          setMessage(tr(`${count} new links added`, `${count} لینک جدید اضافه شد`))
          setText('')
        })}>{tr('Collect links', 'جمع‌آوری لینک‌ها')}</button>
        <label className="btn btn-ghost cursor-pointer">{tr('Import TXT', 'ورود فایل TXT')}<input className="hidden" type="file" accept=".txt,text/plain" disabled={busy} onChange={event => {
          const file = event.target.files?.[0]
          event.target.value = ''
          if (file) void run(async () => {
            if (file.size > 2_000_000) throw new Error(tr('Maximum file size is 2 MB', 'حداکثر حجم فایل ۲ مگابایت است'))
            const count = await window.pulse.linksImport(await file.text())
            setMessage(tr(`${count} new links added`, `${count} لینک جدید اضافه شد`))
          })
        }} /></label>
      </div>
    </div>
    {message && <p role="status" className="rounded-lg bg-elev p-3">{message}</p>}
    {loadError && <p role="alert" className="rounded-lg border border-bad/30 bg-bad/10 p-3 text-bad">{loadError}</p>}
    <ScheduleField value={startAt} onChange={setStartAt} fa={fa} />
    <div className="flex flex-wrap items-center gap-2">
      <input aria-label={tr('File extension filter', 'فیلتر پسوند')} className="field w-32 p-2" dir="ltr" value={filter} onChange={event => setFilter(event.target.value)} placeholder=".zip" />
      <span className="text-muted">{selectedIds.length} / {visible.length} {tr('selected', 'انتخاب شده')}</span>
      <button className="btn btn-ghost" disabled={busy || !selectedIds.length} onClick={() => void run(async () => { await window.pulse.linksProbe(selectedIds) })}>{tr('Check selected', 'بررسی انتخاب‌شده‌ها')}</button>
      <button className="btn btn-ghost" aria-label={tr('Remove selected', 'حذف انتخاب‌شده‌ها')} disabled={busy || !selectedIds.length} onClick={() => void run(async () => { await window.pulse.linksRemove(selectedIds) })}><Trash2 size={14} /></button>
      <button className="btn btn-ghost ms-auto max-w-64 truncate" title={dir} disabled={busy} onClick={() => void run(async () => { const chosen = await window.pulse.chooseDir(dir); if (chosen) setDir(chosen) })}>{tr('Folder', 'پوشه')}: {dir}</button>
      <button className="btn btn-primary gap-2" disabled={busy || !selectedIds.length || !dir} onClick={() => void run(async () => {
        const result = await window.pulse.linksDownload(selectedIds, dir, scheduledTime(startAt))
        setMessage(tr(`${result.added} downloads queued`, `${result.added} دانلود به صف اضافه شد`) + (result.errors.length ? ` · ${result.errors.join('; ')}` : ''))
      })}><Download size={14} />{tr('Download selected', 'دانلود انتخاب‌شده‌ها')}</button>
    </div>
    <div className="min-h-48 overflow-auto rounded-xl border border-line">
      <table className="w-full text-start"><thead className="bg-elev text-muted"><tr>
        <th className="p-3"><input type="checkbox" aria-label={tr('Select all visible links', 'انتخاب همه لینک‌های قابل مشاهده')} checked={allSelected} onChange={() => setSelected(previous => {
          const next = new Set(previous)
          for (const link of visible) { if (allSelected) next.delete(link.id); else next.add(link.id) }
          return next
        })} /></th><th className="p-3 text-start">{tr('File / URL', 'فایل / نشانی')}</th><th className="p-3 text-start">{tr('Size', 'حجم')}</th><th className="p-3 text-start">{tr('Status', 'وضعیت')}</th>
      </tr></thead><tbody>{visible.map(link => <tr key={link.id} className="border-t border-line hover:bg-elev/60">
        <td className="p-3"><input type="checkbox" aria-label={link.fileName} checked={selected.has(link.id)} onChange={() => setSelected(previous => { const next = new Set(previous); if (next.has(link.id)) next.delete(link.id); else next.add(link.id); return next })} /></td>
        <td className="max-w-md p-3"><div className="truncate font-medium" dir="auto">{link.fileName}{link.packageName&&<span className="ms-2 text-[10px] text-muted">· {link.packageName}</span>}</div><div className="truncate text-[10px] text-muted" title={link.url} dir="ltr">{link.url}</div></td>
        <td className="whitespace-nowrap p-3" dir="ltr">{link.size ? formatBytes(link.size) : '—'}</td>
        <td className="p-3" title={link.error}>{status(link)}{link.error && <p className="max-w-48 break-words text-[10px] text-bad">{link.error}</p>}</td>
      </tr>)}</tbody></table>
      {!visible.length && <p className="p-10 text-center text-muted">{tr('Paste links, import a TXT file, or scan a folder to get started.', 'برای شروع لینک وارد کن، فایل TXT باز کن یا یک پوشه را اسکن کن.')}</p>}
    </div>
    <div className="space-y-3 rounded-xl border border-line bg-panel p-4">
      <label className="block font-semibold" htmlFor="scan-url">{tr('Scan a page or listed folder', 'اسکن صفحه یا پوشه دارای فهرست')}</label>
      <input id="scan-url" type="url" dir="ltr" className="field w-full p-2" value={url} onChange={event => setUrl(event.target.value)} placeholder="https://example.com/downloads/" disabled={scanning} />
      <div className="flex flex-wrap items-end gap-3">
        <label>{tr('Depth', 'عمق')}<input aria-label={tr('Scan depth', 'عمق اسکن')} className="field ms-2 w-16 p-2" type="number" min={0} max={5} value={depth} disabled={scanning} onChange={event => setDepth(Number(event.target.value))} /></label>
        <label>{tr('Page limit', 'سقف صفحات')}<input aria-label={tr('Page limit', 'سقف صفحات')} className="field ms-2 w-20 p-2" type="number" min={1} max={100} value={maxPages} disabled={scanning} onChange={event => setMaxPages(Number(event.target.value))} /></label>
        <button className="btn btn-primary gap-2" disabled={scanning || !url.trim()} onClick={() => void scan()}><Search size={14} />{tr('Scan', 'اسکن')}</button>
        {scanning && <button className="btn btn-ghost gap-2" onClick={() => void run(async () => { await window.pulse.scanCancel() })}><Square size={12} />{tr('Stop', 'توقف')}</button>}
      </div>
      <p className="text-[11px] text-muted">{tr('Stays in this host and folder. Only linked files are discoverable; hidden files and sign-in pages need another method.', 'اسکن در همان میزبان و مسیر می‌ماند. فقط فایل‌های لینک‌شده قابل کشف‌اند؛ فایل‌های پنهان و صفحات نیازمند ورود روش دیگری می‌خواهند.')}</p>
      {scanning && <p role="status" className="text-brand">{tr('Scanning… discovered files appear in the review list above.', 'در حال اسکن… فایل‌های کشف‌شده در فهرست بررسی بالاتر نمایش داده می‌شوند.')}</p>}
    </div>
    {summary && <div role="status" className="space-y-1 rounded-lg bg-elev p-3">
      <p>{tr(`${summary.pages} pages checked · ${summary.found} file links found`, `${summary.pages} صفحه بررسی شد · ${summary.found} لینک فایل پیدا شد`)}</p>
      {summary.canceled && <p>{tr('Stopped. Discovered links were kept.', 'اسکن متوقف شد. لینک‌های پیدا شده حفظ شدند.')}</p>}
      {summary.limited && <p>{tr('A scan limit was reached; results may be incomplete.', 'اسکن به محدودیت رسید؛ نتیجه ممکن است کامل نباشد.')}</p>}
      {summary.errors.length > 0 && <details><summary>{tr('Pages that could not be scanned', 'صفحات بررسی‌نشده')} ({summary.errors.length})</summary>{summary.errors.map((error, index) => <p key={index} dir="ltr" className="break-all">{error}</p>)}</details>}
    </div>}
    {window.pulse.connected&&<section className="space-y-2 rounded-xl border border-line p-3">
      <h3 className="font-semibold">{tr('Portable link packages','بسته‌های قابل انتقال لینک')}</h3>
      <p className="text-xs text-muted">{tr('Only reviewed public links without queries or request headers. URLs and filenames remain readable, so inspect before sharing. Import only adds to the inbox; nothing starts automatically.','فقط لینک‌های بررسی‌شده بدون Query و هدر درخواست. نشانی و نام فایل خوانا باقی می‌ماند؛ پیش از اشتراک بررسی کنید. ورود بسته فقط به فهرست اضافه می‌کند و دانلود خودکار آغاز نمی‌شود.')}</p>
      <div className="flex flex-wrap gap-2"><input className="field flex-1 min-w-0 px-3 py-2" value={packageName} onChange={e=>setPackageName(e.target.value)} placeholder={tr('Package name','نام بسته')}/><button className="btn btn-ghost" disabled={busy||!selectedIds.length} onClick={()=>void run(async()=>{const result=await window.pulse.connected!('linksPackageExport',{ids:selectedIds,name:packageName||'Baran links'}) as {document:unknown;exported:number;skipped:number};setPackageText(JSON.stringify(result.document,null,2));setMessage(tr('Exported: '+result.exported+' · skipped: '+result.skipped,'خروجی: '+result.exported+' · صرف‌نظرشده: '+result.skipped))})}>{tr('Export selected JSON','خروجی JSON انتخاب‌شده‌ها')}</button><label className="btn btn-ghost cursor-pointer">{tr('Open JSON','باز کردن JSON')}<input className="hidden" type="file" accept=".json,application/json" disabled={busy} onChange={e=>{const file=e.target.files?.[0];e.target.value='';if(file)void run(async()=>{if(file.size>2_000_000)throw new Error('Maximum package size 2 MB');setPackageText(await file.text())})}}/></label></div>
      <textarea className="field w-full min-h-24 p-2 font-mono text-xs" dir="ltr" maxLength={2_000_000} value={packageText} onChange={e=>setPackageText(e.target.value)} aria-label={tr('Link package JSON','JSON بسته لینک')}/>
      <div className="flex flex-wrap gap-2"><button className="btn btn-primary" disabled={busy||!packageText.trim()} onClick={()=>void run(async()=>{const result=await window.pulse.connected!('linksPackageImport',{document:JSON.parse(packageText)}) as {added:number;duplicates:number};setMessage(tr('Added: '+result.added+' · duplicates: '+result.duplicates,'افزوده‌شده: '+result.added+' · تکراری: '+result.duplicates))})}>{tr('Import into review inbox','ورود به فهرست بررسی')}</button><button className="btn btn-ghost" disabled={!packageText.trim()} onClick={()=>void navigator.clipboard.writeText(packageText).catch(e=>pushToast('error',String(e)))}>{tr('Copy JSON','کپی JSON')}</button><select className="field px-2 py-1" value={packageFilter} onChange={e=>setPackageFilter(e.target.value)}><option value="">{tr('All packages','همه بسته‌ها')}</option>{[...new Set(links.map(l=>l.packageName).filter((x):x is string=>!!x))].map(x=><option key={x} value={x}>{x}</option>)}</select></div>
    </section>}
    {window.pulse.connected&&<section className="space-y-2 rounded-xl border border-line p-3"><h3 className="font-semibold">{tr('Use recaptured link for an existing download','جایگزینی لینک بازیابی‌شده برای دانلود موجود')}</h3><p className="text-xs text-muted">{tr('Select exactly one newly collected link and an existing paused/failed direct download. Baran verifies the old file identity and saved samples before replacement. No new task is created.','یک لینک جدید و دانلود مستقیم متوقف یا خطادار را انتخاب کن. هویت و نمونه‌های فایل قبلی پیش از جایگزینی بررسی می‌شوند؛ وظیفه جدید ساخته نمی‌شود.')}</p><select className="field w-full px-3 py-2" value={replacementTask} onChange={e=>setReplacementTask(e.target.value)} aria-label={tr('Existing download','دانلود موجود')}><option value="">{tr('Choose paused/failed download','انتخاب دانلود متوقف یا خطادار')}</option>{tasks.filter(t=>t.kind==='http'&&t.resumable&&t.downloaded>0&&['paused','error'].includes(t.status)).map(t=><option key={t.id} value={t.id}>{t.fileName}</option>)}</select><button className="btn btn-primary" disabled={busy||selectedIds.length!==1||!replacementTask} onClick={()=>void run(async()=>{await window.pulse.connected!('replaceFromInbox',{linkId:selectedIds[0],taskId:replacementTask});setMessage(tr('Verified replacement saved; resume the existing task.','لینک جایگزین تأیید شد؛ دانلود موجود را ادامه بده.'))})}>{tr('Verify and replace','بررسی و جایگزینی')}</button></section>}
  </section>
}
