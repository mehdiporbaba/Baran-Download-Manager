import { useState } from 'react'
import type { DownloadQueueRule } from '@shared/types'
import { useApp } from '../state'

const blank = (): DownloadQueueRule => ({id:'q-'+Date.now().toString(36)+'-'+Math.random().toString(36).slice(2,8),name:'',enabled:true,maxConcurrent:2,days:127,startMinute:0,endMinute:0})
const clock=(value:number):string=>String(Math.floor(value/60)).padStart(2,'0')+':'+String(value%60).padStart(2,'0')
const minute=(value:string):number=>{const [h,m]=value.split(':').map(Number);return h*60+m}

export function QueueManager(): React.JSX.Element | null {
  const {settings,tasks,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const queues=settings.queueRules??[]
  const [draft,setDraft]=useState<DownloadQueueRule>(blank)
  const [busy,setBusy]=useState(false)
  const [chosen,setChosen]=useState<string[]>([])
  const [destination,setDestination]=useState('main')
  const [priority,setPriority]=useState(0)
  async function run(action:string,value:unknown):Promise<void>{
    if(!api)return
    setBusy(true)
    try{await api(action,value);pushToast('success',fa?'تنظیم صف ذخیره شد.':'Queue updated.')}
    catch(e){pushToast('error',(e as Error).message)}
    finally{setBusy(false)}
  }
  if(!api)return null
  const field='field min-w-0 px-2 py-2 text-xs'
  const days=fa?['یکشنبه','دوشنبه','سه‌شنبه','چهارشنبه','پنجشنبه','جمعه','شنبه']:['Sun','Mon','Tue','Wed','Thu','Fri','Sat']
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'صف‌های مستقل و زمان‌بندی':'Named queues and scheduling'}</h3>
    <p className="text-xs leading-6 text-muted">{fa?'سقف کلی برنامه و سقف هر صف هم‌زمان اعمال می‌شوند. ساعت‌ها براساس منطقه زمانی ویندوز هستند؛ ساعت شروع و پایان یکسان یعنی کل روز انتخابی. بستن بازه یا توقف صف فقط دانلودهای فعال آن صف را نگه می‌دارد و بازشدن بازه آن‌ها را ادامه می‌دهد. توقف دستی به‌طور خودکار ادامه پیدا نمی‌کند.':'Global and queue limits both apply. Times use the Windows time zone; equal start and end means the selected day. Closing a window or stopping a queue holds its active tasks; reopening resumes those held tasks, not manual pauses.'}</p>
    {queues.map(q=><div key={q.id} className="flex flex-wrap items-center gap-2 border-b border-line py-2"><strong className="flex-1">{q.name}</strong><span className="text-xs text-muted">{q.maxConcurrent} · {clock(q.startMinute)}–{clock(q.endMinute)}</span><button className="btn btn-ghost" disabled={busy} onClick={()=>setDraft({...q})}>{fa?'ویرایش':'Edit'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void run('queueSave',{...q,enabled:!q.enabled})}>{q.enabled?(fa?'توقف':'Stop'):(fa?'شروع':'Start')}</button><button className="btn btn-ghost text-bad" disabled={busy||q.enabled} onClick={()=>void run('queueRemove',{id:q.id})}>{fa?'حذف صف':'Remove'}</button></div>)}
    <div className="space-y-2 rounded-lg border border-line p-3">
      <div className="flex flex-wrap gap-2"><input className={field+' flex-1'} aria-label={fa?'نام صف':'Queue name'} value={draft.name} onChange={e=>setDraft(d=>({...d,name:e.target.value}))} maxLength={64} placeholder={fa?'نام صف جدید':'Queue name'}/><button className="btn btn-ghost" onClick={()=>setDraft(blank())}>{fa?'صف جدید':'New queue'}</button></div>
      <label className="flex items-center gap-2">{fa?'حداکثر دانلود هم‌زمان':'Concurrent downloads'}<input className={field+' w-20'} type="number" min={1} max={10} value={draft.maxConcurrent} onChange={e=>setDraft(d=>({...d,maxConcurrent:Number(e.target.value)}))}/></label>
      <div className="flex flex-wrap gap-2">{days.map((day,i)=><label key={day} className="flex items-center gap-1 text-xs"><input type="checkbox" checked={Boolean(draft.days&(1<<i))} onChange={e=>setDraft(d=>({...d,days:e.target.checked?d.days|(1<<i):d.days&~(1<<i)}))}/>{day}</label>)}</div>
      <div className="flex flex-wrap gap-3"><label>{fa?'از ساعت':'From'} <input type="time" className={field} value={clock(draft.startMinute)} onChange={e=>setDraft(d=>({...d,startMinute:minute(e.target.value)}))}/></label><label>{fa?'تا ساعت':'Until'} <input type="time" className={field} value={clock(draft.endMinute)} onChange={e=>setDraft(d=>({...d,endMinute:minute(e.target.value)}))}/></label></div>
      <label className="flex items-center gap-2"><input type="checkbox" checked={draft.enabled} onChange={e=>setDraft(d=>({...d,enabled:e.target.checked}))}/>{fa?'صف فعال':'Enabled'}</label>
      <button className="btn btn-primary" disabled={busy||!draft.name.trim()||draft.days===0} onClick={()=>void run('queueSave',draft)}>{fa?'ذخیره صف':'Save queue'}</button>
    </div>
    <div className="space-y-2 rounded-lg border border-line p-3">
      <strong>{fa?'انتقال گروهی وظایف به صف':'Assign tasks to a queue'}</strong>
      <select multiple size={5} className={field+' w-full'} aria-label={fa?'وظایف':'Tasks'} value={chosen} onChange={e=>setChosen(Array.from(e.target.selectedOptions).map(o=>o.value))}>{tasks.filter(t=>!['connecting','downloading','verifying'].includes(t.status)).slice(0,500).map(t=><option key={t.id} value={t.id}>{t.name} · {queues.find(q=>q.id===t.queueId)?.name??'Main'}</option>)}</select>
      <div className="flex flex-wrap gap-2"><select className={field} value={destination} onChange={e=>setDestination(e.target.value)}><option value="main">{fa?'صف اصلی':'Main'}</option>{queues.map(q=><option key={q.id} value={q.id}>{q.name}</option>)}</select><select className={field} value={priority} onChange={e=>setPriority(Number(e.target.value))}><option value={-5}>{fa?'اولویت کم':'Low priority'}</option><option value={0}>{fa?'عادی':'Normal'}</option><option value={5}>{fa?'اولویت بالا':'High priority'}</option></select><button className="btn btn-primary" disabled={busy||!chosen.length} onClick={()=>void run('queueAssign',{ids:chosen,queueId:destination,priority})}>{fa?'اعمال':'Assign'}</button></div>
    </div>
  </section>
}
