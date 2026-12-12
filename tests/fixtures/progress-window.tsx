import { createRoot } from 'react-dom/client'
import type { DownloadTask, MainEvent, ProgressSnapshot, PulseAPI } from '../../src/shared/types'
import { AppProvider, useApp } from '../../src/renderer/src/state'
import { DownloadProgressWindow } from '../../src/renderer/src/components/DownloadProgressWindow'

// Test-only bridge with event-order barriers. A pending snapshot stays blocked
// until the driver deliberately resolves it; no network or owner profile is used.
const listeners = new Set<(event: MainEvent) => void>()
const pending = new Map<number, (snapshot: ProgressSnapshot) => void>()
const params = new URLSearchParams(location.search)
let serial = 0
const own: DownloadTask = {
  id: 'own', kind: 'http', url: 'https://files.example.test/first.bin',
  name: 'first.bin', fileName: 'first.bin', dir: 'C:\\Fixture',
  status: 'downloading', size: 4096, downloaded: 1024, speed: 512,
  eta: 6, connections: 1, createdAt: 1, updatedAt: 2, order: 1,
  resumable: true, closeProgressOnComplete: false
}
const initial: ProgressSnapshot = {
  tasks: params.get('empty') === '1' ? [] : [own],
  settings: { language: params.get('lang') === 'fa' ? 'fa' : 'en', theme: params.get('theme') === 'light' ? 'light' : 'dark' }
}
const fixture = {
  initial,
  viewReadyCalls: 0,
  browserReadyCalls: 0,
  globalSnapshotCalls: 0,
  subscribedBeforeSnapshot: false,
  readyViews: [] as { theme: string | undefined; language: string; direction: string; fileName: string | null }[],
  commands: [] as { method: string; args: unknown[] }[],
  pendingIds: (): number[] => [...pending.keys()],
  emit(event: MainEvent): void { for (const listener of listeners) listener(event) },
  resolve(id: number, snapshot: ProgressSnapshot): void {
    const resolve = pending.get(id)
    if (!resolve) throw new Error('Unknown fixture snapshot request')
    pending.delete(id)
    resolve(snapshot)
  }
}
Object.assign(window, { progressWindowFixture: fixture })
const command = (method: string, ...args: unknown[]): Promise<void> => {
  fixture.commands.push({ method, args }); return Promise.resolve()
}
window.pulse = {
  subscribe: listener => { listeners.add(listener); return () => listeners.delete(listener) },
  snapshot: async () => { fixture.globalSnapshotCalls++; throw new Error('Progress window must not request the global snapshot') },
  progressSnapshot: () => {
    fixture.subscribedBeforeSnapshot = listeners.size > 0
    return new Promise<ProgressSnapshot>(resolve => pending.set(++serial, resolve))
  },
  browserReady: async () => { fixture.browserReadyCalls++ },
  viewReady: async () => {
    fixture.viewReadyCalls++
    fixture.readyViews.push({ theme: document.documentElement.dataset.theme, language: document.documentElement.lang, direction: document.documentElement.dir, fileName: document.querySelector('h1')?.textContent || null })
    // Restore only the fixture's suppressed frames once production readiness
    // fires, so later pointer-stability checks run under ordinary browser rules.
    const restore = (window as unknown as { restoreProgressFixtureFrames?: () => void }).restoreProgressFixtureFrames
    restore?.()
  },
  pauseTask: (id: string) => command('pauseTask', id),
  resumeTask: (id: string) => command('resumeTask', id),
  openTask: (id: string) => command('openTask', id),
  revealTask: (id: string) => command('revealTask', id),
  windowControl: (action: string) => command('windowControl', action)
} as unknown as PulseAPI

function StateProbe(): React.JSX.Element {
  const { tasks, ready, settings } = useApp()
  return <output hidden id="progress-fixture-state" data-ready={String(ready)} data-theme={settings.theme} data-language={settings.language}>{JSON.stringify(tasks)}</output>
}

createRoot(document.getElementById('root')!).render(
  <AppProvider progressTaskId="own" initialProgress={initial}>
    <StateProbe />
    <DownloadProgressWindow taskId="own" />
  </AppProvider>
)
