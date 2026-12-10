import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { runInNewContext } from 'node:vm'
import { test } from 'node:test'

function extension(options: { enabled?: boolean; offline?: boolean; pauseFails?: boolean; allowed?: boolean; firefox?: boolean; oldDesktop?: boolean; url?: string; rules?: Record<string,unknown> } = {}) {
  const calls: string[] = []
  const event = { addListener() {} }
  const api = {
    runtime: { onInstalled: event, onMessage: event, async sendNativeMessage(_host: string, input: unknown) { calls.push('send'); assert.deepEqual(JSON.parse(JSON.stringify(input)), { action: 'import', urls: [options.url || 'https://example.com/file'], intent: 'download' }); if (options.offline) throw new Error('offline'); return { ok: true, count: 1, downloadPrompt: !options.oldDesktop } } },
    contextMenus: { onClicked: event },
    action: { async setBadgeText() {}, async setTitle() {} },
    storage: { local: { async get() { return { captureDownloads: options.enabled !== false,...options.rules } }, async set() {} } },
    permissions: { onAdded: event, async contains() { return options.allowed !== false } },
    downloads: {
      onCreated: event,
      async pause() { calls.push('pause'); if (options.pauseFails) throw new Error('completed') },
      async search() { return [{ state: 'in_progress', paused: true }] },
      async cancel() { calls.push('cancel') },
      async resume() { calls.push('resume') }
    }
  }
  const scope: any = { URL, TextEncoder, btoa, setTimeout, clearTimeout, ...(options.firefox ? { browser: api } : { chrome: api }) }
  runInNewContext(readFileSync('browser-extension/background.js', 'utf8'), scope)
  return { bind: scope.bindPanel, api: api as any, calls, capture: scope.captureDownload as (item: object) => Promise<void>, attachment: scope.captureAttachment as (details: object) => Promise<object>, cookieHeader: scope.cookieHeader as (cookies:object[],url:URL)=>string }
}
const item = { id: 1, state: 'in_progress', url: 'https://example.com/file' }

test('Chrome and Firefox handoff cancel only after a native acknowledgement', async () => {
  for (const firefox of [false, true]) {
    const ext = extension({ firefox }); await ext.capture(item)
    assert.deepEqual(ext.calls, ['pause', 'send', 'cancel'])
  }
})
test('offline handoff resumes the browser and failed pause never transfers a link', async () => {
  const offline = extension({ offline: true }); await offline.capture(item)
  assert.deepEqual(offline.calls, ['pause', 'send', 'resume'])
  const complete = extension({ pauseFails: true }); await complete.capture(item)
  assert.deepEqual(complete.calls, ['pause'])
})
test('handoff respects opt-out, permission, private downloads and non-transferable URLs', async () => {
  for (const options of [{ enabled: false }, { allowed: false }]) {
    const ext = extension(options); await ext.capture(item); assert.deepEqual(ext.calls, [])
  }
  const ext = extension()
  for (const patch of [{ incognito: true }, { byExtensionId: 'another-extension' }, { url: 'blob:https://example.com/id' }, { url: 'https://user:password@example.com/file' }, { state: 'complete' }]) await ext.capture({ ...item, ...patch })
  assert.deepEqual(ext.calls, [])
})
test('an old desktop cannot acknowledge a download prompt and the browser is resumed', async () => {
  const ext = extension({ oldDesktop: true }); await ext.capture(item)
  assert.deepEqual(ext.calls, ['pause', 'send', 'resume'])
})
const attachment = { url: item.url, method: 'GET', statusCode: 200, type: 'main_frame', tabId: 3, responseHeaders: [{ name: 'Content-Disposition', value: 'attachment; filename="file.zip"' }] }
test('Firefox attachment interception cancels only after durable native prompt acknowledgement', async () => {
  const ext = extension({ firefox: true }); const result = await ext.attachment(attachment)
  assert.deepEqual(JSON.parse(JSON.stringify(result)), { cancel: true }); assert.deepEqual(ext.calls, ['send'])
  for (const options of [{ offline: true }, { oldDesktop: true }, { enabled: false }, { allowed: false }]) {
    const failed = extension({ firefox: true, ...options }); assert.deepEqual(JSON.parse(JSON.stringify(await failed.attachment(attachment))), {})
  }
})
test('priority interception excludes private, background, POST, embedded and extension-owned requests', async () => {
  const ext = extension({ firefox: true })
  for (const patch of [{ incognito: true }, { tabId: -1 }, { method: 'POST' }, { type: 'xmlhttprequest' }, { type: 'image' }, { statusCode: 302 }, { responseHeaders: [] }, { originUrl: 'moz-extension://other/id' }]) await ext.attachment({ ...attachment, ...patch })
  assert.deepEqual(ext.calls, [])
})

