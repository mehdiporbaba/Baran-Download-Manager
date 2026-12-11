import { createRoot } from 'react-dom/client'
import type { CollectedLink, MainEvent, PulseAPI } from '../../src/shared/types'
import { AppProvider, useApp } from '../../src/renderer/src/state'
import { LinkGrabber } from '../../src/renderer/src/components/LinkGrabber'

// Test-only local bridge: deferred responses deliberately reproduce IPC races.
const listeners = new Set<(event: MainEvent) => void>()
const pending = new Map<number, (rows: CollectedLink[]) => void>()
let serial = 0
const params = new URLSearchParams(location.search)
const emit = (event: MainEvent): void => { for (const listener of listeners) listener(event) }
const fixture = {
  ready: false,
  downloadCalls: 0,
  pendingIds: (): number[] => [...pending.keys()],
  emit,
  resolve(id: number, rows: CollectedLink[]): void {
    const resolve = pending.get(id)
    if (!resolve) throw new Error('Unknown fixture request')
    pending.delete(id)
    resolve(rows)
  }
}
Object.assign(window, { browserInboxFixture: fixture })
window.pulse = {
  subscribe: listener => { listeners.add(listener); return () => listeners.delete(listener) },
  snapshot: async () => ({
    tasks: [], stats: {},
    settings: { language: params.get('lang') === 'fa' ? 'fa' : 'en', theme: 'dark', downloadDir: 'C:\\Downloads' },
    system: { maximized: false }
  }),
  browserReady: async () => {
    fixture.ready = true
    if (params.get('cold') === '1') emit({ type: 'navigate', view: 'links', linkIds: ['cold'] })
  },
  linksList: () => new Promise<CollectedLink[]>(resolve => pending.set(++serial, resolve)),
  linksDownload: async () => { fixture.downloadCalls++; return { added: 0, errors: [] } },
  connected: async () => { throw new Error('Unexpected advanced action in browser Inbox fixture') }
} as unknown as PulseAPI

function Fixture(): React.JSX.Element {
  const { ready, view, setView, query, setQuery } = useApp()
  return <main className="flex h-screen min-h-0 flex-col">
    <header className="flex shrink-0 gap-2 p-2">
      <label>Search <input id="fixture-search" value={query} onChange={event => setQuery(event.target.value)} /></label>
      <button id="fixture-open" onClick={() => setView('links')}>Show review</button>
      <button id="fixture-hide" onClick={() => setView('all')}>Hide review</button>
      <output id="fixture-view">{view}</output>
    </header>
    {ready && <div className={view === 'links' ? 'flex min-h-0 flex-1 flex-col' : 'hidden'}><LinkGrabber /></div>}
  </main>
}

createRoot(document.getElementById('root')!).render(<AppProvider><Fixture /></AppProvider>)
