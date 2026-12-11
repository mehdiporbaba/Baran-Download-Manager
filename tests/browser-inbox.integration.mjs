// Real React/DOM regression for native Inbox events. Native-host persistence is
// covered separately; this isolated bridge controls snapshot order and timing.
import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile, readdir } from 'node:fs/promises'
import { resolve, join } from 'node:path'
import { build } from 'esbuild'
import { chromium } from 'playwright-core'

const assetDir = resolve('out/renderer/assets')
const styles = (await readdir(assetDir)).filter(name => name.endsWith('.css'))
assert.ok(styles.length, 'Build the renderer before running browser Inbox UI checks')
const css = (await Promise.all(styles.map(name => readFile(join(assetDir, name), 'utf8')))).join('\n')
const bundled = await build({ entryPoints: ['tests/fixtures/browser-inbox.tsx'], bundle: true, write: false, format: 'iife', platform: 'browser', target: 'es2022', jsx: 'automatic', tsconfig: 'tsconfig.web.json', define: { 'process.env.NODE_ENV': '"production"' } })
const js = bundled.outputFiles[0].text
const server = createServer((req, res) => {
  const url = new URL(req.url, 'http://127.0.0.1')
  res.setHeader('Cache-Control', 'no-store')
  res.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'none'")
  if (url.pathname === '/fixture.js') { res.writeHead(200, { 'Content-Type': 'text/javascript; charset=utf-8' }); res.end(js); return }
  if (url.pathname === '/fixture.css') { res.writeHead(200, { 'Content-Type': 'text/css; charset=utf-8' }); res.end(css); return }
  if (url.pathname !== '/') { res.writeHead(404); res.end(); return }
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
  res.end('<!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Baran isolated browser Inbox fixture</title><link rel="stylesheet" href="/fixture.css"></head><body><div id="root"></div><script src="/fixture.js"></script></body></html>')
})
await new Promise((ok, fail) => { server.once('error', fail); server.listen(0, '127.0.0.1', ok) })
const origin = `http://127.0.0.1:${server.address().port}`
const old = { id: 'existing', url: 'https://files.example.test/existing.zip?key=old%26query&part=1', fileName: 'existing.zip', source: 'package', packageName: 'Existing', status: 'new' }
const first = { id: 'first', url: 'https://files.example.test/first.bin?token=value%2Fone&part=2', fileName: 'first.bin', source: 'browser', status: 'new' }
const second = { id: 'second', url: 'https://files.example.test/second.bin?token=second%26value&part=3', fileName: 'second.bin', source: 'browser', status: 'new' }
const cold = { id: 'cold', url: 'https://files.example.test/cold.zip?key=cold%26query&part=4', fileName: 'cold.zip', source: 'browser', status: 'new' }
const rows = [old, first, second]
const draft = 'Keep this draft\nhttps://manual.example.test/file?key=keep%26it&n=9'
const latest = async (page, after = 0) => {
  await page.waitForFunction(after => window.browserInboxFixture.pendingIds().some(id => id > after), after)
  return page.evaluate(() => Math.max(...window.browserInboxFixture.pendingIds()))
}
const respond = (page, id, items) => page.evaluate(({ id, items }) => window.browserInboxFixture.resolve(id, items), { id, items })
const nextPaint = page => page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))))
let browser
try {
  browser = await chromium.launch({ executablePath: process.env.BARAN_TEST_BROWSER_EXECUTABLE, channel: process.env.BARAN_TEST_BROWSER_CHANNEL || (process.platform === 'win32' ? 'msedge' : 'chromium'), headless: true })
  const context = await browser.newContext({ viewport: { width: 1100, height: 760 }, reducedMotion: 'reduce' })
  await context.route('**/*', route => new URL(route.request().url()).origin === origin ? route.continue() : route.abort())
  const page = await context.newPage(), errors = []
  page.setDefaultTimeout(10000); page.on('pageerror', error => errors.push(error.message))
  await page.goto(origin)
  await page.waitForFunction(() => window.browserInboxFixture.ready)
  let request = await latest(page)
  await respond(page, request, [old])
  await page.locator('#fixture-open').click()
  await page.getByRole('checkbox', { name: old.fileName, exact: true }).waitFor()
  await page.locator('#link-text').fill(draft)
  await page.getByRole('textbox', { name: 'File extension filter' }).fill('.rar')
  await page.locator('select').filter({ has: page.locator('option[value="Existing"]') }).selectOption('Existing')
  await page.locator('#fixture-search').fill('does-not-match')
  assert.equal(await page.locator('tbody tr').count(), 0, 'pre-existing filters hide mismatched rows')

  await page.evaluate(() => window.browserInboxFixture.emit({ type: 'links:changed' }))
  const staleBeforeImport = await latest(page, request)
  await page.locator('#fixture-hide').click()
  await page.evaluate(() => {
    window.browserInboxFixture.emit({ type: 'links:changed' })
    window.browserInboxFixture.emit({ type: 'navigate', view: 'links', linkIds: ['first', 'existing', 'first'] })
  })
  // links:changed starts one read and the retained navigation intent starts a
  // second. Wait for the latter rather than depending on browser paint timing.
  request = await latest(page, staleBeforeImport + 1)
  await respond(page, request, rows)
  await page.waitForFunction(value => document.querySelector('#link-text').value.includes(value), first.url)
  assert.equal(await page.locator('#link-text').inputValue(), `${draft}\n${old.url}\n${first.url}`, 'grouped import merges canonical URLs without erasing draft or queries')
  assert.equal(await page.locator('#fixture-search').inputValue(), '')
  assert.equal(await page.getByRole('textbox', { name: 'File extension filter' }).inputValue(), '')
  assert.equal(await page.locator('select').filter({ has: page.locator('option[value="Existing"]') }).inputValue(), '')
  assert.equal(await page.getByRole('checkbox', { name: first.fileName, exact: true }).isChecked(), true)
  assert.equal(await page.getByRole('checkbox', { name: old.fileName, exact: true }).isChecked(), true)
  assert.equal(await page.getByRole('checkbox', { name: second.fileName, exact: true }).isChecked(), false)
  await respond(page, staleBeforeImport, [])
  await nextPaint(page)
  assert.equal(await page.locator('tbody tr').count(), 3, 'a stale pre-import response cannot erase imported rows')

  // Two reads within the same mounted effect must also reject the older result.
  await page.evaluate(() => window.browserInboxFixture.emit({ type: 'links:changed' }))
  const older = await latest(page, request)
  await page.evaluate(() => window.browserInboxFixture.emit({ type: 'links:changed' }))
  request = await latest(page, older)
  await respond(page, request, rows)
  await respond(page, older, [])
  await nextPaint(page)
  assert.equal(await page.locator('tbody tr').count(), 3, 'latest snapshot wins when IPC responses arrive out of order')

  const beforeDuplicate = await page.locator('#link-text').inputValue()
  await page.getByRole('checkbox', { name: first.fileName, exact: true }).uncheck()
  await page.evaluate(() => window.browserInboxFixture.emit({ type: 'navigate', view: 'links', linkIds: ['first'] }))
  request = await latest(page, request)
  await respond(page, request, rows)
  await page.waitForFunction(() => document.querySelector('input[aria-label="first.bin"]').checked)
  assert.equal(await page.locator('#link-text').inputValue(), beforeDuplicate, 'sending an existing link again does not duplicate its draft text')

  // Rapid separate sends before the first reload finishes retain both intents.
  await page.evaluate(() => {
    window.browserInboxFixture.emit({ type: 'navigate', view: 'links', linkIds: ['second'] })
    window.browserInboxFixture.emit({ type: 'navigate', view: 'links', linkIds: ['first'] })
  })
  request = await latest(page, request)
  await respond(page, request, rows)
  await page.waitForFunction(value => document.querySelector('#link-text').value.includes(value), second.url)
  assert.equal(await page.locator('#link-text').inputValue(), `${beforeDuplicate}\n${second.url}`)
  assert.equal(await page.getByRole('checkbox', { name: first.fileName, exact: true }).isChecked(), true)
  assert.equal(await page.getByRole('checkbox', { name: second.fileName, exact: true }).isChecked(), true)
  assert.equal(await page.evaluate(() => window.browserInboxFixture.downloadCalls), 0, 'receiving links must never start downloads')

  await page.goto(`${origin}/?cold=1&lang=fa`)
  await page.waitForFunction(() => window.browserInboxFixture.ready)
  request = await latest(page)
  await respond(page, request, [cold])
  await page.waitForFunction(value => document.querySelector('#link-text').value === value, cold.url)
  assert.equal(await page.locator('#fixture-view').textContent(), 'links')
  assert.equal(await page.getByRole('checkbox', { name: cold.fileName, exact: true }).isChecked(), true)
  await nextPaint(page)
  assert.equal(await page.evaluate(() => document.activeElement?.id), 'link-text', 'incoming links focus the populated paste area')
  assert.equal(await page.locator('#link-text').getAttribute('dir'), 'ltr', 'Persian UI preserves LTR URLs')
  assert.equal(await page.evaluate(() => window.browserInboxFixture.downloadCalls), 0)
  assert.deepEqual(errors, [], 'no renderer errors across imports or cold start')
  await context.close()
  console.log('PASS browser Inbox UI: grouped/single/duplicate sends, draft and signed-query preservation, stale-response rejection, filter clearing, cold-start/Persian focus, no automatic downloads')
} finally {
  if (browser) await browser.close()
  server.closeAllConnections()
  await new Promise(resolve => server.close(resolve))
}
