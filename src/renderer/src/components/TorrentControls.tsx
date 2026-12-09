import { useEffect, useState } from 'react'
import type { DownloadTask } from '@shared/types'
import { useApp } from '../state'
import { formatBytes, formatSpeed } from '../lib/format'

type Details = {
  status: string
  seedMinutes: number
  seedRatioPercent: number
  files: Array<{ index: number; name: string; length: number; selected: boolean }>
  trackers: string[]
  peers: Array<{ address: string; port: number; downloadSpeed: number; uploadSpeed: number; seeder: boolean }>
}

export function TorrentControls({ task }: { task: DownloadTask }): React.JSX.Element | null {
  const { lang, settings, pushToast } = useApp()
  const fa = lang === 'fa', api = window.pulse.connected
  const [details, setDetails] = useState<Details>()
  const [indices, setIndices] = useState<number[]>([])
  const [minutes, setMinutes] = useState(task.seedMinutes ?? (settings.seedAfterComplete ? 2147483647 : 0))
  const [ratio, setRatio] = useState(task.seedRatioPercent ?? 0)
  const [trackers, setTrackers] = useState('')
  const [consent, setConsent] = useState(false)
  const [busy, setBusy] = useState(false)
  useEffect(() => {
    setMinutes(task.seedMinutes ?? (settings.seedAfterComplete ? 2147483647 : 0))
    setRatio(task.seedRatioPercent ?? 0)
  }, [task.seedMinutes, task.seedRatioPercent, settings.seedAfterComplete])
  if (!api) return null
  const call = api
  const paused = details?.status === 'paused' && (task.status === 'paused' || (task.status === 'completed' && !task.torrent?.seeding))
  async function load(): Promise<void> {
    const result = await call('torrentDetails', { taskId: task.id }) as Details
    setDetails(result)
    setIndices(result.files.filter(file => file.selected).map(file => file.index))
    setMinutes(result.seedMinutes); setRatio(result.seedRatioPercent)
  }
  async function run(work: () => Promise<void>): Promise<void> {
    setBusy(true)
    try { await work() } catch (error) { pushToast('error', (error as Error).message) } finally { setBusy(false) }
  }
  return <section className="mt-3 space-y-2 rounded-xl border border-line p-3 text-xs">
    <h3 className="font-semibold">{fa ? 'فایل‌ها و تنظیمات تورنت' : 'Torrent files and controls'}</h3>
    <button className="btn btn-ghost" disabled={busy} onClick={() => void run(load)}>{fa ? 'دریافت جزئیات' : 'Refresh details'}</button>
    {task.torrent?.seeding && <button className="btn btn-ghost" disabled={busy} onClick={() => void run(async () => { await window.pulse.pauseTask(task.id); await load() })}>{fa ? 'توقف اشتراک‌گذاری' : 'Stop seeding'}</button>}
    {details && <>
      {!paused && <p className="text-muted">{fa ? 'برای تغییر فایل‌ها و قوانین اشتراک‌گذاری، ابتدا تورنت را متوقف کن.' : 'Pause the torrent to change files or seeding rules.'}</p>}
      <div className="max-h-52 overflow-auto">{details.files.map(file => <label key={file.index} className="flex items-start gap-2 py-1">
        <input type="checkbox" disabled={busy || !paused} checked={indices.includes(file.index)} onChange={event => setIndices(old => event.target.checked ? [...old, file.index] : old.filter(index => index !== file.index))}/>
        <span className="min-w-0 break-all" dir="auto">{file.name} · {formatBytes(file.length)}</span>
      </label>)}</div>
      <label className="block">{fa ? 'زمان اشتراک‌گذاری پس از دانلود (دقیقه؛ صفر = خاموش)' : 'Seed minutes after download (0 = off)'}<input className="field mt-1 w-full p-2" type="number" dir="ltr" min={0} max={525600} disabled={busy || !paused || minutes === 2147483647} value={minutes === 2147483647 ? 0 : minutes} onChange={event => setMinutes(Number(event.target.value))}/></label>
      <label className="flex gap-2"><input type="checkbox" disabled={busy || !paused} checked={minutes === 2147483647} onChange={event => setMinutes(event.target.checked ? 2147483647 : 0)}/>{fa ? 'بدون محدودیت زمانی' : 'No time limit'}</label>
      <label className="block">{fa ? 'نسبت ارسال به دریافت (درصد؛ صفر = بدون سقف نسبت)' : 'Upload/download ratio (percent; 0 = no ratio limit)'}<input className="field mt-1 w-full p-2" type="number" dir="ltr" min={0} max={10000} disabled={busy || !paused} value={ratio} onChange={event => setRatio(Number(event.target.value))}/></label>
      <details><summary>{fa ? 'ترکرها و همتاهای متصل' : 'Trackers and connected peers'}</summary>
        <ul className="max-h-36 overflow-auto break-all" dir="ltr">{details.trackers.map(tracker => <li key={tracker}>{tracker}</li>)}</ul>
        <ul className="max-h-36 overflow-auto" dir="ltr">{details.peers.map((peer, i) => <li key={`${peer.address}:${peer.port}:${i}`}>{peer.address}:{peer.port} · ↓ {formatSpeed(peer.downloadSpeed)} · ↑ {formatSpeed(peer.uploadSpeed)}{peer.seeder ? ' · seed' : ''}</li>)}</ul>
        <label className="block mt-2">{fa ? 'ترکرهای افزوده؛ هر نشانی در یک خط' : 'Additional trackers; one URL per line'}<textarea className="field mt-1 w-full p-2" dir="ltr" disabled={busy || !paused} value={trackers} onChange={event => { setTrackers(event.target.value); setConsent(false) }}/></label>
        {trackers.trim() && <label className="flex gap-2"><input type="checkbox" checked={consent} disabled={busy || !paused} onChange={event => setConsent(event.target.checked)}/>{fa ? 'اشتراک نشانی شبکه و شناسهٔ تورنت با این ترکرها را تأیید می‌کنم.' : 'Allow these trackers to see my network address and torrent hash.'}</label>}
      </details>
      <button className="btn btn-primary" disabled={busy || !paused || !indices.length || (!!trackers.trim() && !consent)} onClick={() => void run(async () => {
        await call('torrentConfigure', { taskId: task.id, fileIndices: indices, seedMinutes: minutes, seedRatioPercent: ratio, ...(trackers.trim() ? { trackers: trackers.split(/\r?\n/).map(line => line.trim()).filter(Boolean), confirmTrackers: consent } : {}) })
        setTrackers(''); setConsent(false); await load()
        pushToast('success', fa ? 'تنظیمات ذخیره شد؛ تورنت متوقف می‌ماند.' : 'Settings saved; torrent remains paused.')
      })}>{fa ? 'ذخیرهٔ تغییرات' : 'Save changes'}</button>
    </>}
  </section>
}
