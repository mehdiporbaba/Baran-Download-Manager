// Isolated native shell checks plus the real React progress UI. The UI tests
// deliberately block snapshot replies; passing proves ordering, not a claimed
// startup duration on the owner's installed Windows/WebView2 profile.
import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { createServer } from 'node:http'
import { copyFile, mkdir, readFile, readdir } from 'node:fs/promises'
import { join, resolve } from 'node:path'
import { build } from 'esbuild'
import { chromium } from 'playwright-core'

const uiOnly = process.argv.includes('--ui-only')
if (!uiOnly) {
  assert.equal(process.platform, 'win32', 'Native shell verification requires Windows; use --ui-only for isolated DOM checks')
  const directory = resolve('.tools/progress-window-integration', `${Date.now()}-${process.pid}`)
  await mkdir(directory, { recursive: true })
  const native = resolve('dist/native'), binary = join(native, 'Baran Download Manager.exe')
  const fixture = join(directory, 'ProgressWindowFixture.exe')
  const compile = spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`, [
    '/nologo', '/platform:x64', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Core.dll',
    `/r:${binary}`, `/r:${join(native, 'Microsoft.Web.WebView2.Core.dll')}`,
    `/r:${join(native, 'Microsoft.Web.WebView2.WinForms.dll')}`,
    `/out:${fixture}`, resolve('tests/ProgressWindowFixture.cs')
  ], { encoding: 'utf8' })
  assert.equal(compile.status, 0, compile.stdout + compile.stderr)
  for (const name of ['Baran Download Manager.exe', 'Microsoft.Web.WebView2.Core.dll', 'Microsoft.Web.WebView2.WinForms.dll', 'WebView2Loader.dll', 'HtmlAgilityPack.dll']) {
    await copyFile(join(native, name), join(directory, name))
  }
  const result = spawnSync(fixture, [join(directory, 'profile'), native], { encoding: 'utf8', windowsHide: true, timeout: 30000 })
  process.stdout.write(result.stdout || '')
  assert.equal(result.status, 0, result.stderr || String(result.error || 'Native progress fixture did not finish'))
}

const assets = resolve('out/renderer/assets')
const manifest = JSON.parse(await readFile(resolve('out/renderer/.vite/manifest.json'), 'utf8'))
assert.equal(manifest['progress.html']?.isEntry, true, 'the packaged renderer needs a dedicated progress entry')
assert.equal(manifest['index.html']?.isEntry, true, 'the main application entry remains available')
const progressImports = new Set()
function visit(key) {
  if (progressImports.has(key)) return
  assert.ok(manifest[key], `missing built import ${key}`)
  progressImports.add(key)
  for (const imported of [...(manifest[key].imports || []), ...(manifest[key].dynamicImports || [])]) visit(imported)
}
visit('progress.html')
assert.equal(progressImports.has('index.html'), false, 'opening a progress window cannot import the main application entry')
assert.ok([...progressImports].every(key => manifest[key].file !== manifest['index.html'].file), 'progress and main application bundles are distinct in the actual build')
console.log('PASS progress bundle: dedicated built HTML and import graph exclude the main application entry')
const styles = (await readdir(assets)).filter(name => name.endsWith('.css'))
assert.ok(styles.length, 'Build the renderer before checking the progress UI')
const css = (await Promise.all(styles.map(name => readFile(join(assets, name), 'utf8')))).join('\n')
const bundled = await build({ entryPoints: ['tests/fixtures/progress-window.tsx'], bundle: true, write: false, format: 'iife', platform: 'browser', target: 'es2022', jsx: 'automatic', tsconfig: 'tsconfig.web.json', define: { 'process.env.NODE_ENV': '"production"' } })
const javascript = bundled.outputFiles[0].text
const server = createServer((request, response) => {
  const url = new URL(request.url, 'http://127.0.0.1')
  response.setHeader('Cache-Control', 'no-store')
  response.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'none'")
  if (url.pathname === '/fixture.js') { response.writeHead(200, { 'Content-Type': 'text/javascript; charset=utf-8' }); response.end(javascript); return }
  if (url.pathname === '/fixture.css') { response.writeHead(200, { 'Content-Type': 'text/css; charset=utf-8' }); response.end(css); return }
  if (url.pathname !== '/') { response.writeHead(404); response.end(); return }
  response.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
  response.end('<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Isolated Baran progress fixture</title><link rel="stylesheet" href="/fixture.css"></head><body><div id="root"></div><script src="/fixture.js"></script></body></html>')
})
await new Promise((ok, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', ok) })
const origin = `http://127.0.0.1:${server.address().port}`
let browser
try {
  browser = await chromium.launch({ executablePath: process.env.BARAN_TEST_BROWSER_EXECUTABLE, channel: process.env.BARAN_TEST_BROWSER_CHANNEL || (process.platform === 'win32' ? 'msedge' : 'chromium'), headless: true })
  const context = await browser.newContext({ viewport: { width: 590, height: 600 }, reducedMotion: 'reduce' })
  await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort())
  const errors = [], page = await context.newPage()
  page.setDefaultTimeout(10000); page.on('pageerror', error => errors.push(error.message))
  // Model an occluded native WebView: animation callbacks do not run. The real
  // readiness fallback must still work without delaying the task UI itself.
  await page.addInitScript(() => {
    let serial = 0
    const originalRequest = window.requestAnimationFrame, originalCancel = window.cancelAnimationFrame
    window.restoreProgressFixtureFrames = () => { window.requestAnimationFrame = originalRequest; window.cancelAnimationFrame = originalCancel }
    window.requestAnimationFrame = () => ++serial; window.cancelAnimationFrame = () => {}
  })
  const start = async query => {
    await page.goto(`${origin}/?mode=progress&task=own&${query || ''}`)
    await page.waitForFunction(() => window.progressWindowFixture?.pendingIds().length > 0, null, { polling: 20 })
    return page.evaluate(() => window.progressWindowFixture.pendingIds()[0])
  }
  const tasks = () => page.locator('#progress-fixture-state').evaluate(node => JSON.parse(node.textContent))
  const resolveInitial = async id => {
    await page.evaluate(id => window.progressWindowFixture.resolve(id, window.progressWindowFixture.initial), id)
    // Macrotask barrier flushes the resolved Promise and React state update;
    // no animation frame or machine-speed performance threshold is assumed.
    await page.evaluate(() => new Promise(resolve => setTimeout(resolve, 0)))
    await page.locator('#progress-fixture-state').getAttribute('data-ready')
  }

  let pending = await start('lang=fa&theme=light')
  await page.getByRole('heading', { name: 'first.bin', exact: true }).waitFor()
  await page.getByRole('button', { name: 'توقف موقت', exact: true }).waitFor()
  assert.equal(await page.locator('body').innerText().then(text => /Preparing|در حال آماده‌سازی/.test(text)), false)
  assert.equal((await tasks())[0].downloaded, 1024, 'initial real task data is available while snapshot RPC is still blocked')
  const startup = await page.evaluate(() => ({ pending: window.progressWindowFixture.pendingIds().length, subscribed: window.progressWindowFixture.subscribedBeforeSnapshot, global: window.progressWindowFixture.globalSnapshotCalls, browser: window.progressWindowFixture.browserReadyCalls }))
  assert.deepEqual(startup, { pending: 1, subscribed: true, global: 0, browser: 0 }, 'progress starts independently of the global app snapshot and main-window/browser handshake')
  await page.waitForFunction(() => window.progressWindowFixture.viewReadyCalls > 0, null, { polling: 20 })
  assert.deepEqual(await page.evaluate(() => window.progressWindowFixture.readyViews[0]), { theme: 'light', language: 'fa', direction: 'rtl', fileName: 'first.bin' }, 'native readiness observes the real task and initial settings, even with animation frames occluded')
  await page.getByRole('button', { name: 'توقف موقت', exact: true }).click()
  await page.waitForFunction(() => window.progressWindowFixture.commands.length === 1)
  await page.getByRole('button', { name: 'پنهان‌کردن', exact: true }).click()
  assert.deepEqual(await page.evaluate(() => window.progressWindowFixture.commands), [{ method: 'pauseTask', args: ['own'] }, { method: 'windowControl', args: ['hide'] }], 'visible controls target the current task; Hide does not issue another download command')
  await page.evaluate(() => {
    const f = window.progressWindowFixture, old = f.initial.tasks[0]
    f.emit({ type: 'task:add', task: { ...old, id: 'foreign', name: 'foreign.bin', fileName: 'foreign.bin' } })
    f.emit({ type: 'task:update', task: { ...old, status: 'completed', downloaded: 4096, speed: 0, updatedAt: 3 } })
    f.emit({ type: 'settings', settings: { ...f.initial.settings, language: 'en', theme: 'dark' } })
  })
  await page.getByRole('button', { name: 'Open file', exact: true }).waitFor()
  await resolveInitial(pending)
  assert.deepEqual((await tasks()).map(row => [row.id, row.status, row.downloaded]), [['own', 'completed', 4096]], 'late initial reply cannot rewind completion or introduce another task')
  assert.equal(await page.locator('#progress-fixture-state').getAttribute('data-theme'), 'dark', 'late initial reply cannot rewind a newer settings event')
  assert.equal(await page.locator('#progress-fixture-state').getAttribute('data-language'), 'en')

  pending = await start()
  await page.evaluate(() => window.progressWindowFixture.emit({ type: 'task:remove', id: 'own' }))
  await page.getByText('This download no longer exists.', { exact: true }).waitFor()
  await resolveInitial(pending)
  assert.deepEqual(await tasks(), [], 'late initial reply cannot resurrect a removed task')

  pending = await start()
  await page.evaluate(() => {
    const f = window.progressWindowFixture
    f.emit({ type: 'task:update', task: { ...f.initial.tasks[0], status: 'error', error: 'Fixture transfer stopped', updatedAt: 4 } })
  })
  await page.getByText('Fixture transfer stopped', { exact: true }).first().waitFor()
  await resolveInitial(pending)
  assert.equal((await tasks())[0].status, 'error', 'late initial reply cannot hide a transfer error')
  await page.getByRole('button', { name: 'Resume', exact: true }).waitFor()
  assert.deepEqual(errors, [], 'progress startup, completion, removal and failure have no React exceptions')
  assert.equal(await page.evaluate(() => window.progressWindowFixture.globalSnapshotCalls), 0)
  await context.close()
  console.log('PASS progress UI: real first task before blocked snapshot, occluded readiness, Persian/light first view, scoped controls, foreign-event isolation and no late completion/removal/settings regression')
} finally {
  if (browser) await browser.close()
  server.closeAllConnections()
  await new Promise(resolve => server.close(resolve))
}
