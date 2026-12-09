import { useState } from 'react'
import { useApp } from '../state'
interface RpcStatus {running:boolean;url:string;secret:string;error:string}
export function RpcSettings():React.JSX.Element|null{
  const {settings,pushToast}=useApp()
  const fa=settings.language==='fa',api=window.pulse.connected
  const [port,setPort]=useState(6800)
  const [status,setStatus]=useState<RpcStatus>()
  const [busy,setBusy]=useState(false)
  const [show,setShow]=useState(false)
  if(!api)return null
  async function run(action:string,value?:unknown):Promise<void>{
    setBusy(true);setShow(false)
    try{setStatus(await api!(action,value) as RpcStatus)}catch(e){pushToast('error',(e as Error).message)}finally{setBusy(false)}
  }
  return <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
    <h3 className="font-semibold">{fa?'سازگاری RPC با aria2 (محلی)':'Local aria2-compatible RPC'}</h3>
    <p className="text-xs text-muted">{fa?'اختیاری و فقط روی 127.0.0.1. توکن جداگانه لازم است؛ به شبکه محلی یا اینترنت منتشر نکنید. مشاهده، افزودن HTTP/تورنت و توقف/ادامه پشتیبانی می‌شوند. حذف، تنظیم دلخواه، WebSocket و همه متدهای aria2 پشتیبانی نمی‌شوند.':'Optional, loopback only. A separate token is required; do not expose this port to the LAN or internet. List/status, HTTP/torrent add and pause/resume are supported. Deletion, arbitrary options, WebSocket and full aria2 compatibility are not supported.'}</p>
    <label className="flex items-center gap-2">{fa?'پورت':'Port'}<input type="number" min={1024} max={65535} value={port} onChange={e=>setPort(Number(e.target.value))} dir="ltr" className="field px-2 py-1 w-28"/></label>
    <div className="flex flex-wrap gap-2"><button className="btn btn-primary" disabled={busy||port<1024||port>65535} onClick={()=>void run('rpcConfigure',{enabled:true,port})}>{fa?'فعال‌سازی':'Enable'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void run('rpcConfigure',{enabled:false,port})}>{fa?'غیرفعال‌سازی':'Disable'}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void run('rpcStatus')}>{fa?'وضعیت':'Status'}</button><button className="btn btn-ghost" disabled={busy||!status?.running} onClick={()=>void run('rpcConfigure',{enabled:true,port,rotate:true})}>{fa?'تعویض توکن':'Rotate token'}</button></div>
    {status&&<div className="space-y-2 text-xs"><p>{status.running?(fa?'فعال':'Running'):(fa?'غیرفعال':'Stopped')} {status.error}</p>{status.running&&<><p dir="ltr" className="break-all">{status.url}</p><button className="btn btn-ghost" onClick={()=>setShow(v=>!v)}>{show?(fa?'پنهان‌کردن توکن':'Hide token'):(fa?'نمایش توکن':'Show token')}</button>{show&&<input className="field w-full px-2 py-1" readOnly dir="ltr" aria-label="RPC secret" value={status.secret}/>}</>}</div>}
  </section>
}
