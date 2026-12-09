import { useState } from 'react'
import { useApp } from '../state'
interface Entry{id:number;name:string;size:number;compressed:number;selectable:boolean;reason:string}
interface Preview{fingerprint:string;size:number;remote:boolean;entries:Entry[]}
export function ArchiveWorkbench():React.JSX.Element|null{
  const {settings,tasks,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const [mode,setMode]=useState<'remote'|'local'>('remote')
  const [url,setUrl]=useState('')
  const [taskId,setTaskId]=useState('')
  const [destination,setDestination]=useState(settings.downloadDir)
  const [preview,setPreview]=useState<Preview>()
  const [selected,setSelected]=useState<number[]>([])
  const [busy,setBusy]=useState(false)
  const [output,setOutput]=useState('')
  const [filter,setFilter]=useState('')
  const [repairTask,setRepairTask]=useState('')
  const [repairUrl,setRepairUrl]=useState('')
  const [repairHash,setRepairHash]=useState('')
  const [repaired,setRepaired]=useState<{path:string;directory:string;repairedEntries:number;repairedBytes:number}>()
  if(!api)return null
  const clear=()=>{setPreview(undefined);setSelected([]);setOutput('')}
  const source=()=>mode==='remote'?{url:url.trim()}:{taskId}
  const run=async(extract:boolean):Promise<void>=>{
    setBusy(true);setOutput('')
    try{
      if(extract){
        if(!preview)return
        const result=await api('zipExtract',{...source(),fingerprint:preview.fingerprint,ids:selected,destination}) as {directory:string;count:number}
        setOutput(result.directory);pushToast('success',fa?'فایل‌های انتخابی با بررسی CRC استخراج شدند.':'Selected files extracted and CRC-checked.')
      }else{
        const result=await api('zipPreview',source()) as Preview
        setPreview(result);setSelected([])
      }
    }catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}
  }
  const bytes=preview?.entries.filter(e=>selected.includes(e.id)).reduce((n,e)=>n+e.size,0)??0
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'پیش‌نمایش و استخراج انتخابی ZIP':'ZIP preview and selective extraction'}</h3>
    <p className="text-xs text-muted">{fa?'ZIP محلی یا لینک مستقیم ZIP با Range و ETag معتبر. فایل‌های انتخابی در یک پوشهٔ جدید و پس از بررسی CRC و مسیر ذخیره می‌شوند. ZIP64، آرشیو رمزدار، لینک نمادین و مجموعهٔ چندپارته پشتیبانی نمی‌شوند. سقف خروجی انتخابی ۲۵۶ MiB است.':'Use a completed ZIP or a direct ZIP URL with Range and a strong ETag. Selected files are saved in a new folder after path and CRC validation. ZIP64, encryption, links and split archives are unsupported. Selection output limit: 256 MiB.'}</p>
    <div className="flex gap-2"><button disabled={busy} className={'btn '+(mode==='remote'?'btn-primary':'btn-ghost')} onClick={()=>{setMode('remote');clear()}}>{fa?'لینک مستقیم':'Remote URL'}</button><button disabled={busy} className={'btn '+(mode==='local'?'btn-primary':'btn-ghost')} onClick={()=>{setMode('local');clear()}}>{fa?'دانلود تکمیل‌شده':'Completed download'}</button></div>
    {mode==='remote'?<input disabled={busy} className="field w-full px-3 py-2" dir="ltr" value={url} placeholder="https://example.com/archive.zip" onChange={e=>{setUrl(e.target.value);clear()}}/>:<select disabled={busy} className="field w-full px-3 py-2" value={taskId} onChange={e=>{setTaskId(e.target.value);clear()}}><option value="">{fa?'یک ZIP انتخاب کنید':'Select a ZIP'}</option>{tasks.filter(t=>t.status==='completed'&&t.fileName.toLowerCase().endsWith('.zip')).map(t=><option key={t.id} value={t.id}>{t.fileName}</option>)}</select>}
    <div className="flex flex-wrap gap-2"><button disabled={busy||!(mode==='remote'?url.trim():taskId)} className="btn btn-primary" onClick={()=>void run(false)}>{fa?'خواندن فهرست':'Read directory'}</button>{busy&&<button className="btn btn-ghost" onClick={()=>void api('zipCancel')}>{fa?'لغو عملیات':'Cancel'}</button>}</div>
    {preview&&<>
      <input className="field w-full px-3 py-2" value={filter} placeholder={fa?'جست‌وجوی فایل':'Filter files'} onChange={e=>setFilter(e.target.value)}/>
      <div className="max-h-60 overflow-auto border border-line rounded-lg divide-y divide-line">{preview.entries.filter(e=>e.name.toLowerCase().includes(filter.toLowerCase())).map(e=><label key={e.id} className="flex gap-2 items-start p-2 text-xs"><input type="checkbox" checked={selected.includes(e.id)} disabled={busy||!e.selectable||(!selected.includes(e.id)&&selected.length>=128)} onChange={v=>setSelected(old=>v.target.checked?[...old,e.id]:old.filter(id=>id!==e.id))}/><span className="flex-1 min-w-0 break-all" dir="auto">{e.name}{!e.selectable&&<span className="block text-muted">{fa?'غیرقابل استخراج امن':e.reason}</span>}</span><span className="shrink-0 text-muted" dir="ltr">{(e.size/1048576).toFixed(2)} MiB</span></label>)}</div>
      <p className="text-xs text-muted">{selected.length} {fa?'فایل انتخاب‌شده':'selected files'} · {(bytes/1048576).toFixed(2)} MiB</p>
      <div className="flex gap-2"><input disabled={busy} className="field flex-1 min-w-0 px-3 py-2" dir="ltr" value={destination} onChange={e=>setDestination(e.target.value)}/><button disabled={busy} className="btn btn-ghost" onClick={()=>void window.pulse.chooseDir(destination).then(d=>{if(d)setDestination(d)})}>{fa?'پوشه':'Browse'}</button></div>
      <button disabled={busy||!selected.length||bytes>256*1048576||!destination.trim()} className="btn btn-primary" onClick={()=>void run(true)}>{fa?'استخراج انتخاب‌شده‌ها':'Extract selected'}</button>
    </>}
    <div className="space-y-2 border-t border-line pt-3">
      <h4 className="font-semibold">{fa?'تعمیر موضعی ZIP':'Repair damaged ZIP members'}</h4>
      <p className="text-xs text-muted">{fa?'فقط ZIP تک‌فایل با فهرست سالم و SHA-256 معتبر ناشر. نسخهٔ تعمیرشده جداگانه ذخیره می‌شود؛ اصل فایل یا فایل ناقص حذف نمی‌شود. سقف فایل ۵۱۲ MiB و حجم بازشده ۲۵۶ MiB. RAR، 7z، ZIP64 و ZIP رمزدار پشتیبانی نمی‌شوند.':'Single classic ZIP with intact directory and trusted publisher SHA-256 only. A separate verified copy is saved; the original or partial file is preserved. File limit 512 MiB, expanded limit 256 MiB. No RAR, 7z, ZIP64 or encrypted ZIP.'}</p>
      <select className="field w-full px-3 py-2" value={repairTask} disabled={busy} onChange={e=>{setRepairTask(e.target.value);setRepaired(undefined)}}><option value="">{fa?'فایل ZIP محلی':'Choose local ZIP'}</option>{tasks.filter(t=>t.fileName.toLowerCase().endsWith('.zip')&&(t.status==='completed'||(t.status==='error'&&t.size>0&&t.downloaded===t.size))).map(t=><option key={t.id} value={t.id}>{t.fileName}</option>)}</select>
      <input className="field w-full px-3 py-2" dir="ltr" aria-label={fa?'لینک نسخه سالم':'Known good ZIP URL'} placeholder="https://example.com/archive.zip" disabled={busy} value={repairUrl} onChange={e=>setRepairUrl(e.target.value)}/>
      <input className="field w-full px-3 py-2" dir="ltr" aria-label={fa?'SHA-256 معتبر ناشر':'Trusted publisher SHA-256'} placeholder="SHA-256 (64 hex digits)" disabled={busy} value={repairHash} onChange={e=>setRepairHash(e.target.value)}/>
      <button className="btn btn-primary" disabled={busy||!repairTask||!repairUrl.trim()||!/^[a-f0-9]{64}$/i.test(repairHash.trim())} onClick={()=>void (async()=>{setBusy(true);setRepaired(undefined);try{const result=await api('zipRepair',{taskId:repairTask,url:repairUrl.trim(),sha256:repairHash.trim()}) as {path:string;directory:string;repairedEntries:number;repairedBytes:number};setRepaired(result);pushToast('success',fa?'نسخهٔ تعمیرشده با SHA-256 بررسی شد.':'Repaired copy verified by SHA-256.')}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}})()}>{fa?'تعمیر و بررسی':'Repair and verify'}</button>
      {repaired&&<div className="text-xs space-y-1"><p>{fa?'تعداد ورودی تعمیرشده':'Repaired entries'}: {repaired.repairedEntries} · {repaired.repairedBytes} bytes</p><p dir="ltr" className="break-all">{repaired.path}</p><button className="btn btn-ghost" onClick={()=>void window.pulse.revealDir(repaired.directory)}>{fa?'نمایش پوشه':'Open folder'}</button></div>}
    </div>
    {output&&<div className="space-y-1"><p className="text-xs break-all" dir="ltr">{output}</p><button className="btn btn-ghost" onClick={()=>void window.pulse.revealDir(output)}>{fa?'نمایش پوشه':'Open folder'}</button></div>}
  </section>
}