test('Firefox captures CDN ZIP responses without attachment disposition and preserves the signed query', async () => {
  const url = 'https://edge.example/soft/Google.Chrome.x64.zip?1794937077&signature=a%2Bb'
  for (const type of ['application/zip', 'application/x-zip-compressed', 'application/octet-stream', '']) {
    const ext = extension({ firefox: true, url })
    const result = await ext.attachment({ ...attachment, url, responseHeaders: type ? [{ name: 'Content-Type', value: type }] : [] })
    assert.equal((result as { cancel?: boolean }).cancel, true)
    assert.deepEqual(ext.calls, ['send'])
  }
})

test('a ZIP-looking HTML challenge or redirect is never canceled as a binary response', async () => {
  const url = 'https://example.com/file.zip?token=123'
  for (const patch of [{ responseHeaders: [{ name: 'Content-Type', value: 'text/html; charset=utf-8' }] }, { statusCode: 302 }, { method: 'POST' }, { type: 'xmlhttprequest' }]) {
    const ext = extension({ firefox: true, url })
    const result = await ext.attachment({ ...attachment, url, responseHeaders: [{ name: 'Content-Type', value: 'application/zip' }], ...patch })
    assert.deepEqual(JSON.parse(JSON.stringify(result)), {})
    assert.deepEqual(ext.calls, [])
  }
  const failed = extension({ firefox: true, offline: true, url })
  assert.deepEqual(JSON.parse(JSON.stringify(await failed.attachment({ ...attachment, url, responseHeaders: [{ name: 'Content-Type', value: 'application/zip' }] }))), {})
})

test('literal browser exclusions and minimum known size keep downloads in the browser',async()=>{
  for(const [rules,patch] of [[{excludedHosts:['example.com']},{}],[{excludedExtensions:['.zip']},{filename:'C:/downloads/file.zip'}],[{minimumBytes:4096},{totalBytes:100}],[{minimumBytes:4096},{}]] as const){
    const ext=extension({rules});await ext.capture({...item,...patch});assert.deepEqual(ext.calls,[])
  }
})
test('authorized session cookie selection checks exact domain, path, expiry and partition state',()=>{
  const ext=extension()
  const base={name:'session',value:'fixture',domain:'.example.com',path:'/files',secure:true,hostOnly:false}
  const header=ext.cookieHeader([base,{...base,name:'wrong',domain:'.evil-example.com'},{...base,name:'path',path:'/file'},{...base,name:'private',partitionKey:{topLevelSite:'https://example.com'}},{...base,name:'expired',expirationDate:1},{...base,name:'inject',value:'x;y'}],new URL('https://cdn.example.com/files/archive.zip'))
  assert.equal(header,'session=fixture')
})

const streamInput = { ...attachment, requestId: '54', url: 'https://example.test/wp-admin/admin-post.php?action=export&_wpnonce=fixture',
  responseHeaders: [{ name: 'Content-Disposition', value: "attachment; filename*=UTF-8''report%20log.csv" },
    { name: 'Content-Type', value: 'text/csv' }, { name: 'Set-Cookie', value: 'fixture-must-not-transfer' }] }

