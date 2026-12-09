import { useEffect, useState } from 'react'
import { useApp } from '../state'
import { QueueManager } from './QueueManager'
import { NetworkPolicies } from './NetworkPolicies'
import { ArchiveWorkbench } from './ArchiveWorkbench'
import { Subscriptions } from './Subscriptions'
import { RpcSettings } from './RpcSettings'
import { PortableTools } from './PortableTools'
import { PublicGallery } from './PublicGallery'
import { RepositoryTools } from './RepositoryTools'
import { DebridDeviceLogin } from './DebridDeviceLogin'

type FusionProfile = { id: string; name: string; color: string; speedLimit: number }
type FusionStat = FusionProfile & { bytes: number; speed: number; active: number; up: boolean }
interface Status {
  debridConfigured: boolean
  providers: Array<{ id: string; configured: boolean; pending: { id: string } | null }>
  mobile: { running: boolean; url: string; token: string; addresses: string[]; tls?:boolean; fingerprint?:string; devices?:Array<{id:string;name:string;scope:string;expiresAt:number}> }
  interfaces: Array<{ id: string; name: string; up: boolean; addresses: string[] }>
  vpnInterfaceId: string
  fusionRoutes?: FusionProfile[]
  fusionStats?: FusionStat[]
  torrentRouting?: { required: boolean; pinned: boolean; active: boolean; routeCount: number; error: string | null }
  wakeEnabled: boolean
  wakeError: string
  nextWake: number
}

