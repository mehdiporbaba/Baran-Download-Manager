import { useState } from 'react'
import { useApp } from '../state'
type Preview={previewId:string;entries:Array<{id:number;url:string;fileName:string}>}
export function PublicGallery():React.JSX.Element|null{
  const {settings,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const [url,setUrl]=useState(''),[preview,setPreview]=useState<Preview>(),[selected,setSelected]=useState<number[]>([]),[busy,setBusy]=useState(false)
  if(!api)return null
  async function run(work:()=>Promise<void>){setBusy(true);try{await work()}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}}
  return <section className="space-y-2 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'گالری عمومی و انتخاب رسانه':'Public gallery preview'}</h3>
    <p className="text-xs text-muted">{fa?'نشانی گالری عمومی مجاز را وارد کن. این حالت از کوکی حساب استفاده نمی‌کند؛ حداکثر ۱۰۰ رسانه پشتیبانی‌شده در پیش‌نمایش قرار می‌گیرند و فقط انتخاب‌شده‌ها وارد لینک‌گیر می‌شوند.':'Inspect an authorized public HTTPS gallery without account cookies. Up to 100 supported media entries; selected URLs go to the review inbox.'}</p>
    <input className="field w-full px-3 py-2" dir="ltr" aria-label="Gallery URL" value={url} onChange={e=>{setUrl(e.target.value);setPreview(undefined);setSelected([])}}/>
    <button className="btn btn-primary" disabled={busy||!url.trim()} onClick={()=>void run(async()=>{setPreview(await api('galleryPreview',{url:url.trim()}) as Preview);setSelected([])})}>{fa?'پیش‌نمایش':'Preview'}</button>
    {preview&&<><div className="max-h-60 overflow-auto">{preview.entries.map(e=><label key={e.id} className="flex gap-2 border-b border-line p-2 text-xs"><input type="checkbox" checked={selected.includes(e.id)} onChange={v=>setSelected(old=>v.target.checked?[...old,e.id]:old.filter(x=>x!==e.id))}/><span className="break-all" dir="auto">{e.fileName}</span></label>)}</div><button className="btn btn-primary" disabled={busy||!selected.length} onClick={()=>void run(async()=>{const r=await api('galleryCollect',{previewId:preview.previewId,ids:selected}) as {added:number};pushToast('success',fa?'لینک‌های منتخب افزوده شد: '+r.added:'Selected links added: '+r.added);setSelected([])})}>{fa?'افزودن انتخاب‌شده‌ها به لینک‌گیر':'Collect selected'}</button></>}
  </section>
}
