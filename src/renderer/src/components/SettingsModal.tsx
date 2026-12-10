import { useEffect, useMemo, useState } from 'react'
import {
  Activity,
  Check,
  ChevronRight,
  Cpu,
  Download,
  ExternalLink,
  FolderOpen,
  Gauge,
  Globe2,
  Info,
  KeyRound,
  Loader2,
  Monitor,
  Network,
  Moon,
  RefreshCw,
  Settings2,
  ShieldCheck,
  Sparkles,
  Sun,
  Wrench
} from 'lucide-react'
import type { Settings } from '@shared/types'
import { useApp } from '../state'
import { Modal } from './Modal'
import { Logo, Toggle } from './primitives'
import { cn } from '../lib/format'
import { proxyConfiguration } from '@shared/network-policy'
import { ConnectedServices } from './ConnectedServices'
import { DiagnosticsExport } from './DiagnosticsExport'

type Tab = 'general' | 'speed' | 'network' | 'browsers' | 'connected' | 'appearance' | 'tools' | 'about'

export function SettingsModal(): React.JSX.Element {
  const { settingsOpen, setSettingsOpen, t, settings, stats, system, patchSettings, pushToast, refreshTools } =
    useApp()
  const [tab, setTab] = useState<Tab>('general')
  const [draft, setDraft] = useState<Partial<Settings>>({})
  const [installing, setInstalling] = useState(false)
  const [managedTool, setManagedTool] = useState('')
  const [customLimit, setCustomLimit] = useState('')
  const [browser, setBrowser] = useState<'firefox' | 'chrome' | 'edge' | 'brave' | 'vivaldi' | 'opera'>('firefox')
  const [extensionId, setExtensionId] = useState('')
  const [connectingBrowser, setConnectingBrowser] = useState(false)
  const [requirePublisherSignature, setRequirePublisherSignature] = useState(false)
  const fa = settings.language === 'fa'

  useEffect(() => {
    if (!settingsOpen) return
    setDraft({})
    setTab('general')
    setCustomLimit(
      settings.globalSpeedLimit ? String(+(settings.globalSpeedLimit / (1024 * 1024)).toFixed(2)) : ''
    )
  }, [settingsOpen])

  const merged = useMemo<Settings>(() => ({ ...settings, ...draft }), [settings, draft])

  const set = <K extends keyof Settings>(key: K, value: Settings[K]): void => {
    setDraft((prev) => ({ ...prev, [key]: value }))
  }

  const save = async (): Promise<void> => {
    try {
      proxyConfiguration(merged)
      await window.pulse.updateSettings(draft)
      pushToast('success', t.toast.settingsSaved)
      setSettingsOpen(false)
    } catch (error) { pushToast('error', (error as Error).message) }
  }

  const chooseDir = async (): Promise<void> => {
    const chosen = await window.pulse.chooseDir(merged.downloadDir)
    if (chosen) set('downloadDir', chosen)
  }

  const chooseCookies = async (): Promise<void> => {
    const chosen = await window.pulse.chooseCookiesFile()
    if (chosen) set('cookiesFile', chosen)
  }

  const installFirefox = async (): Promise<void> => {
    if (connectingBrowser || !window.pulse.installFirefoxExtension) return
    setConnectingBrowser(true)
    try {
      await window.pulse.installFirefoxExtension()
      pushToast('info', fa ? 'فایل امضاشده با فایرفاکس باز شد؛ برای تکمیل نصب، Add را در مرورگر تأیید کن.' : 'The signed package was opened in Firefox. Confirm Add in the browser to finish installation.')
    } catch (error) {
      pushToast('error', error instanceof Error ? error.message : String(error))
    } finally {
      setConnectingBrowser(false)
    }
  }

  const installYtdlp = async (): Promise<void> => {
    setInstalling(true)
    try {
      const result = await window.pulse.installYtDlp()
      pushToast(result.ok ? 'success' : 'error', result.message)
      refreshTools()
    } finally {
      setInstalling(false)
    }
  }

  const tabs: Array<{ id: Tab; label: string; icon: React.ReactNode }> = [
    { id: 'general', label: t.settings.tabs.general, icon: <Settings2 size={15} /> },
    { id: 'speed', label: t.settings.tabs.speed, icon: <Gauge size={15} /> },
    { id: 'network', label: settings.language === 'fa' ? 'شبکه و پراکسی' : 'Network & proxy', icon: <Network size={15} /> },
    { id: 'browsers', label: fa ? 'اتصال مرورگرها' : 'Browser integration', icon: <Globe2 size={15} /> },
    { id: 'connected', label: fa ? 'سرویس‌ها و کنترل' : 'Connected services', icon: <Network size={15} /> },
    { id: 'appearance', label: t.settings.tabs.appearance, icon: <Monitor size={15} /> },
    { id: 'tools', label: t.settings.tabs.tools, icon: <Wrench size={15} /> },
    { id: 'about', label: t.settings.tabs.about, icon: <Info size={15} /> }
  ]

  const ytdlp = stats?.ytdlp
  const ffmpeg = stats?.ffmpeg

  return (
    <Modal open={settingsOpen} onClose={() => setSettingsOpen(false)} width={880} className="flex h-[600px] max-h-[88vh] flex-col">
      <div className="flex shrink-0 items-center gap-3 border-b border-line/70 px-6 py-4">
        <div className="grid h-9 w-9 place-items-center rounded-xl bg-brand/12 text-brand">
          <Settings2 size={17} />
        </div>
        <div>
          <h2 className="text-[15px] font-extrabold tracking-tight">{t.settings.title}</h2>
          <p className="text-[10.5px] text-muted">{t.settings.subtitle}</p>
        </div>
      </div>

      <div className="flex min-h-0 flex-1">
        <div className="flex w-[190px] shrink-0 flex-col gap-0.5 border-e border-line/70 p-2.5">
          {tabs.map((item) => (
            <button
              key={item.id}
              type="button"
              onClick={() => setTab(item.id)}
              className={cn(
                'flex items-center gap-2.5 rounded-lg px-3 py-2 text-[11.5px] font-medium transition',
                tab === item.id ? 'bg-brand/12 text-ink' : 'text-muted hover:bg-elev2/70 hover:text-ink'
              )}
            >
              <span className={tab === item.id ? 'text-brand' : 'text-faint'}>{item.icon}</span>
              {item.label}
              <ChevronRight size={12} className={cn('ms-auto text-faint flip-x', tab === item.id ? 'opacity-100' : 'opacity-0')} />
            </button>
          ))}
          <div className="mt-auto rounded-lg bg-elev/50 p-2.5 text-[9px] leading-relaxed text-faint">
            Baran v{system?.appVersion ?? '1.0.0'} · {system?.platform === 'linux' ? 'Linux' : 'Windows'}
          </div>
        </div>

        <div className="scroll-y min-w-0 flex-1 p-5">
          {tab === 'connected' && <ConnectedServices />}
          {tab === 'browsers' && (
            <div className="space-y-5">
              <Group title={fa ? 'نصب و اتصال افزونه' : 'Install and connect the extension'} hint={fa ? 'فایرفاکس: فایل امضاشده همراه باران است؛ دکمهٔ نصب اتصال را هم ثبت می‌کند. تأیید نهایی نصب در خود مرورگر انجام می‌شود.' : 'Firefox: the signed extension is bundled with Baran. Install also registers the connection; confirm the final Add prompt in Firefox.'}>
                <div className="flex flex-wrap gap-2">
                  <select aria-label={fa ? 'مرورگر' : 'Browser'} className="field px-3 py-2" value={browser} onChange={e => setBrowser(e.target.value as typeof browser)}>
                    <option value="firefox">Firefox</option><option value="chrome">Chrome</option><option value="edge">Edge</option>{window.pulse.connected&&<><option value="brave">Brave</option><option value="vivaldi">Vivaldi</option><option value="opera">Opera</option></>}
                  </select>
                  {browser === 'firefox' && <button type="button" className="btn btn-primary" disabled={connectingBrowser || !window.pulse.installFirefoxExtension || system?.platform !== 'win32'} onClick={() => void installFirefox()}>{connectingBrowser ? <Loader2 className="animate-spin" size={14} /> : <Download size={14} />}{fa ? 'نصب و اتصال Firefox' : 'Install & connect Firefox'}</button>}
                  {browser !== 'firefox' && <input className="field min-w-0 flex-1 px-3 py-2" dir="ltr" aria-label="Extension ID" placeholder="Extension ID" value={extensionId} onChange={e => setExtensionId(e.target.value.trim())} />}
                  {browser !== 'firefox' && window.pulse.connected && <button type="button" className="btn btn-ghost" onClick={() => void window.pulse.connected!('openChromiumExtensionFolder').catch(error => pushToast('error', error.message))}>{fa ? 'بازکردن پوشهٔ آمادهٔ افزونه' : 'Open prepared extension folder'}</button>}
                  <button type="button" className="btn btn-primary" disabled={connectingBrowser || system?.platform !== 'win32' || (browser !== 'firefox' && !/^[a-p]{32}$/.test(extensionId))} onClick={() => {
                    setConnectingBrowser(true)
                    void window.pulse.registerBrowserHost(browser, extensionId).then(() => pushToast('success', fa ? 'ارتباط مرورگر ثبت شد؛ افزونه را باز کن و یک لینک بفرست.' : 'Browser bridge registered. Send a link from the extension.')).catch(error => pushToast('error', error.message)).finally(() => setConnectingBrowser(false))
                  }}>{connectingBrowser ? <Loader2 className="animate-spin" size={14} /> : <Globe2 size={14} />}{browser === 'firefox' ? (fa ? 'ترمیم اتصال' : 'Repair connection') : (fa ? 'فعال‌کردن اتصال' : 'Connect browser')}</button>
                </div>
                {browser !== 'firefox' && <p className="mt-2 text-[11px] leading-relaxed text-muted">{fa ? 'تا زمان انتشار در فروشگاه، شناسهٔ افزونه را از صفحهٔ افزونه‌های مرورگر کپی کن. شناسهٔ نسخهٔ فروشگاهی ثابت خواهد بود.' : 'Until a store build is published, copy the extension ID from your browser extensions page. Store builds will have a fixed ID.'}</p>}
                {browser === 'firefox' && <p className="mt-2 text-[11px] leading-7 text-muted">{fa ? 'نیازی به دانلود جداگانه، Developer Mode یا انتخاب دستی فایل نیست. اگر مرورگر درخواست تأیید نصب نشان داد، Add را بزن؛ سپس از منوی افزونه یک لینک به باران بفرست. دکمهٔ ترمیم اتصال برای افزونه‌ای است که قبلاً نصب شده.' : 'No separate download, Developer Mode or manual file selection. Approve the browser install prompt, then send a link from the extension. Repair connection is for an already installed extension.'}</p>}
                {browser === 'chrome' && <p className="rounded-lg border border-line p-3 text-[11px] leading-7 text-muted">{fa ? 'نصب عمومی Chrome پس از انتشار در Chrome Web Store فعال می‌شود. امضای شخصی CRX برای کاربران عادی ویندوز کافی نیست؛ اتصال دستی بالا فعلاً مخصوص نسخهٔ توسعه است.' : 'Ordinary Chrome installation requires publication in Chrome Web Store. Self-signing a CRX is insufficient on Windows; manual connection above is currently for development builds.'}</p>}
              </Group>
              <Group title={fa ? 'سپردن دانلودهای مرورگر به باران' : 'Handle browser downloads in Baran'} hint={fa ? 'این گزینه را در پنجرهٔ خود افزونه فعال کن و اجازهٔ دانلود را بده. برای هر مرورگر جداست.' : 'Enable this in the extension popup and grant its downloads permission, separately for each browser.'}>
                <p className="text-[12px] leading-7 text-muted">{fa ? 'لینک دانلودهای جدید HTTP و HTTPS برای بررسی به لینک‌گیر باران می‌رود. لینک‌های پشتیبانی‌شدهٔ وردپرس و cPanel مستقیماً با نشست همان صفحه دانلود و به باران منتقل می‌شوند؛ صفحهٔ واردشده را تا پایان دانلود باز نگه دار. اگر برنامه در دسترس نباشد، مرورگر دانلود را ادامه می‌دهد. دانلودهای خصوصی، blob، فرم‌های POST و دانلودهای افزونه‌های دیگر در این مسیر پشتیبانی نمی‌شوند.' : 'New HTTP(S) downloads are staged for review in Link Grabber. Supported WordPress and cPanel links download through the signed-in page and transfer directly to Baran; keep that tab open until the transfer finishes. If Baran is unavailable, your browser continues downloading. Private downloads, blob URLs, POST forms and downloads started by other extensions are outside this workflow.'}</p>
              </Group>
              <Group title={fa ? 'نصب سادهٔ افزونه' : 'Simple extension installation'} hint={fa ? 'نسخهٔ فروشگاهی هنوز منتشر نشده است.' : 'Store listings are not published yet.'}>
                {window.pulse.installFirefoxExtension && <button type="button" className="btn btn-primary mb-3" disabled={connectingBrowser || system?.platform !== 'win32'} onClick={() => void installFirefox()}>{connectingBrowser ? <Loader2 className="animate-spin" size={14} /> : <Download size={14} />}{fa ? 'نصب افزونهٔ فایرفاکس همراه باران' : 'Install bundled Firefox extension'}</button>}
                <p className="text-[12px] leading-7 text-muted">{fa ? 'فایرفاکس به فایل XPI امضاشده توسط Mozilla نیاز دارد. نصب عمومی Chrome و Edge از فروشگاه رسمی انجام می‌شود. اتصال باران به معنی غیرفعال‌کردن افزونه‌های IDM یا FDM نیست؛ اگر تداخل دارند، افزونهٔ دانلودمنیجر دیگر را خودت خاموش کن.' : 'Firefox requires a Mozilla-signed XPI. Public Chrome/Edge installation uses their stores. Connecting Baran does not disable IDM or FDM extensions; turn the other integration off if they conflict.'}</p>
              </Group>
            </div>
          )}
          {tab === 'general' ? (
            <div className="space-y-5">
              {window.pulse.exportDiagnostics && <Group title={fa ? 'گزارش عیب‌یابی دانلود' : 'Download diagnostics'}><DiagnosticsExport/></Group>}
              <Group title={t.settings.general.dir} hint={t.settings.general.dirHint}>
                <div className="flex gap-1.5">
                  <input
                    value={merged.downloadDir}
                    onChange={(e) => set('downloadDir', e.target.value)}
                    className="field h-9 min-w-0 flex-1 px-3 text-[10.5px]"
                    dir="ltr"
                  />
                  <button type="button" className="btn btn-ghost h-9 px-3 text-[10.5px]" onClick={() => void chooseDir()}>
                    <FolderOpen size={14} />
                    {t.add.browse}
                  </button>
                </div>
              </Group>

              <div className="grid grid-cols-2 gap-4">
                <Group title={t.settings.general.concurrent} hint={t.settings.general.concurrentHint}>
                  <Stepper
                    value={merged.maxConcurrent}
                    min={1}
                    max={10}
                    onChange={(v) => set('maxConcurrent', v)}
                  />
                </Group>
                <Group title={t.settings.general.connections} hint={t.settings.general.connectionsHint}>
                  <div className="flex items-center gap-2">
                    <input
                      type="range"
                      min={1}
                      max={32}
                      value={merged.connections}
                      onChange={(e) => set('connections', Number(e.target.value))}
                      className="flex-1 accent-[var(--c-brand)]"
                    />
                    <span className="chip text-[10px]! text-brand! tabular">{merged.connections}</span>
                  </div>
                </Group>
              </div>

              {window.pulse.connected && system?.platform === 'win32' && <ToggleRow title={fa?'CLI و MCP محلی (اختیاری)':'Local CLI / MCP (opt-in)'} hint={fa?'فقط برنامه‌های همان حساب ویندوز می‌توانند دانلود اضافه، مشاهده، توقف و ادامه دهند. حذف فایل و پورت شبکه مجاز نیست.':'Programs running as this Windows user can list, add, pause and resume downloads. No file deletion or network listener.'} checked={merged.automationEnabled??false} onChange={value=>set('automationEnabled',value)}/>}
              {window.pulse.connected && system?.platform === 'win32' && <><ToggleRow title={fa?'تقسیم تطبیقی انتهای فایل':'Adaptive tail splitting'} hint={fa?'کارگر آزاد بخش باقیماندهٔ قابل اعتبارسنجی را پس از توقف درخواست قبلی تقسیم می‌کند؛ بدون نوشتن همپوشان.':'An idle worker can take a verified remaining range after the prior response closes; no overlapping writes.'} checked={merged.adaptiveTailSplit??false} onChange={value=>set('adaptiveTailSplit',value)}/><ToggleRow title={fa?'رقابت محدود درخواست کند':'Bounded hedged prefix'} hint={fa?'اختیاری: فقط یک محدودهٔ ۱۲۸ KiB با ETag قوی و SHA-256 معتبر، با حداکثر دو درخواست؛ ممکن است ترافیک اضافی مصرف کند.':'Optional: one 128 KiB slice with strong ETag and whole SHA-256, at most two requests; may consume extra traffic.'} checked={merged.hedgedPrefix??false} onChange={value=>set('hedgedPrefix',value)}/></>}
              {window.pulse.connected && system?.platform === 'win32' && <Group title={fa ? 'سقف مشترک اتصال‌های هر سرور' : 'Shared HTTP connections per server'} hint={fa ? 'بین همه دانلودهای مستقیم مشترک؛ هنگام خطای 429/503 خودکار کاهش می‌یابد.' : 'Shared across direct HTTP downloads; automatically reduced on 429/503.'}>
                <Stepper value={merged.hostMaxConnections ?? 16} min={1} max={64} onChange={v=>set('hostMaxConnections',v)} />
              </Group>}
              <div className="divide-y divide-line/60 overflow-hidden rounded-xl border border-line">
                {window.pulse.openProgressWindow && <ToggleRow title={fa ? 'پنجرهٔ مستقل هنگام شروع دانلود' : 'Open a window when a download starts'} hint={fa ? 'بستن پنجره دانلود را متوقف نمی‌کند؛ با دوبارکلیک روی ردیف دانلود دوباره باز می‌شود.' : 'Closing it keeps the download running. Double-click a download row to reopen it.'} checked={merged.showProgressWindow !== false} onChange={value => set('showProgressWindow', value)} />}
                <ToggleRow title={fa ? 'منو همیشه باز بماند' : 'Keep navigation menu open'} hint={fa ? 'در حالت خاموش، منو با آیکون سه‌خط باز می‌شود و پس از ۱۵ ثانیه حضور نداشتن نشانگر یا فوکوس در آن بسته می‌شود.' : 'Otherwise, open it with the menu icon; it closes after 15 seconds without the pointer or keyboard focus inside.'} checked={merged.sidebarAlwaysOpen} onChange={value => set('sidebarAlwaysOpen', value)} />
                <ToggleRow
                  title={t.settings.general.autoResume}
                  hint={t.settings.general.autoResumeHint}
                  checked={merged.autoResume}
                  onChange={(v) => set('autoResume', v)}
                />
                <ToggleRow
                  title={t.settings.general.launchAtStartup}
                  hint={
                    system && !system.autoStartSupported
                      ? t.settings.general.launchAtStartupUnsupported
                      : t.settings.general.launchAtStartupHint
                  }
                  checked={merged.launchAtStartup}
                  onChange={(v) => set('launchAtStartup', v)}
                  disabled={system ? !system.autoStartSupported : false}
                />
                <ToggleRow
                  title={t.settings.general.notify}
                  checked={merged.notifyOnComplete}
                  onChange={(v) => set('notifyOnComplete', v)}
                />
                {window.pulse.connected&&system?.platform==='win32'&&<ToggleRow title={fa?'اعلان گروهی بدون مزاحمت':'Quiet grouped notifications'} hint={fa?'اعلان‌های Tray هنگام وضعیت مزاحم ویندوز، از جمله تمام‌صفحه، نگه داشته می‌شوند. از منوی Tray می‌توانید آن‌ها را ۳۰ دقیقه عقب بیندازید.':'Hold grouped tray summaries during Windows quiet/fullscreen states; snooze for 30 minutes from the tray menu.'} checked={merged.quietNotifications!==false} onChange={v=>set('quietNotifications',v)}/>}
                <ToggleRow
                  title={settings.language === 'fa' ? 'بستن پنجره و ادامه در Tray' : 'Close to system tray'}
                  hint={settings.language === 'fa' ? 'با بستن پنجره، دانلودها و زمان‌بندی در پس‌زمینه ادامه می‌یابند.' : 'Closing the window keeps downloads and scheduled jobs running in the background.'}
                  checked={merged.minimizeToTray}
                  onChange={value => set('minimizeToTray', value)}
                />
                <ToggleRow
                  title={t.settings.general.clipboard}
                  hint={t.settings.general.clipboardHint}
                  checked={merged.clipboardWatch}
                  onChange={(v) => set('clipboardWatch', v)}
                />
                <ToggleRow
                  title={t.settings.tools.seed}
                  checked={merged.seedAfterComplete}
                  onChange={(v) => set('seedAfterComplete', v)}
                />
              </div>
            </div>
          ) : null}

          {tab === 'speed' ? (
            <div className="space-y-5">
              {window.pulse.connected&&system?.platform==='win32'&&<section className="space-y-2 rounded-xl border border-line p-3"><h3 className="font-semibold">{fa?'سهمیه دریافت مستقیم HTTP':'Direct HTTP data budgets'}</h3><p className="text-xs text-muted">{fa?'مقدار صفر یعنی نامحدود. سهمیه برحسب MiB دادهٔ بدنهٔ دانلود است؛ ترافیک سایر برنامه‌ها، تورنت، رسانه و سربار شبکه را اندازه نمی‌گیرد. دانلود قابل ادامه با رسیدن به سقف متوقف و پس از بازشدن سهمیه دوباره صف‌بندی می‌شود.':'Zero means unlimited. Counts direct HTTP download body MiB, not network overhead, other applications, torrent or media. Resumable jobs are held at the limit and queued again when budget is available.'}</p>{(['quotaDailyBytes','quotaWeeklyBytes','quotaMonthlyBytes'] as const).map((key,i)=><label key={key} className="flex items-center justify-between gap-2 text-xs"><span>{(fa?['روزانه','هفتگی','ماهانه']:['Daily','Weekly','Monthly'])[i]} (MiB)</span><input type="number" min={0} step={1} value={(merged[key]??0)/1048576} className="field px-2 py-1 w-32" dir="ltr" onChange={e=>set(key,Math.max(0,Math.floor(Number(e.target.value)||0))*1048576)}/></label>)}</section>}
              {window.pulse.connected&&system?.platform==='win32'&&<section className="space-y-2 rounded-xl border border-line p-3"><ToggleRow title={fa?'حالت کم‌مصرف سرعت (Slow mode)':'Slow mode'} hint={fa?'سقف موقت HTTP برای تماس و پخش آنلاین؛ سقف عادی حفظ می‌شود.':'Temporary HTTP cap for calls and streaming; the normal cap is preserved.'} checked={merged.slowMode??false} onChange={value=>set('slowMode',value)}/><label className="flex items-center gap-2 text-xs">{fa?'سقف موقت KiB/s':'Temporary cap KiB/s'}<input type="number" min={1} step={1} value={(merged.slowModeLimit??262144)/1024} onChange={e=>set('slowModeLimit',Math.max(1,Math.floor(Number(e.target.value)||1))*1024)} className="field px-2 py-1 w-32" dir="ltr"/></label></section>}
              <p className="text-[11px] text-muted">{settings.language === 'fa' ? 'سقف HTTP و ویدیو از سقف‌های تورنت مستقل است. مقدار صفر یعنی نامحدود.' : 'HTTP/video limits are separate from torrent limits. Zero means unlimited.'}</p>
              <div className="grid grid-cols-2 gap-3 rounded-xl border border-line p-4">
                {(['torrentDownloadLimit', 'torrentUploadLimit'] as const).map(key => <label key={key} className="space-y-2 text-[11px]">
                  <span>{key === 'torrentDownloadLimit' ? (settings.language === 'fa' ? 'سقف دانلود تورنت' : 'Torrent download limit') : (settings.language === 'fa' ? 'سقف آپلود و سید' : 'Torrent upload / seeding limit')}</span>
                  <div className="flex items-center gap-2"><input aria-label={key} type="number" min={0} step={64} className="field h-9 w-full px-3" value={Math.round(merged[key] / 1024)} onChange={event => set(key, Math.max(0, Number(event.target.value) || 0) * 1024)} dir="ltr" /><span>KiB/s</span></div>
                </label>)}
              </div>
              <div className="rounded-xl border border-line bg-elev/30 p-4">
                <div className="flex items-center gap-2 text-[12px] font-semibold">
                  <Gauge size={16} className="text-brand" />
                  {t.settings.speed.title}
                </div>
                <p className="mt-1 text-[10.5px] leading-relaxed text-muted">{t.settings.speed.desc}</p>
                <div className="mt-3 grid grid-cols-3 gap-1.5">
                  {[
                    { value: 0, label: t.settings.speed.unlimited },
                    { value: 1024 * 1024, label: '1 MB/s' },
                    { value: 2 * 1024 * 1024, label: '2 MB/s' },
                    { value: 5 * 1024 * 1024, label: '5 MB/s' },
                    { value: 10 * 1024 * 1024, label: '10 MB/s' },
                    { value: 25 * 1024 * 1024, label: '25 MB/s' }
                  ].map((preset) => {
                    const active = merged.globalSpeedLimit === preset.value
                    return (
                      <button
                        key={preset.value}
                        type="button"
                        onClick={() => {
                          set('globalSpeedLimit', preset.value)
                          setCustomLimit(preset.value ? String(preset.value / (1024 * 1024)) : '')
                        }}
                        className={cn(
                          'rounded-lg border px-2 py-2 text-[10.5px] transition',
                          active
                            ? 'border-brand/50 bg-brand/10 font-semibold text-brand'
                            : 'border-line bg-panel/40 text-muted hover:border-line2 hover:text-ink'
                        )}
                      >
                        {preset.label}
                      </button>
                    )
                  })}
                </div>
                <div className="mt-3 flex items-end gap-2">
                  <div className="flex-1">
                    <div className="mb-1 text-[9.5px] font-semibold text-muted">{t.settings.speed.custom}</div>
                    <div className="relative">
                      <input
                        type="number"
                        min={0}
                        step={0.5}
                        value={customLimit}
                        onChange={(e) => {
                          setCustomLimit(e.target.value)
                          const n = Number(e.target.value)
                          set('globalSpeedLimit', Number.isFinite(n) && n > 0 ? Math.round(n * 1024 * 1024) : 0)
                        }}
                        placeholder="0"
                        className="field h-9 w-full px-3 pe-16 text-[11px] tabular"
                        dir="ltr"
                      />
                      <span className="absolute end-3 top-1/2 -translate-y-1/2 text-[9px] text-faint">
                        MB/s
                      </span>
                    </div>
                  </div>
                  <div className="pb-2 text-[9.5px] text-faint">{t.settings.speed.note}</div>
                </div>
              </div>
              <div className="flex items-center gap-2 rounded-xl border border-warn/20 bg-warn/5 px-3 py-2.5 text-[10px] text-muted">
                <Activity size={13} className="text-warn" />
                {t.settings.speed.desc}
              </div>
            </div>
          ) : null}

          {tab === 'network' ? <div className="space-y-5">
            <Group title={settings.language === 'fa' ? 'مسیر اتصال وب' : 'Web connection routing'}>
              <select aria-label="Proxy mode" className="field h-10 w-full px-3 text-[12px]" value={merged.proxyMode} onChange={event => set('proxyMode', event.target.value as Settings['proxyMode'])}>
                <option value="direct">{settings.language === 'fa' ? 'اتصال مستقیم' : 'Direct connection'}</option>
                <option value="system">{settings.language === 'fa' ? 'خودکار؛ استفاده از پراکسی سیستم و PAC' : 'Automatic — system proxy / PAC'}</option>
                <option value="manual">{settings.language === 'fa' ? 'پراکسی دستی' : 'Manual proxy'}</option>
              </select>
            </Group>
            {merged.proxyMode === 'manual' && <Group title={settings.language === 'fa' ? 'نشانی پراکسی' : 'Proxy address'}>
              <input aria-label="Proxy URL" className="field h-10 w-full px-3 text-[12px]" dir="ltr" value={merged.proxy} onChange={event => set('proxy', event.target.value)} placeholder="socks5://127.0.0.1:1080" />
              <p className="mt-2 text-[11px] text-muted">HTTP / HTTPS / SOCKS4 / SOCKS5 · {settings.language === 'fa' ? 'بدون نام کاربری و رمز عبور' : 'No embedded username or password'}</p>
            </Group>}
            <p className="rounded-xl border border-line p-4 text-[11px] leading-7 text-muted">{settings.language === 'fa' ? 'این تنظیم برای دانلود HTTP، اسکنر، گیت‌هاب، یوتیوب و اینستاگرام است. پراکسی وب روی ارتباط همتایان و DHT تورنت اعمال نمی‌شود. اتصال اجباری تورنت به رابط شبکه از بخش سرویس‌های متصل و در نسخهٔ پشتیبانی‌شده در دسترس است. تغییر پراکسی روی درخواست‌های جدید اعمال می‌شود.' : 'Applies to HTTP downloads, scanning, GitHub, YouTube and Instagram. A web proxy does not route torrent peers or DHT. Supported builds offer explicit torrent interface binding in Connected services. Proxy changes apply to new requests.'}</p>
          </div> : null}
          {tab === 'appearance' ? (
            <div className="space-y-5">
              <Group title={t.settings.appearance.theme}>
                <div className="grid grid-cols-2 gap-2">
                  <ThemeCard
                    active={merged.theme === 'dark'}
                    label={t.settings.appearance.dark}
                    icon={<Moon size={16} />}
                    preview="linear-gradient(145deg,#0b0e15,#161b27)"
                    onClick={() => set('theme', 'dark')}
                  />
                  <ThemeCard
                    active={merged.theme === 'light'}
                    label={t.settings.appearance.light}
                    icon={<Sun size={16} />}
                    preview="linear-gradient(145deg,#ffffff,#e8edf7)"
                    onClick={() => set('theme', 'light')}
                  />
                </div>
              </Group>

              <Group title={t.settings.appearance.language} hint={t.settings.appearance.direction}>
                <div className="grid grid-cols-2 gap-2">
                  <button
                    type="button"
                    onClick={() => set('language', 'fa')}
                    className={cn(
                      'flex items-center justify-between rounded-xl border px-3 py-3 text-[12px] transition',
                      merged.language === 'fa'
                        ? 'border-brand/50 bg-brand/10 font-semibold text-brand'
                        : 'border-line bg-elev/25 text-muted hover:border-line2'
                    )}
                  >
                    <span className="flex items-center gap-2">
                      <Globe2 size={15} />
                      {t.settings.appearance.persian}
                    </span>
                    {merged.language === 'fa' ? <Check size={15} /> : null}
                  </button>
                  <button
                    type="button"
                    onClick={() => set('language', 'en')}
                    className={cn(
                      'flex items-center justify-between rounded-xl border px-3 py-3 text-[12px] transition',
                      merged.language === 'en'
                        ? 'border-brand/50 bg-brand/10 font-semibold text-brand'
                        : 'border-line bg-elev/25 text-muted hover:border-line2'
                    )}
                  >
                    <span className="flex items-center gap-2">
                      <Globe2 size={15} />
                      {t.settings.appearance.english}
                    </span>
                    {merged.language === 'en' ? <Check size={15} /> : null}
                  </button>
                  <button
                    type="button"
                    onClick={() => set('language', 'ja')}
                    className={cn(
                      'flex items-center justify-between rounded-xl border px-3 py-3 text-[12px] transition',
                      merged.language === 'ja'
                        ? 'border-brand/50 bg-brand/10 font-semibold text-brand'
                        : 'border-line bg-elev/25 text-muted hover:border-line2'
                    )}
                  >
                    <span className="flex items-center gap-2">
                      <Globe2 size={15} />
                      {t.settings.appearance.japanese}
                    </span>
                    {merged.language === 'ja' ? <Check size={15} /> : null}
                  </button>
                  <button
                    type="button"
                    onClick={() => set('language', 'ru')}
                    className={cn(
                      'flex items-center justify-between rounded-xl border px-3 py-3 text-[12px] transition',
                      merged.language === 'ru'
                        ? 'border-brand/50 bg-brand/10 font-semibold text-brand'
                        : 'border-line bg-elev/25 text-muted hover:border-line2'
                    )}
                  >
                    <span className="flex items-center gap-2">
                      <Globe2 size={15} />
                      {t.settings.appearance.russian}
                    </span>
                    {merged.language === 'ru' ? <Check size={15} /> : null}
                  </button>
                </div>
              </Group>
            </div>
          ) : null}

          {tab === 'tools' ? (
            <div className="space-y-3">
              {window.pulse.connected && system?.platform === 'win32' && <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
                <h3 className="text-sm font-semibold">{fa ? 'بررسی سلامت آرشیو' : 'Archive integrity'}</h3>
                <label className="flex items-center gap-2 text-xs"><input type="checkbox" checked={merged.archiveTestEnabled !== false} onChange={e => set('archiveTestEnabled', e.target.checked)} />{fa ? 'تست آرشیو تک‌فایلی قبل از تکمیل دانلود' : 'Test single-file archives before completion'}</label>
                <label className="block text-xs">{fa ? 'حداکثر حجم بررسی (MiB)' : 'Maximum test size (MiB)'}<input type="number" min={1} max={65536} value={merged.archiveTestMaxMiB ?? 4096} onChange={e => set('archiveTestMaxMiB', Number(e.target.value))} dir="ltr" className="field mt-1 w-full px-3 py-2" /></label>
                <label className="block text-xs">{fa ? 'مسیر اختیاری فایل اجرایی 7-Zip' : 'Optional absolute 7-Zip executable path'}<input dir="ltr" className="field mt-1 w-full px-3 py-2" placeholder="C:\Program Files\7-Zip\7z.exe" value={merged.archiveToolPath ?? ''} onChange={e => set('archiveToolPath', e.target.value)} /></label>
                <p className="text-xs leading-6 text-muted">{fa ? 'اگر مسیر خالی باشد، باران 7-Zip نصب‌شده در Program Files را پیدا می‌کند. فایل رمزدار، چندپارته، بزرگ‌تر از سقف یا بدون ابزار، به‌عنوان بررسی‌نشده علامت می‌خورد. تست فایل را استخراج نمی‌کند.' : 'Leave the path empty to use 7-Zip in Program Files. Encrypted, multipart, oversized or unavailable-tool archives are marked unchecked. Testing does not extract files.'}</p>
              </section>}
              {window.pulse.connected && <section className="space-y-3 rounded-xl border border-line bg-panel/50 p-4">
                <h3 className="text-sm font-semibold">{fa ? 'نصب و به‌روزرسانی ابزارهای رسانه' : 'Install and update media tools'}</h3>
                <label className="flex items-center gap-2 text-xs"><input type="checkbox" checked={requirePublisherSignature} disabled={Boolean(managedTool)} onChange={event => setRequirePublisherSignature(event.target.checked)}/>{fa ? 'فقط ابزار دارای امضای معتبر ناشر نصب شود؛ ابزار بدون امضا رد می‌شود.' : 'Require a trusted publisher signature; reject unsigned tools.'}</label>
                <p className="text-xs leading-6 text-muted">{fa ? 'ابزارها فقط با انتخاب شما از مخزن سازنده دانلود و با SHA-256 بررسی می‌شوند؛ داخل نصاب سبک باران نیستند. FFmpeg از ساخت BtbN معرفی‌شده در سایت FFmpeg و gallery-dl از ساخت شبانهٔ رسمی gdl-org دریافت می‌شود. مسیر سفارشیِ تنظیم‌شده همچنان اولویت دارد.' : 'Tools are downloaded on request from their maintainers and checked against SHA-256; they are separate from Baran’s small installer. FFmpeg uses the BtbN build linked by FFmpeg; gallery-dl uses official gdl-org nightly builds. A configured custom path still takes priority.'}</p>
                <div className="flex flex-wrap gap-2">{['yt-dlp','gallery-dl','ffmpeg','deno'].map(name => <button key={name} type="button" className="btn btn-ghost" disabled={Boolean(managedTool) || installing} onClick={() => {
                  setManagedTool(name)
                  void window.pulse.connected!('installTool', { name, requirePublisherSignature }).then(async () => { await refreshTools(); pushToast('success', fa ? `${name} نصب و بررسی شد.` : `${name} installed and verified.`) }).catch(error => pushToast('error', error.message)).finally(() => setManagedTool(''))
                }}>{managedTool === name && <Loader2 size={14} className="animate-spin"/>}{name}</button>)}</div>
                <details className="text-xs"><summary>{fa?"بازگشت به نسل قبلی ابزار":"Restore previous managed tool generation"}</summary><p className="text-muted">{fa?"در زمان فعال بودن پردازش رسانه مجاز نیست. نسخه قبلی با هش ثبت‌شده بررسی می‌شود.":"Not available during media processing. The previous generation is checked against its stored hashes."}</p><div className="flex flex-wrap gap-2">{["yt-dlp","gallery-dl","ffmpeg","deno"].map(name=><button type="button" className="btn btn-ghost" key={name} disabled={Boolean(managedTool)} onClick={()=>{setManagedTool(name);void window.pulse.connected!("rollbackTool",{name}).then(async()=>{await refreshTools();pushToast("success",fa?"نسخه قبلی بازگردانده شد.":"Previous generation restored.")}).catch(error=>pushToast("error",error.message)).finally(()=>setManagedTool(""))}}>{name}</button>)}</div></details>
                {managedTool && <p role="status" className="text-xs text-brand">{fa ? `در حال دریافت و بررسی ${managedTool}؛ پنجره را باز نگه دارید…` : `Downloading and verifying ${managedTool}; keep this window open…`}</p>}
              </section>}
              <ToolCard
                title={t.settings.tools.ytdlp}
                desc={t.settings.tools.ytdlpDesc}
                ready={!!ytdlp?.available}
                version={ytdlp?.version}
                path={ytdlp?.path}
                t={t}
                action={
                  !ytdlp?.available ? (
                    <button
                      type="button"
                      onClick={() => void installYtdlp()}
                      disabled={installing}
                      className="btn btn-soft h-8 px-2.5 text-[10px]"
                    >
                      {installing ? <Loader2 size={12} className="animate-spin" /> : <Download size={12} />}
                      {installing ? t.settings.tools.installing : t.settings.tools.install}
                    </button>
                  ) : (
                    <span className="flex items-center gap-1 text-[9.5px] font-semibold text-ok">
                      <Check size={12} /> {t.settings.tools.installed}
                    </span>
                  )
                }
              />
              <ToolCard
                title={t.settings.tools.ffmpeg}
                desc={t.settings.tools.ffmpegDesc}
                ready={!!ffmpeg?.available}
                path={ffmpeg?.path}
                t={t}
                action={
                  ffmpeg?.available ? (
                    <span className="flex items-center gap-1 text-[9.5px] font-semibold text-ok">
                      <Check size={12} /> {t.settings.tools.available}
                    </span>
                  ) : (
                    <span className="text-[9.5px] font-semibold text-bad">{t.settings.tools.missing}</span>
                  )
                }
              />
              <ToolCard
                title={t.settings.tools.torrent}
                desc={t.settings.tools.torrentDesc}
                ready={stats?.torrentEngine === 'ready'}
                t={t}
                extra={
                  <div className="flex items-center gap-2">
                    <span className="text-[9.5px] text-faint">{t.settings.tools.port}</span>
                    <input
                      type="number"
                      value={merged.torrentPort}
                      onChange={(e) => set('torrentPort', Number(e.target.value) || 51413)}
                      className="field h-7 w-[76px] px-2 text-[10px] tabular"
                      dir="ltr"
                    />
                  </div>
                }
                action={
                  stats?.torrentEngine === 'ready' ? (
                    <span className="flex items-center gap-1 text-[9.5px] font-semibold text-ok">
                      <Check size={12} /> {t.settings.tools.engineReady}
                    </span>
                  ) : (
                    <span className="text-[9.5px] font-semibold text-warn">
                      {stats?.torrentEngine === 'starting' ? t.add.analyzing : t.settings.tools.engineIdle}
                    </span>
                  )
                }
              />
              <div className="rounded-xl border border-line bg-elev/25 p-3">
                <div className="flex items-center gap-2">
                  <ShieldCheck size={13} className="text-faint" />
                  <span className="text-[10.5px] font-semibold">{t.settings.tools.youtubeAuth}</span>
                </div>
                <p className="mt-1 text-[9px] leading-relaxed text-faint">{t.settings.tools.youtubeAuthHint}</p>
                <div className="mt-2.5 grid grid-cols-2 gap-2">
                  <label className="block">
                    <span className="mb-1 block text-[9px] text-faint">{t.settings.tools.cookiesBrowser}</span>
                    <select
                      value={merged.cookiesBrowser}
                      onChange={(e) => set('cookiesBrowser', e.target.value as Settings['cookiesBrowser'])}
                      className="field h-8 w-full px-2 text-[10px]"
                      dir="ltr"
                    >
                      <option value="">{t.settings.tools.noCookies}</option>
                      <option value="chrome">Chrome</option>
                      <option value="edge">Edge</option>
                      <option value="firefox">Firefox</option>
                      <option value="brave">Brave</option>
                      <option value="opera">Opera</option>
                      <option value="vivaldi">Vivaldi</option>
                      <option value="chromium">Chromium</option>
                    </select>
                  </label>
                  <label className="block">
                    <span className="mb-1 block text-[9px] text-faint">{t.settings.tools.cookiesFile}</span>
                    <div className="flex gap-1.5">
                      <input
                        value={merged.cookiesFile}
                        onChange={(e) => set('cookiesFile', e.target.value)}
                        placeholder="cookies.txt"
                        className="field h-8 min-w-0 flex-1 px-2 text-[10px]"
                        dir="ltr"
                      />
                      <button
                        type="button"
                        onClick={() => void chooseCookies()}
                        className="btn btn-ghost h-8 px-2 text-[9.5px]"
                        title={t.settings.tools.chooseCookies}
                      >
                        <FolderOpen size={12} />
                      </button>
                    </div>
                  </label>
                </div>
                <p className="mt-1.5 text-[8.5px] leading-relaxed text-faint">
                  {t.settings.tools.cookiesFileHint} {t.settings.tools.cookiesBrowserHint}
                </p>
              </div>
              <div className="rounded-xl border border-line bg-elev/25 p-3">
                <div className="flex items-center gap-2">
                  <KeyRound size={13} className="text-faint" />
                  <span className="text-[10.5px] font-semibold">{t.settings.tools.githubToken}</span>
                  <button
                    type="button"
                    onClick={() =>
                      void window.pulse.openExternal(
                        'https://github.com/settings/tokens/new?scopes=public_repo&description=Baran'
                      )
                    }
                    className="ms-auto flex items-center gap-1 text-[9px] text-brand transition hover:underline"
                  >
                    <ExternalLink size={10} />
                    github.com
                  </button>
                </div>
                <p className="mt-1 text-[9px] leading-relaxed text-faint">
                  {t.settings.tools.githubTokenHint}
                </p>
                <input
                  type="password"
                  value={merged.githubToken}
                  onChange={(e) => set('githubToken', e.target.value)}
                  placeholder={t.settings.tools.githubTokenPlaceholder}
                  className="field mt-2 h-8 w-full px-2 text-[10px]"
                  dir="ltr"
                  autoComplete="off"
                  spellCheck={false}
                />
              </div>
              <div className="flex items-center justify-between rounded-xl border border-line bg-elev/25 px-3 py-2.5">
                <div className="flex items-center gap-2 text-[10.5px] text-muted">
                  <Cpu size={13} className="text-faint" />
                  {t.settings.tools.path}
                </div>
                <button
                  type="button"
                  onClick={() => refreshTools()}
                  className="btn btn-ghost h-7 px-2 text-[9.5px]"
                >
                  <RefreshCw size={11} />
                  {t.settings.tools.rescan}
                </button>
              </div>
            </div>
          ) : null}

          {tab === 'about' ? (
            <div className="flex flex-col items-center py-6 text-center">
              <Logo size={64} />
              <h3 className="mt-4 text-[19px] font-extrabold tracking-tight">
                Baran <span className="text-gradient">Download Manager</span>
              </h3>
              <p className="mt-1 max-w-sm text-[11px] leading-relaxed text-muted">{system?.runtime.electron ? t.settings.about.built : (fa ? 'رابط باران با موتور بومی دانلود و WebView2 ویندوز.' : 'Baran with a native download engine and Windows WebView2.')}</p>
              <div className="mt-3 flex flex-wrap justify-center gap-1.5">
                <span className="chip"><Sparkles size={10} /> HTTP ×{merged.connections}</span>
                <span className="chip"><Globe2 size={10} /> yt-dlp</span>
                <span className="chip"><Activity size={10} /> BitTorrent</span>
                <span className="chip"><Moon size={10} /> RTL</span>
              </div>
              <p className="mt-3 max-w-md text-[10px] leading-relaxed text-faint">{t.settings.about.features}</p>
              <div className="mt-5 w-full max-w-sm divide-y divide-line/60 overflow-hidden rounded-xl border border-line text-start">
                <Row label={t.settings.about.version} value={system?.appVersion ?? '1.0.0'} />
                <Row label={t.settings.about.platform} value={`${system?.platform} ${system?.version}`} />
                <Row label={system?.runtime.electron ? t.settings.about.electron : 'WebView2'} value={system?.runtime.electron ? `Electron ${system.runtime.electron}` : system?.runtime.chrome ?? ''} />
                <LinkRow
                  label={t.settings.about.repository}
                  value="mehdiporbaba/Baran-Download-Manager (Baran)"
                  onClick={() => window.pulse.openExternal('https://github.com/mehdiporbaba/Baran-Download-Manager')}
                />
                <LinkRow
                  label={settings.language === 'fa' ? 'پروژه اصلی' : 'Original project'}
                  value="TheGreatAzizi/Pulse-Download-Manager"
                  onClick={() =>
                    window.pulse.openExternal('https://github.com/TheGreatAzizi/Pulse-Download-Manager')
                  }
                />
                <LinkRow
                  label={t.settings.about.license}
                  value="GPL-3.0-or-later"
                  onClick={() =>
                    window.pulse.openExternal(
                      'https://github.com/TheGreatAzizi/Pulse-Download-Manager/blob/main/LICENSE'
                    )
                  }
                />
              </div>
              <p className="mt-4 text-[10px] text-faint">{t.settings.about.made}</p>
            </div>
          ) : null}
        </div>
      </div>

      <div className="flex shrink-0 items-center justify-end gap-2 border-t border-line/70 bg-panel/60 px-5 py-3">
        <button type="button" className="btn btn-ghost h-9 px-3.5 text-[11px]" onClick={() => setSettingsOpen(false)}>
          {t.settings.close}
        </button>
        <button type="button" className="btn btn-primary h-9 px-4 text-[11px]" onClick={save}>
          <Check size={14} />
          {t.settings.save}
        </button>
      </div>
    </Modal>
  )
}

