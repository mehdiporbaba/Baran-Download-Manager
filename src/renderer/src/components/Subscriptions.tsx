import { useState } from 'react'
import type { FeedRule, TorrentWatch } from '@shared/types'
import { useApp } from '../state'

const blank = (): FeedRule => ({id:'feed-'+Date.now().toString(36)+'-'+Math.random().toString(36).slice(2,7),name:'',url:'',include:'',exclude:'',queueId:'main',enabled:false,interval:30})
type FeedEntry = {title:string;uri:string}
type Status = {running:boolean;blocked:boolean;seen:number;added:number;error:string}

export function Subscriptions(): React.JSX.Element | null {
  const {settings,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const rules=settings.feedRules??[]
  const [draft,setDraft]=useState<FeedRule>(blank)
  const [watch,setWatch]=useState<TorrentWatch>(()=>settings.torrentWatch??{folder:'',queueId:'main',enabled:false})
  const [entries,setEntries]=useState<FeedEntry[]>([])
  const [status,setStatus]=useState<Status>()
  const [busy,setBusy]=useState(false)
  if(!api)return null
  const field='field min-w-0 w-full px-3 py-2 text-xs'
  const queueOptions=[{id:'main',name:fa?'اصلی':'Main'},...(settings.queueRules??[])]
  const queue=(value:string,onChange:(v:string)=>void)=><select className={field} value={value} onChange={e=>onChange(e.target.value)}>{queueOptions.map(q=><option key={q.id} value={q.id}>{q.name}</option>)}</select>
  async function run(work:()=>Promise<void>):Promise<void>{
    setBusy(true);try{await work();setStatus(await api!('subscriptionStatus') as Status)}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}
  }
  const save=(next:FeedRule[])=>run(async()=>{await api('feedRulesSave',{rules:next});pushToast('success',fa?'قواعد RSS ذخیره شد.':'Feed rules saved.')})
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'اشتراک RSS/Atom و پوشهٔ تورنت':'RSS/Atom subscriptions and torrent watch'}</h3>
    <p className="text-xs leading-6 text-muted">{fa?'پیش‌نمایش، دانلود را آغاز نمی‌کند. دریافت خودکار فقط پس از فعال‌سازی قاعده با عبارت جست‌وجو یا فعال‌سازی پوشه انجام می‌شود. در حالت پراکسی یا اتصال اجباری به شبکه، دریافت خودکار متوقف است. تنها محتوای مجاز خود را انتخاب کنید.':'Preview does not start downloads. Automatic additions require an explicitly enabled rule with an include phrase, or an enabled watch folder. Automation is blocked in proxy or bound-network mode. Select only authorized content.'}</p>
    {rules.map(r=><div key={r.id} className="flex flex-wrap gap-2 items-center border-b border-line py-2"><strong className="flex-1">{r.name}</strong><span>{r.interval} min</span><button className="btn btn-ghost" onClick={()=>{setDraft({...r});setEntries([])}}>{fa?'ویرایش':'Edit'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void save(rules.map(x=>x.id===r.id?{...x,enabled:!x.enabled}:x))}>{r.enabled?(fa?'توقف':'Disable'):(fa?'فعال‌سازی':'Enable')}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void save(rules.filter(x=>x.id!==r.id))}>{fa?'حذف قاعده':'Remove rule'}</button></div>)}
    <div className="grid gap-2">
      <input className={field} aria-label={fa?'نام اشتراک':'Feed name'} placeholder={fa?'نام اشتراک':'Feed name'} value={draft.name} onChange={e=>setDraft({...draft,name:e.target.value})}/>
      <input dir="ltr" className={field} aria-label="RSS/Atom URL" placeholder="https://example.com/feed.xml" value={draft.url} onChange={e=>{setDraft({...draft,url:e.target.value});setEntries([])}}/>
      <div className="grid grid-cols-2 gap-2"><input className={field} aria-label={fa?'عبارت لازم':'Include phrase'} placeholder={fa?'عبارت لازم برای دریافت خودکار':'Required include phrase'} value={draft.include} onChange={e=>setDraft({...draft,include:e.target.value})}/><input className={field} aria-label={fa?'عبارت حذف':'Exclude phrase'} placeholder={fa?'عبارت حذف':'Exclude phrase'} value={draft.exclude} onChange={e=>setDraft({...draft,exclude:e.target.value})}/></div>
      <label>{fa?'صف مقصد':'Destination queue'}{queue(draft.queueId,v=>setDraft({...draft,queueId:v}))}</label>
      <label>{fa?'فاصله بررسی (دقیقه)':'Poll interval (minutes)'}<input className={field} type="number" min={15} max={1440} value={draft.interval} onChange={e=>setDraft({...draft,interval:Number(e.target.value)})}/></label>
      <label className="flex items-center gap-2"><input type="checkbox" checked={draft.enabled} onChange={e=>setDraft({...draft,enabled:e.target.checked})}/>{fa?'دریافت خودکار موارد منطبق':'Automatically queue matching entries'}</label>
      <div className="flex flex-wrap gap-2"><button className="btn btn-ghost" disabled={busy||!draft.url} onClick={()=>void run(async()=>setEntries(await api('feedPreview',{url:draft.url}) as FeedEntry[]))}>{fa?'پیش‌نمایش':'Preview'}</button><button className="btn btn-primary" disabled={busy||!draft.name.trim()||!draft.url.trim()||(draft.enabled&&!draft.include.trim())} onClick={()=>void save([...rules.filter(r=>r.id!==draft.id),draft])}>{fa?'ذخیره قاعده':'Save rule'}</button><button className="btn btn-ghost" onClick={()=>{setDraft(blank());setEntries([])}}>{fa?'قاعده جدید':'New rule'}</button></div>
      {entries.length>0&&<div className="max-h-56 overflow-auto">{entries.map(e=><div key={e.uri} className="flex gap-2 items-center py-1"><span className="flex-1 break-all">{e.title}</span><button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{await window.pulse.addTorrent({uri:e.uri,name:e.title,queueId:draft.queueId});pushToast('success',fa?'به صف افزوده شد.':'Queued.')})}>{fa?'افزودن':'Queue'}</button></div>)}</div>}
    </div>
    <div className="space-y-2 border-t border-line pt-3">
      <strong>{fa?'پایش پوشه محلی':'Local watch folder'}</strong>
      <input dir="ltr" className={field} aria-label={fa?'مسیر پوشه تورنت':'Torrent folder path'} placeholder="D:\Torrents\Incoming" value={watch.folder} onChange={e=>setWatch({...watch,folder:e.target.value})}/>
      <label>{fa?'صف مقصد':'Destination queue'}{queue(watch.queueId,v=>setWatch({...watch,queueId:v}))}</label>
      <label className="flex items-center gap-2"><input type="checkbox" checked={watch.enabled} onChange={e=>setWatch({...watch,enabled:e.target.checked})}/>{fa?'فعال‌سازی دریافت فایل‌های torrent. جدید':'Enable automatic .torrent import'}</label>
      <p className="text-xs text-muted">{fa?'فقط پوشه انتخابی، بدون زیرپوشه؛ فایل اصلی حذف نمی‌شود.':'Selected folder only, no recursion; source files are never deleted.'}</p>
      <button className="btn btn-primary" disabled={busy||(watch.enabled&&!watch.folder.trim())} onClick={()=>void run(async()=>{await api('torrentWatchSave',watch);pushToast('success',fa?'پوشه ذخیره شد.':'Watch saved.')})}>{fa?'ذخیره پوشه':'Save watch'}</button>
    </div>
    <div className="flex flex-wrap gap-2"><button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{await api('subscriptionScan')})}>{fa?'بررسی اکنون':'Scan now'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{})}>{fa?'وضعیت':'Status'}</button></div>
    {status&&<p className="text-xs text-muted">{fa?'ثبت‌های یکتا':'Seen torrents'}: {status.seen} · {fa?'افزوده‌شده در نشست':'Added this session'}: {status.added} {status.blocked&&(fa?'· دریافت خودکار مسدود است':'· Automation blocked')} {status.error}</p>}
  </section>
}
