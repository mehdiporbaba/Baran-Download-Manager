import { useState } from 'react'
import type { SiteRule } from '@shared/types'
import { useApp } from '../state'

const blank: SiteRule={origin:'',maxConnections:0,userAgent:'',accept:'',acceptLanguage:'',referer:'',proxy:''}
interface Budget {periods:string[];used:number[];limits:number[];exhausted:boolean;invalid:boolean}
export function NetworkPolicies():React.JSX.Element|null{
  const {settings,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const rules=settings.siteRules??[]
  const [draft,setDraft]=useState<SiteRule>({...blank})
  const [editing,setEditing]=useState('')
  const [busy,setBusy]=useState(false)
  const [budget,setBudget]=useState<Budget>()
  const field='field min-w-0 w-full px-2 py-2 text-xs'
  if(!api)return null
  const refresh=async():Promise<void>=>{try{setBudget(await api('dataBudget') as Budget)}catch(e){pushToast('error',(e as Error).message)}}
  const save=async(next:SiteRule[]):Promise<void>=>{setBusy(true);try{await api('siteRulesSave',{rules:next});setDraft({...blank});setEditing('');pushToast('success',fa?'قواعد ذخیره شد.':'Site rules saved.')}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}}
  const labels=fa?['مبدأ دقیق','User-Agent','Accept','Accept-Language','Referer','پراکسی اختیاری']:['Exact origin','User-Agent','Accept','Accept-Language','Referer','Optional proxy']
  const keys=['origin','userAgent','accept','acceptLanguage','referer','proxy'] as const
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'سهمیه و قواعد سایت':'Data budgets and site rules'}</h3>
    <button className="btn btn-ghost" onClick={()=>void refresh()}>{fa?'مشاهده مصرف HTTP':'Refresh HTTP usage'}</button>
    {budget&&<div role="status" className="space-y-1 text-xs">{budget.used.map((value,i)=><p key={i}>{(fa?['روزانه','هفتگی','ماهانه']:['Daily','Weekly','Monthly'])[i]}: {(value/1048576).toFixed(2)} MiB / {budget.limits[i]?(budget.limits[i]/1048576).toFixed(2)+' MiB':(fa?'نامحدود':'Unlimited')}</p>)}{budget.exhausted&&<p className="text-warn">{fa?'سهمیه تمام شده است.':'Budget reached.'}</p>}{budget.invalid&&<p className="text-bad">{fa?'فایل مصرف معتبر نیست؛ پشتیبان را بررسی کنید.':'Budget history is invalid; inspect the backup.'}</p>}</div>}
    <p className="text-xs text-muted">{fa?'قواعد فقط روی مبدأ دقیق HTTP(S) اعمال می‌شوند. پراکسی این بخش جایگزین VPN یا مسیرهای انتخاب‌شده نمی‌شود. سقف سایت از سقف عمومی بالاتر نمی‌رود.':'Rules apply only to an exact HTTP(S) origin. Site proxies never override VPN or selected adapter routing. The site limit cannot exceed the global limit.'}</p>
    {rules.map(rule=><div key={rule.origin} className="flex flex-wrap gap-2 items-center border-b border-line pb-2"><span className="flex-1 min-w-0 break-all" dir="ltr">{rule.origin}</span><button className="btn btn-ghost" onClick={()=>{setDraft({...rule});setEditing(rule.origin)}}>{fa?'ویرایش':'Edit'}</button><button className="btn btn-ghost text-bad" disabled={busy} onClick={()=>void save(rules.filter(x=>x.origin!==rule.origin))}>{fa?'حذف':'Remove'}</button></div>)}
    <div className="grid grid-cols-2 gap-2">{keys.map((key,i)=><label className="text-xs" key={key}>{labels[i]}<input className={field} dir="ltr" value={draft[key]} placeholder={key==='origin'?'https://example.com':undefined} onChange={e=>setDraft(d=>({...d,[key]:e.target.value}))}/></label>)}<label className="text-xs">{fa?'سقف اتصال (۰ = پیش‌فرض)':'Connection limit (0 = default)'}<input type="number" min={0} max={64} className={field} value={draft.maxConnections} onChange={e=>setDraft(d=>({...d,maxConnections:Number(e.target.value)}))}/></label></div>
    <div className="flex gap-2"><button className="btn btn-primary" disabled={busy||!draft.origin.trim()} onClick={()=>void save([...rules.filter(x=>x.origin!==editing),draft])}>{fa?'ذخیره قاعده':'Save rule'}</button><button className="btn btn-ghost" onClick={()=>{setDraft({...blank});setEditing('')}}>{fa?'قاعده جدید':'New rule'}</button></div>
  </section>
}