function panelFixture(mode = '') {
  const ext = extension({ firefox: true })
  const requests: any[] = []
  let receipt = '', closed = false, reply: (r: object) => void
  const filter: any = {
    status: 'transferringdata',
    suspend() { this.status = 'suspended' },
    resume() { this.status = 'transferringdata' },
    write(value: Uint8Array) { receipt = new TextDecoder().decode(value) },
    close() { closed = true }
  }
  ext.api.webRequest = { filterResponseData: () => filter }
  ext.api.runtime.connectNative = () => ({
    onDisconnect: { addListener() {} },
    onMessage: { addListener(fn: typeof reply) { reply = fn } },
    disconnect() {},
    postMessage(message: any) {
      requests.push(message)
      const { action, offset = 0, data = '' } = message
      queueMicrotask(() => reply({
        ok: mode !== 'offline', token: 'a'.repeat(32), complete: action === 'panelEnd',
        offset: offset + Buffer.from(data, 'base64').length + (mode === 'bad' && action === 'panelChunk' ? 1 : 0)
      }))
    }
  })
  return { ...ext, attachment(details: object) { ext.bind(details); return ext.attachment(details) }, requests, filter, result: () => ({ receipt, closed }) }
}

test('Firefox streams the live WordPress and cPanel response without cookies, replay or duplicate downloads', async () => {
  for (const url of [streamInput.url, 'https://example.test:2083/cpsess4567/download']) {
    const ext = panelFixture()
    const response: any = await ext.attachment({ ...streamInput, url })
    assert.equal(response.cancel, undefined)
    assert.ok(response.responseHeaders.some((h: any) => h.value === 'inline'))
    const body = Buffer.alloc(195 * 1024, 213)
    ext.filter.ondata({ data: body })
    assert.equal(ext.filter.status, 'suspended')
    await new Promise(done => setImmediate(done))
    assert.equal(ext.filter.status, 'transferringdata')
    ext.filter.ondata({ data: Buffer.from('tail') })
    ext.filter.onstop()
    await new Promise(done => setImmediate(done))
    await ext.capture({ ...item, url })
    assert.deepEqual(ext.calls, [])
    assert.equal(ext.requests[0].fileName, 'report log.csv')
    assert.equal(ext.requests[0].size, -1)
    assert.doesNotMatch(JSON.stringify(ext.requests), /fixture-must-not-transfer/)
    assert.deepEqual(ext.requests.map(m => m.action), ['panelStart', 'panelChunk', 'panelChunk', 'panelChunk', 'panelChunk', 'panelEnd'])
    assert.deepEqual(Buffer.concat(ext.requests.slice(1,-1).map(m => Buffer.from(m.data, 'base64'))), Buffer.concat([body, Buffer.from('tail')]))
    assert.equal(ext.result().closed, true)
    assert.match(ext.result().receipt, /Saved in Baran/)
  }
})

test('Firefox refuses unsafe interception and aborts mismatched or incomplete panel transfers', async () => {
  const offline = panelFixture('offline')
  assert.equal(Object.keys(await offline.attachment(streamInput)).length, 0)
  for (const patch of [{ method: 'POST' }, { incognito: true }, { statusCode: 404 },
    { responseHeaders: [...streamInput.responseHeaders.slice(0, 1), { name:'Content-Type', value:'text/html' }] }]) {
    const ext = panelFixture()
    await ext.attachment({ ...streamInput, ...patch })
    assert.equal(ext.requests.length, 0)
  }
  for (const mode of ['bad', 'short']) {
    const ext = panelFixture(mode)
    await ext.attachment({ ...streamInput, responseHeaders: [...streamInput.responseHeaders, { name:'Content-Length', value:'42' }] })
    ext.filter.ondata({ data: Buffer.from('short') })
    ext.filter.onstop()
    await new Promise(done => setImmediate(done))
    assert.deepEqual(ext.requests.map(m => m.action), ['panelStart','panelChunk','panelAbort'])
    assert.match(ext.result().receipt, /interrupted/)
  }
})