export function ConnectedServices(): React.JSX.Element {
  const { settings, pushToast } = useApp()
  const fa = settings.language === 'fa'
  const [status, setStatus] = useState<Status>()
  const [busy, setBusy] = useState(false)
  const [token, setToken] = useState('')
  const [link, setLink] = useState('')
  const [address, setAddress] = useState('')
  const [certificateThumbprint,setCertificateThumbprint]=useState(''),[allowHttp,setAllowHttp]=useState(false)
  const [deviceName,setDeviceName]=useState(''),[deviceScope,setDeviceScope]=useState('read'),[deviceMinutes,setDeviceMinutes]=useState(60),[newDeviceToken,setNewDeviceToken]=useState('')
  const [vpn, setVpn] = useState('')
  const [fusion,setFusion] = useState<FusionProfile[]>([])
  const [account, setAccount] = useState('')
  const [provider, setProvider] = useState('real-debrid')
  const providers = { 'real-debrid': ['Real-Debrid', 'https://real-debrid.com/apitoken'], alldebrid: ['AllDebrid', 'https://alldebrid.com/apikeys/'], premiumize: ['Premiumize', 'https://www.premiumize.me/account'], torbox: ['TorBox', 'https://torbox.app/settings'], 'mega-debrid': ['Mega-Debrid', 'https://www.mega-debrid.eu/index.php?page=api'] } as const
  const api = window.pulse.connected
  async function refresh(): Promise<void> {
    if (!api) return
    const value = await api('status') as Status
    setStatus(value)
    setVpn(value.vpnInterfaceId)
    setFusion(value.fusionRoutes ?? [])
    setAddress(previous => previous || value.mobile.addresses[0] || '')
  }
  useEffect(() => { void refresh().catch(error => pushToast('error', error.message)) }, [])
  async function run(work: () => Promise<void>): Promise<void> {
    setBusy(true)
    try { await work(); await refresh() } catch (error) { pushToast('error', (error as Error).message) } finally { setBusy(false) }
  }
  if (!api) return <p>{fa ? 'این امکانات به نسخهٔ Native باران نیاز دارند.' : 'These services require the native Windows build.'}</p>
  if (!status) return <p>{fa ? 'در حال دریافت وضعیت…' : 'Loading services…'}</p>
  const box = 'space-y-3 rounded-xl border border-line bg-panel/50 p-4'
  const input = 'field w-full min-w-0 px-3 py-2 text-[12px]'
  const selected = status.providers?.find(item => item.id === provider)
  const configured = selected?.configured ?? (provider === 'real-debrid' && status.debridConfigured)
  const providerInfo = providers[provider as keyof typeof providers]
  return <div className="space-y-5 text-[12px] leading-7">
    <p className="text-muted">{fa ? 'دکمه‌های این صفحه تغییرات را همان لحظه اعمال می‌کنند.' : 'Buttons on this page apply changes immediately.'}</p>
    <QueueManager />
    <NetworkPolicies />
    <ArchiveWorkbench />
    <Subscriptions />
    <RpcSettings />
    <PortableTools />
    <PublicGallery />
    <RepositoryTools />
    <section className={box}>
      <h3 className="font-semibold text-ink">Debrid</h3>
      {provider === 'real-debrid' && <DebridDeviceLogin onConnected={refresh} refreshKey={status} />}
      <label className="block">{fa ? 'سرویس حساب' : 'Account provider'}<select className={input} disabled={busy} value={provider} onChange={event => { setProvider(event.target.value); setToken(''); setAccount(''); setLink('') }}>{Object.entries(providers).map(([id, info]) => <option key={id} value={id}>{info[0]}</option>)}</select></label>
      <p className="text-muted">{fa ? 'توکن حساب خودت را ذخیره کن؛ فایل‌های تولیدشده برای انتخاب وارد لینک‌گیر می‌شوند. تولید لینک، نشانی را به سرویس انتخابی می‌فرستد و ممکن است سهمیه مصرف کند. باران خرید یا اشتراک ایجاد نمی‌کند.' : 'Use your own account token. Resolved files go to Link Grabber for selection. Generating sends the source URL to the selected provider and may consume account quota. Baran does not purchase a subscription.'}</p>
      <button className="text-brand underline" type="button" onClick={() => void window.pulse.openExternal(providerInfo[1])}>{fa ? `دریافت توکن از حساب ${providerInfo[0]}` : `Get your ${providerInfo[0]} token`}</button>
      <label className="block">{fa ? 'توکن API' : 'API token'}<input aria-label={`${providerInfo[0]} token`} className={input} type="password" autoComplete="off" dir="ltr" placeholder={configured ? '••••••••' : ''} value={token} onChange={event => setToken(event.target.value)} /></label>
      <div className="flex flex-wrap gap-2">
        <button className="btn btn-primary" disabled={busy || !token.trim()} onClick={() => void run(async () => { await api('debridSave', { provider, token }); setToken('') })}>{fa ? 'ذخیرهٔ توکن' : 'Save token'}</button>
        <button className="btn btn-ghost" disabled={busy || !configured} onClick={() => void run(async () => { const user = await api('debridAccount', { provider }) as { username: string; type: string }; setAccount(`${user.username} · ${user.type}`) })}>{fa ? 'آزمایش حساب' : 'Test account'}</button>
        <button className="btn btn-ghost" disabled={busy || !configured} onClick={() => void run(async () => { await api('debridSave', { provider, token: '' }); setToken(''); setAccount('') })}>{fa ? 'حذف توکن' : 'Remove token'}</button>
      </div>
      {account && <p>{account}</p>}
      <label className="block">{fa ? 'لینک مبدأ' : 'Source URL'}<input className={input} dir="ltr" type="url" value={link} placeholder="https://host.example/file" onChange={event => setLink(event.target.value)} /></label>
      <button className="btn btn-primary" disabled={busy || !configured || !link.trim() || Boolean(selected?.pending)} onClick={() => void run(async () => { const result = await api('debridCollect', { provider, url: link }) as { pending: boolean; added: number }; setLink(''); pushToast('success', result.pending ? (fa ? 'در سرویس در حال آماده‌سازی است؛ دکمهٔ بررسی را بزن.' : 'Provider is preparing the file; use Check pending job.') : (fa ? `${result.added} فایل به لینک‌گیر اضافه شد.` : `${result.added} files added to Link Grabber.`)) })}>{busy ? (fa ? 'در حال پردازش…' : 'Working…') : (fa ? 'تولید لینک و افزودن به لینک‌گیر' : 'Generate links into Link Grabber')}</button>
      {selected?.pending && <div role="status" className="space-y-2"><p>{fa ? 'یک درخواست در سرویس در حال آماده‌سازی است؛ با بستن برنامه از بین نمی‌رود.' : 'A provider job is pending; it is retained when Baran closes.'}</p><button className="btn btn-ghost" disabled={busy} onClick={() => void run(async () => { const result = await api('debridCollect', { provider, checkPending: true }) as { pending: boolean; added: number }; pushToast('info', result.pending ? (fa ? 'هنوز آماده نیست.' : 'Still preparing.') : (fa ? `${result.added} فایل اضافه شد.` : `${result.added} files added.`)) })}>{fa ? 'بررسی درخواست آماده‌سازی' : 'Check pending job'}</button><button className="btn btn-ghost" disabled={busy} onClick={() => void run(async () => { await api('debridForget', { provider }) })}>{fa ? 'حذف پیگیری محلی' : 'Forget local tracking'}</button><p className="text-faint">{fa ? 'حذف پیگیری فقط رکورد باران را پاک می‌کند؛ کار سرویس ابری ادامه دارد و حذف نمی‌شود.' : 'Forgetting removes only Baran’s tracking record; the cloud job continues and is not deleted.'}</p></div>}
      <p className="text-faint">{fa ? 'توکن با رمزگذاری حساب ویندوز ذخیره می‌شود؛ در خروجی صف یا صفحهٔ موبایل نمایش داده نمی‌شود.' : 'The token is encrypted for your Windows account; queue snapshots and mobile control never contain it.'}</p>
    </section>
    <section className={box}>
      <h3 className="font-semibold">{fa ? 'کنترل از موبایل در شبکهٔ محلی' : 'Mobile control on your LAN'}</h3>
      <p className="text-muted">{fa?'HTTPS با گواهی سرورِ معتبر نصب‌شده در حساب فعلی ویندوز. گوشی باید نام یا IP گواهی را معتبر بداند؛ هش را نیز بررسی کن. باران اعتماد گواهی، فایروال یا مسیریابی را تغییر نمی‌دهد. HTTP فقط با تأیید صریح روی شبکهٔ خصوصی قابل اعتماد.':'HTTPS uses a valid server certificate installed for the current Windows user. Your phone must trust the certificate and match its hostname/IP; verify the fingerprint. Baran changes no trust store, firewall or routing. Legacy HTTP requires explicit consent.'}</p>
      {!status.mobile.running ? <>
        <select className={input} aria-label="Mobile bind address" value={address} onChange={event => setAddress(event.target.value)}><option value="">{fa?'انتخاب IP خصوصی':'Choose private IP'}</option>{status.mobile.addresses.map(ip=><option key={ip}>{ip}</option>)}</select>
        <label>{fa?'اثر انگشت SHA-1 گواهی در Current User / Personal':'Certificate thumbprint (Current User / Personal)'}<input className={input} dir="ltr" value={certificateThumbprint} onChange={e=>setCertificateThumbprint(e.target.value)}/></label>
        <label className="flex items-center gap-2"><input type="checkbox" checked={allowHttp} onChange={e=>setAllowHttp(e.target.checked)}/>{fa?'در صورت نبود گواهی، HTTP بدون رمزگذاری را صریحاً می‌پذیرم.':'Explicitly permit unencrypted legacy HTTP if no certificate is selected.'}</label>
        <button className="btn btn-primary" disabled={busy||!address||(!certificateThumbprint.trim()&&!allowHttp)} onClick={()=>void run(async()=>{await api('mobileStart',{address,certificateThumbprint:certificateThumbprint.trim(),allowHttp});setNewDeviceToken('')})}>{fa?'فعال‌سازی کنترل موبایل':'Enable mobile control'}</button>
      </>:<>
        <p dir="ltr" className="select-text break-all text-brand">{status.mobile.url}</p>
        <p>{status.mobile.tls?'TLS 1.2':'HTTP · '+(fa?'بدون رمزگذاری':'unencrypted')}</p>
        {status.mobile.tls&&<p dir="ltr" className="break-all">SHA-256: {status.mobile.fingerprint}</p>}
        {status.mobile.token&&<label className="block">{fa?'کد دستگاه اصلی (۸ ساعت)':'Primary pairing token (8 hours)'}<input className={input} dir="ltr" readOnly value={status.mobile.token} onFocus={e=>e.target.select()}/></label>}
        {status.mobile.devices?.map(device=><div key={device.id} className="flex flex-wrap gap-2 items-center"><span dir="auto">{device.name} · {device.scope} · {new Date(device.expiresAt).toLocaleString()}</span><button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{await api('mobileDeviceRevoke',{id:device.id});setNewDeviceToken('')})}>{fa?'ابطال دستگاه':'Revoke'}</button></div>)}
        <input aria-label={fa?'نام دستگاه':'Device name'} className={input} value={deviceName} maxLength={60} onChange={e=>setDeviceName(e.target.value)}/>
        <select aria-label={fa?'مجوز دستگاه':'Device scope'} className={input} value={deviceScope} onChange={e=>setDeviceScope(e.target.value)}><option value="read">{fa?'فقط مشاهده':'Read only'}</option><option value="review">{fa?'مشاهده و ارسال لینک':'Read and collect'}</option><option value="control">{fa?'کنترل صف':'Queue control'}</option></select>
        <label>{fa?'مدت اعتبار (دقیقه)':'Expiry (minutes)'}<input type="number" min={1} max={1440} value={deviceMinutes} onChange={e=>setDeviceMinutes(Number(e.target.value))} className={input}/></label>
        <button className="btn btn-ghost" disabled={busy||!deviceName.trim()||deviceMinutes<1||deviceMinutes>1440} onClick={()=>void run(async()=>{const device=await api('mobileDeviceAdd',{name:deviceName.trim(),scope:deviceScope,minutes:deviceMinutes}) as {token:string};setNewDeviceToken(device.token);setDeviceName('')})}>{fa?'ایجاد کد دستگاه':'Create device token'}</button>
        {newDeviceToken&&<label>{fa?'کد جدید (فقط این نمایش)':'New token (shown once)'}<input className={input} dir="ltr" readOnly value={newDeviceToken} onFocus={e=>e.target.select()}/><button className="btn btn-ghost" onClick={()=>setNewDeviceToken('')}>{fa?'پنهان‌کردن':'Hide'}</button></label>}
        <button className="btn btn-ghost" disabled={busy} onClick={()=>void run(async()=>{await api('mobileStop');setNewDeviceToken('')})}>{fa?'توقف و ابطال همه کدها':'Stop and revoke all tokens'}</button>
      </>}
    </section>
    <section className={box}>
      <h3 className="font-semibold">{fa ? 'بیدارکردن ویندوز برای دانلود زمان‌بندی‌شده' : 'Wake Windows for scheduled downloads'}</h3>
      <p className="text-muted">{fa ? 'با فعال‌سازی، یک تسک برای نزدیک‌ترین دانلود آینده در Windows Task Scheduler ثبت می‌شود و باران را اجرا می‌کند. نیازمند واردبودن حساب ویندوز و پشتیبانی سخت‌افزار و Wake timers است؛ کامپیوتر خاموش را روشن نمی‌کند.' : 'Opt in to register a Windows task for the next queued schedule and launch Baran. Requires a signed-in Windows session, supported hardware and allowed wake timers. It cannot power on a shut-down computer.'}</p>
      <button className="btn btn-primary" disabled={busy} onClick={() => void run(async () => { await api('wake', { enabled: !status.wakeEnabled }) })}>{status.wakeEnabled ? (fa ? 'غیرفعال‌کردن و حذف تسک' : 'Disable and remove task') : (fa ? 'فعال‌کردن Wake timer' : 'Enable wake task')}</button>
      {status.nextWake > 0 && <p>{fa ? 'نزدیک‌ترین زمان: ' : 'Next schedule: '}{new Date(status.nextWake).toLocaleString(fa ? 'fa-IR' : 'en-US')}</p>}
      {status.wakeError && <p role="alert" className="text-warn">{status.wakeError}</p>}
    </section>
    <section className={box}>
      <h3 className="font-semibold">{fa ? 'ترکیب چند اتصال اینترنت — آزمایشی' : 'Multi-network HTTP — experimental'}</h3>
      <p className="text-muted">{fa ? 'شبکه‌های IPv4 مستقل را انتخاب کن. بلوک‌های فایل HTTP بین مسیرهای تأییدشده تقسیم می‌شوند؛ با قطع مسیر، برنامه به اینترنت انتخاب‌نشده برنمی‌گردد. تغییر تنظیمات دانلودهای فعال را متوقف می‌کند؛ برای ادامه آن‌ها را Resume کن. رسانه در حالت چند شبکه غیرفعال است. اینترنت یک مودم از دو کارت شبکه دوبرابر نمی‌شود و مصرف اینترنت موبایل ممکن است هزینه داشته باشد.' : 'Select independent IPv4 networks. HTTP file blocks use verified selected routes without falling back to an unselected network. Applying settings pauses active downloads; resume them afterward. Media is unavailable in multi-network mode. Two adapters on one uplink do not double bandwidth; mobile data may cost money.'}</p>
      <p className="text-muted">{status.torrentRouting?.pinned ? (fa ? 'تورنت نیز از همین شبکه‌های انتخابی استفاده می‌کند: اتصال‌های همتا بین مسیرها تقسیم می‌شوند؛ DNS به رابط انتخابی متصل است و UDP، DHT و اتصال ورودی از مسیر اول استفاده می‌کنند. با تغییر یا قطع رابط، تورنت متوقف می‌شود. سقف و آمار هر شبکه در این صفحه مربوط به HTTP است؛ سقف دریافت و ارسال تورنت جدا تنظیم می‌شود.' : 'Torrents also use these selected networks: peer TCP connections are distributed across routes, DNS is bound to the selected adapter, and UDP, DHT and incoming connections use the first route. An adapter change or loss stops the torrent. Per-network limits and statistics here cover HTTP; torrent download and upload limits are configured separately.') : (fa ? 'این نسخه موتور تورنتِ محدودشده به رابط شبکه را ندارد؛ تا زمانی که شبکهٔ خاصی انتخاب شده باشد، تورنت شروع نمی‌شود.' : 'This build does not include the verified interface-bound torrent engine. Torrents cannot start while selected-network binding is enabled.')}</p>
      {status.torrentRouting?.active && <p role="status" className="text-brand">{fa ? `تورنت به ${status.torrentRouting.routeCount} مسیر انتخابی متصل است.` : `Torrent engine is bound to ${status.torrentRouting.routeCount} selected route(s).`}</p>}
      {status.torrentRouting?.error && <p role="alert" className="text-warn" dir="auto">{status.torrentRouting.error}</p>}
      {status.interfaces.map(nic=>{const selected=fusion.find(p=>p.id===nic.id);const stat=status.fusionStats?.find(p=>p.id===nic.id);return <div key={nic.id} className="space-y-2 border-b border-line pb-3">
        <label className="flex items-center gap-2"><input type="checkbox" checked={Boolean(selected)} disabled={busy||(!selected&&fusion.length>=8)} onChange={e=>setFusion(previous=>e.target.checked?[...previous,{id:nic.id,name:nic.name,color:"#2563eb",speedLimit:0}]:previous.filter(p=>p.id!==nic.id))}/><span>{nic.name} · {nic.up?nic.addresses.join(", "):"offline"}</span></label>
        {selected&&<div className="grid grid-cols-3 gap-2"><input className={input} aria-label={fa?"نام شبکه":"Network name"} value={selected.name} onChange={e=>setFusion(previous=>previous.map(p=>p.id===nic.id?{...p,name:e.target.value}:p))}/><input aria-label={fa?"رنگ شبکه":"Network color"} type="color" value={selected.color} onChange={e=>setFusion(previous=>previous.map(p=>p.id===nic.id?{...p,color:e.target.value}:p))}/><label className="text-xs">{fa?"سقف KiB/s":"Cap KiB/s"}<input type="number" min={0} step={1} className={input} dir="ltr" value={selected.speedLimit/1024} onChange={e=>setFusion(previous=>previous.map(p=>p.id===nic.id?{...p,speedLimit:Math.max(0,Math.floor(Number(e.target.value)||0))*1024}:p))}/></label></div>}
        {stat&&<p className="text-xs text-muted" dir="ltr">{(stat.bytes/1048576).toFixed(2)} MiB · {(stat.speed/1024).toFixed(1)} KiB/s · {stat.active} connections</p>}
      </div>})}
      <div className="flex flex-wrap gap-2"><button className="btn btn-primary" disabled={busy||Boolean(status.vpnInterfaceId)&&fusion.length>0} onClick={()=>void run(async()=>{await api("fusion",{routes:fusion})})}>{fa?"اعمال مسیرهای انتخابی":"Apply selected routes"}</button><button className="btn btn-ghost" disabled={busy} onClick={()=>void api("fusionStats").then(value=>setStatus(previous=>previous?{...previous,fusionStats:value as FusionStat[]}:previous)).catch(error=>pushToast("error",error.message))}>{fa?"تازه‌سازی آمار":"Refresh statistics"}</button></div>
    </section>
    <section className={box}>
      <h3 className="font-semibold">{fa ? 'اتصال اجباری به رابط شبکه یا VPN — آزمایشی' : 'Selected interface or VPN binding — experimental'}</h3>
      <p className="text-muted">{fa ? 'HTTP، DNS و دریافت رسانه فقط از IPv4 رابط انتخابی عبور می‌کنند و با قطع آن مسیر جایگزین ندارند. پردازش رسانه روی فایل محلی انجام می‌شود. اتصال اجباری تورنت به موتور پشتیبانی‌شدهٔ همین نسخه نیاز دارد؛ وضعیت آن در بخش بالا نمایش داده می‌شود. این تنظیم فقط بر ترافیک تحت مدیریت باران اثر دارد. تغییر مسیر، دانلودهای جاری را متوقف و حالت پراکسی را مستقیم می‌کند.' : 'HTTP, DNS and media downloads use only the selected IPv4 interface without fallback; media postprocessing uses local files. Bound torrents require the supported engine in this build; its status appears above. This setting covers traffic managed by Baran. Changing the binding pauses transfers and selects Direct proxy mode.'}</p>
      <select className={input} aria-label="VPN interface" value={vpn} onChange={event => setVpn(event.target.value)}><option value="">{fa ? 'بدون اتصال اجباری' : 'No interface binding'}</option>{status.interfaces.map(nic => <option key={nic.id} value={nic.id}>{nic.name} · {nic.up ? nic.addresses.join(', ') : 'offline'}</option>)}</select>
      <button className="btn btn-primary" disabled={busy || vpn === status.vpnInterfaceId} onClick={() => void run(async () => { await api('vpn', { id: vpn }) })}>{fa ? 'اعمال مسیر اتصال' : 'Apply interface binding'}</button>
    </section>
  </div>
}