function Group({
  title,
  hint,
  children
}: {
  title: string
  hint?: string
  children: React.ReactNode
}): React.JSX.Element {
  return (
    <div>
      <div className="mb-1.5 flex items-baseline justify-between gap-2">
        <span className="text-[11px] font-semibold">{title}</span>
        {hint ? <span className="text-[9px] text-faint">{hint}</span> : null}
      </div>
      {children}
    </div>
  )
}

function Stepper({
  value,
  min,
  max,
  onChange
}: {
  value: number
  min: number
  max: number
  onChange: (v: number) => void
}): React.JSX.Element {
  return (
    <div className="flex items-center gap-1.5">
      <button
        type="button"
        onClick={() => onChange(Math.max(min, value - 1))}
        className="icon-btn h-8! w-8! border border-line text-[14px]"
      >
        −
      </button>
      <div className="field flex h-8 flex-1 items-center justify-center text-[12px] font-semibold tabular">
        {value}
      </div>
      <button
        type="button"
        onClick={() => onChange(Math.min(max, value + 1))}
        className="icon-btn h-8! w-8! border border-line text-[14px]"
      >
        +
      </button>
    </div>
  )
}

function ToggleRow({
  title,
  hint,
  checked,
  onChange,
  disabled
}: {
  title: string
  hint?: string
  checked: boolean
  onChange: (v: boolean) => void
  disabled?: boolean
}): React.JSX.Element {
  return (
    <div className="flex items-center gap-3 px-3 py-2.5">
      <div className="min-w-0 flex-1">
        <div className="text-[10.5px] font-medium">{title}</div>
        {hint ? <div className="mt-0.5 text-[9px] text-faint">{hint}</div> : null}
      </div>
      <Toggle checked={checked} onChange={onChange} label={title} disabled={disabled} />
    </div>
  )
}

