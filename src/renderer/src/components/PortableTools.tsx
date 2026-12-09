import { useState } from 'react'
import type { DestinationRule } from '@shared/types'
import { useApp } from '../state'

const blank = ():DestinationRule=>({id:'route-'+Date.now().toString(36)+'-'+Math.random().toString(36).slice(2,7),label:'',host:'',extension:'',folder:'',enabled:true})
export function PortableTools():React.JSX.Element|null{
  const {settings,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const rules=settings.destinationRules??[]
  const [draft,setDraft]=useState<DestinationRule>(blank)
  const [json,setJson]=useState('')
  const [preview,setPreview]=useState<Record<string,unknown>>()
  const [busy,setBusy]=useState(false)
  const field='field min-w-0 w-full px-3 py-2 text-xs'
  if(!api)return null
  const run=async(work:()=>Promise<void>):Promise<void>=>{setBusy(true);try{await work()}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}}
  const save=(rows:DestinationRule[])=>run(async()=>{await api('destinationRulesSave',{rules:rows});pushToast('success',fa?'قواعد مقصد ذخیره شد.':'Destination rules saved.')})
  const reorder=(id:string,direction:number):void=>{const rows=[...rules],i=rows.findIndex(r=>r.id===id),j=i+direction;if(i<0||j<0||j>=rows.length)return;[rows[i],rows[j]]=[rows[j],rows[i]];void save(rows)}
  return <>
    <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
      <h3 className="font-semibold">{fa?'قواعد مقصد و دسته‌بندی سفارشی':'Destination rules and custom labels'}</h3>
      <p className="text-xs text-muted">{fa?'اولین قاعدهٔ فعال منطبق با میزبان دقیق یا پسوند، پوشه و برچسب دانلود HTTP جدید را تعیین می‌کند؛ فقط اگر در فرم افزودن فعال کرده باشید. دانلودهای قبلی جابه‌جا نمی‌شوند.':'First matching enabled exact-host/extension rule assigns a folder and label to a new HTTP task only when explicitly selected in the add dialog. Existing downloads are not moved.'}</p>
      {rules.map((r,i)=><div key={r.id} className="flex flex-wrap items-center gap-2 border-b border-line pb-2"><span className="flex-1 break-all">{r.label} · {r.host||'*'} {r.extension}</span><button className="btn btn-ghost" disabled={busy||i===0} onClick={()=>reorder(r.id,-1)} aria-label={fa?'اولویت بیشتر':'Higher priority'}>↑</button><button className="btn btn-ghost" disabled={busy||i===rules.length-1} onClick={()=>reorder(r.id,1)} aria-label={fa?'اولویت کمتر':'Lower priority'}>↓</button><button className="btn btn-ghost" onClick={()=>setDraft({...r})}>{fa?'ویرایش':'Edit'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void save(rules.map(x=>x.id===r.id?{...x,enabled:!x.enabled}:x))}>{r.enabled?(fa?'غیرفعال':'Disable'):(fa?'فعال':'Enable')}</button><button className="btn btn-ghost text-bad" disabled={busy} onClick={()=>void save(rules.filter(x=>x.id!==r.id))}>{fa?'حذف':'Remove'}</button></div>)}
      <div className="grid gap-2 sm:grid-cols-2"><label>{fa?'برچسب':'Label'}<input className={field} value={draft.label} onChange={e=>setDraft({...draft,label:e.target.value})}/></label><label>{fa?'میزبان دقیق (اختیاری)':'Exact host (optional)'}<input className={field} dir="ltr" placeholder="example.com" value={draft.host} onChange={e=>setDraft({...draft,host:e.target.value})}/></label><label>{fa?'پسوند (اختیاری)':'Extension (optional)'}<input className={field} dir="ltr" placeholder=".zip" value={draft.extension} onChange={e=>setDraft({...draft,extension:e.target.value})}/></label><label>{fa?'پوشه مقصد':'Destination folder'}<div className="flex gap-2"><input className={field} dir="ltr" value={draft.folder} onChange={e=>setDraft({...draft,folder:e.target.value})}/><button className="btn btn-ghost" onClick={()=>void window.pulse.chooseDir(draft.folder||settings.downloadDir).then(folder=>{if(folder)setDraft(d=>({...d,folder}))})}>{fa?'انتخاب':'Browse'}</button></div></label></div>
      <div className="flex gap-2"><button className="btn btn-primary" disabled={busy||!draft.label.trim()||!draft.folder.trim()||(!draft.host.trim()&&!draft.extension.trim())} onClick={()=>void save(rules.some(r=>r.id===draft.id)?rules.map(r=>r.id===draft.id?draft:r):[...rules,draft])}>{fa?'ذخیره قاعده':'Save rule'}</button><button className="btn btn-ghost" onClick={()=>setDraft(blank())}>{fa?'قاعده جدید':'New rule'}</button></div>
    </section>
    <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
      <h3 className="font-semibold">{fa?'انتقال امن تنظیمات':'Portable preferences'}</h3>
      <p className="text-xs text-muted">{fa?'فقط تنظیمات مجاز رابط، سرعت، صف و موتور. حساب‌ها، کلیدها، کوکی‌ها، پوشه‌ها، قواعد سایت، لینک‌ها و وظایف منتقل نمی‌شوند. پیش از اعمال، تغییرات را مرور کنید.':'Only allowlisted appearance, speed, concurrency and engine preferences. No accounts, secrets, cookies, paths, site rules, URLs or tasks. Review before applying.'}</p>
      <div className="flex flex-wrap gap-2"><button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{setJson(JSON.stringify(await api('portablePreferencesExport'),null,2));setPreview(undefined)})}>{fa?'خروجی تنظیمات':'Export preferences'}</button><label className="btn btn-ghost cursor-pointer">{fa?'باز کردن JSON':'Open JSON'}<input type="file" accept=".json,application/json" className="hidden" disabled={busy} onChange={e=>{const file=e.target.files?.[0];e.target.value='';if(file)void run(async()=>{if(file.size>65536)throw new Error('Maximum preferences size 64 KiB');setJson(await file.text());setPreview(undefined)})}}/></label><button className="btn btn-ghost" disabled={!json.trim()} onClick={()=>void navigator.clipboard.writeText(json).catch(e=>pushToast('error',String(e)))}>{fa?'کپی JSON':'Copy JSON'}</button></div>
      <textarea className="field w-full min-h-32 p-2 font-mono text-xs" dir="ltr" value={json} maxLength={65536} onChange={e=>{setJson(e.target.value);setPreview(undefined)}} aria-label={fa?'JSON تنظیمات':'Preferences JSON'}/>
      <button className="btn btn-ghost" disabled={busy||!json.trim()} onClick={()=>void run(async()=>{setPreview(await api('portablePreferencesPreview',{document:JSON.parse(json)}) as Record<string,unknown>)})}>{fa?'اعتبارسنجی و پیش‌نمایش':'Validate and preview'}</button>
      {preview&&<div className="space-y-2"><pre className="max-h-48 overflow-auto rounded-lg bg-elev p-2 text-xs" dir="ltr">{JSON.stringify(preview,null,2)}</pre><button className="btn btn-primary" disabled={busy} onClick={()=>void run(async()=>{await api('portablePreferencesImport',{document:JSON.parse(json),confirmed:true});setPreview(undefined);pushToast('success',fa?'تنظیمات اعمال شد.':'Preferences applied.')})}>{fa?'تأیید و اعمال تنظیمات':'Confirm and apply preferences'}</button></div>}
    </section>
  </>
}
