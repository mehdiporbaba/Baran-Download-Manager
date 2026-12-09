import { useEffect,useState } from 'react'
import type { QueueRule } from '@shared/types'
import { useApp } from '../state'

const main:QueueRule={id:'main',name:'Main',enabled:true,maxActive:10,daysMask:127,startMinute:0,endMinute:0}
const clock=(m:number):string=>String(Math.floor(m/60)).padStart(2,'0')+':'+String(m%60).padStart(2,'0')
const minute=(v:string):number=>{const [h,m]=v.split(':').map(Number);return h*60+m}
export function QueueSettings():React.JSX.Element {
  const {settings,tasks,lang,pushToast}=useApp()
  const fa=lang==='fa'
  const [queues,setQueues]=useState<QueueRule[]>(settings.downloadQueues??[main])
  const [busy,setBusy]=useState(false)
  useEffect(()=>{setQueues(settings.downloadQueues??[main])},[settings.downloadQueues])
  const update=(id:string,patch:Partial<QueueRule>):void=>setQueues(previous=>previous.map(q=>q.id===id?{...q,...patch}:q))
  const save=async():Promise<void>=>{
    if(!window.pulse.connected)return
    setBusy(true)
    try {const result=await window.pulse.connected('queueSettings',{queues}) as QueueRule[];setQueues(result);pushToast('success',fa?'صف‌ها ذخیره شدند.':'Queues saved.')}
    catch(error){pushToast('error',(error as Error).message)}finally{setBusy(false)}
  }
  if(!window.pulse.connected)return <p>{fa?'نیازمند نسخه بومی باران':'Requires native Baran'}</p>
  return <section className="space-y-3">
    <p className="text-xs leading-6 text-muted">{fa?'سقف هر صف در کنار سقف کلی برنامه اعمال می‌شود. بازه زمانی بر اساس ساعت محلی ویندوز فقط شروع کار جدید را محدود می‌کند؛ دانلود فعال قطع نمی‌شود. ابتدا کارهای صف را جابه‌جا کنید، سپس صف را حذف کنید.':'Each queue shares the global concurrency limit. Local-time windows restrict new starts, not active transfers. Move a queue’s tasks before deleting it.'}</p>
    {queues.map(q=><div key={q.id} className="rounded-xl border border-line p-3 space-y-3 text-xs">
      <div className="flex items-center gap-2">
        <input aria-label={fa?'نام صف':'Queue name'} className="field min-w-0 flex-1 px-2 py-1" dir="auto" value={q.name} onChange={e=>update(q.id,{name:e.target.value})}/>
        <label className="flex gap-1 items-center"><input type="checkbox" checked={q.enabled} onChange={e=>update(q.id,{enabled:e.target.checked})}/>{fa?'شروع خودکار':'Enabled'}</label>
        {q.id!=='main'&&<button type="button" className="btn btn-ghost text-bad" disabled={tasks.some(t=>(t.queueId??'main')===q.id)} onClick={()=>setQueues(previous=>previous.filter(x=>x.id!==q.id))}>{fa?'حذف':'Delete'}</button>}
      </div>
      <label className="flex items-center gap-2">{fa?'حداکثر دانلود فعال':'Max active'}<input className="field w-20 px-2 py-1" type="number" min={1} max={10} value={q.maxActive} onChange={e=>update(q.id,{maxActive:Number(e.target.value)})}/></label>
      <div className="flex flex-wrap gap-2">{(fa?['یکشنبه','دوشنبه','سه‌شنبه','چهارشنبه','پنجشنبه','جمعه','شنبه']:['Sun','Mon','Tue','Wed','Thu','Fri','Sat']).map((day,i)=><label key={day} className="flex gap-1"><input type="checkbox" checked={Boolean(q.daysMask&(1<<i))} onChange={e=>update(q.id,{daysMask:e.target.checked?q.daysMask|(1<<i):q.daysMask&~(1<<i)})}/>{day}</label>)}</div>
      <div className="flex flex-wrap gap-3"><label>{fa?'از ساعت':'From'} <input className="field px-2 py-1" type="time" value={clock(q.startMinute)} onChange={e=>{if(e.target.value)update(q.id,{startMinute:minute(e.target.value)})}}/></label><label>{fa?'تا ساعت':'Until'} <input className="field px-2 py-1" type="time" value={clock(q.endMinute)} onChange={e=>{if(e.target.value)update(q.id,{endMinute:minute(e.target.value)})}}/></label></div>
      <p className="text-muted">{fa?'زمان شروع و پایان برابر یعنی تمام روز.':'Equal start and end mean the whole selected day.'}</p>
      <p className="text-muted">{tasks.filter(t=>(t.queueId??'main')===q.id).length} {fa?'وظیفه':'tasks'}</p>
    </div>)}
    <div className="flex flex-wrap gap-2"><button type="button" className="btn btn-ghost" disabled={busy||queues.length>=32} onClick={()=>setQueues(previous=>[...previous,{...main,id:crypto.randomUUID(),name:fa?'صف جدید':'New queue'}])}>{fa?'افزودن صف':'Add queue'}</button><button type="button" className="btn btn-primary" disabled={busy} onClick={()=>void save()}>{fa?'ذخیره صف‌ها':'Save queues'}</button></div>
  </section>
}