function ThemeCard({
  active,
  label,
  icon,
  preview,
  onClick
}: {
  active: boolean
  label: string
  icon: React.ReactNode
  preview: string
  onClick: () => void
}): React.JSX.Element {
  return (
    <button
      type="button"
      onClick={onClick}
      className={cn(
        'group flex items-center gap-3 rounded-xl border p-2.5 text-start transition',
        active ? 'border-brand/50 bg-brand/8' : 'border-line bg-elev/25 hover:border-line2'
      )}
    >
      <div
        className="relative h-11 w-16 overflow-hidden rounded-lg border border-line2"
        style={{ background: preview }}
      >
        <div className="absolute inset-x-1.5 top-1.5 h-1 rounded-full bg-white/20" />
        <div className="absolute inset-x-1.5 top-3.5 h-1 rounded-full bg-white/10" />
        <div className="absolute inset-x-1.5 top-5.5 h-1 rounded-full bg-brand/60" />
      </div>
      <div className="flex-1">
        <div className={cn('flex items-center gap-1.5 text-[11px] font-semibold', active && 'text-brand')}>
          {icon}
          {label}
        </div>
        {active ? <div className="mt-0.5 text-[9px] text-brand/80">active</div> : null}
      </div>
    </button>
  )
}

function ToolCard({
  title,
  desc,
  ready,
  version,
  path,
  action,
  extra,
  t
}: {
  title: string
  desc: string
  ready: boolean
  version?: string
  path?: string
  action?: React.ReactNode
  extra?: React.ReactNode
  t: ReturnType<typeof useApp>['t']
}): React.JSX.Element {
  return (
    <div className="rounded-xl border border-line bg-elev/25 p-3">
      <div className="flex items-start gap-2.5">
        <span
          className={cn(
            'mt-1 h-2 w-2 shrink-0 rounded-full',
            ready ? 'bg-ok live-dot' : 'bg-faint'
          )}
        />
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            <span className="text-[11.5px] font-semibold">{title}</span>
            {version ? <span className="chip py-0! text-[8.5px]!">v{version}</span> : null}
            <span className={cn('text-[9px] font-semibold', ready ? 'text-ok' : 'text-faint')}>
              {ready ? t.settings.tools.available : t.settings.tools.missing}
            </span>
          </div>
          <p className="mt-0.5 text-[9.5px] leading-relaxed text-muted">{desc}</p>
          {path ? (
            <div className="mt-1 truncate text-[8.5px] text-faint" dir="ltr">
              {path}
            </div>
          ) : null}
          {extra ? <div className="mt-2">{extra}</div> : null}
        </div>
        <div className="shrink-0">{action}</div>
      </div>
    </div>
  )
}

function Row({ label, value }: { label: string; value: string }): React.JSX.Element {
  return (
    <div className="flex items-center justify-between px-3 py-2">
      <span className="text-[9.5px] text-faint">{label}</span>
      <span className="max-w-[60%] truncate text-[9.5px] font-medium text-muted" dir="ltr">
        {value}
      </span>
    </div>
  )
}

function LinkRow({
  label,
  value,
  onClick
}: {
  label: string
  value: string
  onClick: () => void
}): React.JSX.Element {
  return (
    <button
      type="button"
      onClick={onClick}
      className="flex w-full items-center justify-between px-3 py-2 text-start transition hover:bg-elev/50"
    >
      <span className="text-[9.5px] text-faint">{label}</span>
      <span className="flex max-w-[60%] items-center gap-1 text-[9.5px] font-medium text-brand" dir="ltr">
        <span className="truncate">{value}</span>
        <ExternalLink size={10} className="shrink-0" />
      </span>
    </button>
  )
}
