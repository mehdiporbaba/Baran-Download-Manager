import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { createHash } from 'node:crypto'
import { createServer } from 'node:http'
import { copyFile, mkdir, readFile, writeFile } from 'node:fs/promises'
import { join, resolve } from 'node:path'

assert.equal(process.platform, 'win32', 'Native HTTP probe acceptance requires Windows')
const root = resolve('.tools/network-probe', `${Date.now()}-${process.pid}`)
await mkdir(root, { recursive: true })
const app = resolve('dist/native/Baran Download Manager.exe'), exe = join(root, 'NetworkProbeFixture.exe')
const build = spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`, [
  '/nologo', '/r:System.Core.dll', `/r:${app}`, `/out:${exe}`, resolve('tests/NetworkProbeFixture.cs')
], { encoding: 'utf8' })
assert.equal(build.status, 0, build.stdout + build.stderr)
await copyFile(app, join(root, 'Baran Download Manager.exe'))
await copyFile(resolve('dist/native/HtmlAgilityPack.dll'), join(root, 'HtmlAgilityPack.dll'))

const body = Buffer.alloc(96 * 1024)
for (let i = 0; i < body.length; i++) body[i] = (i * 19 + i % 251) & 255
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex')
const requests = [], sockets = new Set()
let redirectOrigin
function handler(source) {
  return (req, res) => {
    const url = new URL(req.url, 'http://fixture.invalid')
    requests.push({ source, path: url.pathname, query: url.search, headers: { ...req.headers } })
    const range = req.headers.range
    if (url.pathname === '/never-headers' || url.pathname === '/cancel' || (url.pathname === '/range-timeout' && range)) return
    if (url.pathname === '/redirect') { res.writeHead(302, { Location: `${redirectOrigin}/reject-400?signature=a%2Bb` }); res.end(); return }
    const refused = /^\/reject-(400|405|416|501)$/.exec(url.pathname)
    if ((refused || url.pathname === '/proxy' || url.pathname === '/empty') && range) {
      res.writeHead(refused ? +refused[1] : url.pathname === '/empty' ? 416 : 400, { 'Content-Length': 0, ...(url.pathname === '/empty' ? { 'Content-Range': 'bytes */0' } : {}) }); res.end(); return
    }
    if (/^\/terminal-(401|403|404|407)$/.test(url.pathname)) { res.writeHead(+url.pathname.slice(10), { 'Content-Length': 0 }); res.end(); return }
    if (url.pathname === '/always-reject') { res.writeHead(416, { 'Content-Length': 0 }); res.end(); return }
    if (url.pathname === '/bad-range') { res.writeHead(206, { 'Content-Range': `bytes 1-1/${body.length}`, 'Content-Length': 1 }); res.end(body.subarray(1, 2)); return }
    if (url.pathname === '/unsolicited-partial') {
      if (range) { res.writeHead(416, { 'Content-Length': 0 }); res.end(); return }
      res.writeHead(206, { 'Content-Range': `bytes 0-0/${body.length}`, 'Content-Length': 1 }); res.end(body.subarray(0, 1)); return
    }
    const payload = url.pathname === '/empty' ? Buffer.alloc(0) : body
    if (range) {
      res.writeHead(206, { 'Content-Range': `bytes 0-0/${payload.length}`, 'Content-Length': 1, ETag: '"probe-fixture"', 'Content-Type': 'application/octet-stream' }); res.end(payload.subarray(0, 1)); return
    }
    res.writeHead(200, { 'Content-Length': payload.length, ETag: '"probe-fixture"', 'Content-Type': 'application/octet-stream' }); res.end(payload)
  }
}
async function serve(source) {
  const server = createServer(handler(source))
  server.on('connection', socket => { sockets.add(socket); socket.on('close', () => sockets.delete(socket)) })
  await new Promise(done => server.listen(0, '127.0.0.1', done))
  return { server, origin: `http://127.0.0.1:${server.address().port}` }
}
const originServer = await serve('origin'), redirectServer = await serve('redirect'), proxyServer = await serve('proxy')
redirectOrigin = redirectServer.origin
let serial = 0
async function run(path, options = {}) {
  const id = ++serial, profile = join(root, `profile-${id}`), config = join(root, `case-${id}.json`)
  await mkdir(profile)
  await writeFile(config, JSON.stringify({ url: `${originServer.origin}${path}`, headerTimeout: 1500, ...options }))
  const output = await new Promise((resolveResult, reject) => {
    const child = spawn(exe, [profile, config], { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] })
    let stdout = '', stderr = ''
    const timeout = setTimeout(() => { child.kill(); reject(new Error(`Probe fixture deadline: ${path}`)) }, 20000)
    child.stdout.on('data', data => { stdout += data })
    child.stderr.on('data', data => { stderr += data })
    child.on('error', error => { clearTimeout(timeout); reject(error) })
    child.on('close', code => { clearTimeout(timeout); code === 0 ? resolveResult(stdout) : reject(new Error(`${path}: ${stderr || stdout}`)) })
  })
  const diagnostics = (await readFile(join(profile, 'diagnostics.jsonl'), 'utf8')).trim().split(/\r?\n/).map(line => JSON.parse(line.replace(/^\uFEFF/, '')))
  return { ...JSON.parse(output.trim().replace(/^\uFEFF/, '')), diagnostics }
}
function seen(path, source = 'origin') { return requests.filter(req => req.path === path && req.source === source) }
function rangedThenPlain(path, source = 'origin', count = 2) {
  const rows = seen(path, source)
  assert.equal(rows.length, count, `${path}: bounded request count`)
  assert.equal(rows[0].headers.range, 'bytes=0-0')
  for (const row of rows.slice(1)) assert.equal(row.headers.range, undefined, `${path}: recovered requests must stay whole-file`)
}
try {
  for (const status of [400, 405, 416, 501]) {
    const path = `/reject-${status}`, result = await run(`${path}?signature=a%2Bb`, { mode: 'download', sha256: sha256(body), headers: { Cookie: 'probe-fixture=synthetic', Referer: `${originServer.origin}/source` } })
    assert.equal(result.ok, true, JSON.stringify(result)); assert.equal(result.status, 'completed')
    assert.equal(result.sha256, sha256(body)); assert.equal(result.size, body.length); assert.equal(result.resumable, false)
    rangedThenPlain(path, 'origin', 3)
    for (const row of seen(path)) { assert.equal(row.query, '?signature=a%2Bb'); assert.equal(row.headers.cookie, 'probe-fixture=synthetic'); assert.equal(row.headers.referer, `${originServer.origin}/source`) }
    assert.equal(result.diagnostics.filter(row => row.event === 'probe.retry').length, 1)
  }
  const empty = await run('/empty', { mode: 'download', sha256: sha256(Buffer.alloc(0)) })
  assert.equal(empty.ok, true, JSON.stringify(empty)); assert.equal(empty.status, 'completed'); assert.equal(empty.size, 0); assert.equal(empty.sizeVerified, true)
  rangedThenPlain('/empty', 'origin', 3)
  const timed = await run('/range-timeout', { mode: 'download', sha256: sha256(body) })
  assert.equal(timed.ok, true, JSON.stringify(timed)); assert.equal(timed.sha256, sha256(body)); assert.equal(timed.resumable, false)
  rangedThenPlain('/range-timeout', 'origin', 3)
  const timeoutEvent = timed.diagnostics.find(row => row.event === 'request.error')
  assert.equal(timeoutEvent.fields.reason, 'header_timeout'); assert.equal(timeoutEvent.fields.canceled, false)
  assert.equal(timeoutEvent.fields.exceptions[0].webStatus, 'Timeout')
  assert.equal(timed.diagnostics.filter(row => row.event === 'probe.retry').length, 1)
  console.log('PASS native probe: 400/405/416/501 and header timeout recover once through plain GET; actual single-stream bytes and empty-file publication match SHA-256')

  for (const status of [401, 403, 404, 407]) {
    const path = `/terminal-${status}`, result = await run(path)
    assert.equal(result.ok, false); assert.match(result.message, new RegExp(`HTTP ${status}`)); assert.equal(seen(path).length, 1)
  }
  const malformed = await run('/bad-range'); assert.equal(malformed.ok, false); assert.match(malformed.message, /Invalid range probe/); assert.equal(seen('/bad-range').length, 1)
  const unsolicited = await run('/unsolicited-partial'); assert.equal(unsolicited.ok, false); assert.match(unsolicited.message, /Unexpected partial/); rangedThenPlain('/unsolicited-partial')
  const refused = await run('/always-reject'); assert.equal(refused.ok, false); assert.match(refused.message, /HTTP 416/); rangedThenPlain('/always-reject')
  const never = await run('/never-headers'); assert.equal(never.ok, false); assert.equal(never.webStatus, 'Timeout'); assert.equal(never.canceled, false); assert.match(never.message, /response headers/); rangedThenPlain('/never-headers')
  assert.equal(never.diagnostics.filter(row => row.event === 'probe.retry').length, 1)
  const canceled = await run('/cancel', { cancelAfter: 500, headerTimeout: 5000 })
  assert.equal(canceled.ok, false); assert.equal(canceled.canceled, true); assert.equal(canceled.type, 'System.OperationCanceledException'); assert.equal(seen('/cancel').length, 1)
  assert.equal(canceled.diagnostics.filter(row => row.event === 'probe.retry').length, 0)
  console.log('PASS native probe: auth/not-found/proxy refusal and malformed206 remain hard failures; plain fallback is bounded, internal timeout is typed correctly, and user cancellation never retries')

  const proxied = await run('/proxy', { url: 'http://unreachable-fixture.invalid/proxy?signature=a%2Bb', proxy: proxyServer.origin, mode: 'download', sha256: sha256(body) })
  assert.equal(proxied.ok, true, JSON.stringify(proxied)); assert.equal(proxied.sha256, sha256(body)); rangedThenPlain('/proxy', 'proxy', 3)
  assert.equal(seen('/proxy').length, 0, 'fallback must not bypass configured proxy')
  const route = proxied.diagnostics.find(row => row.event === 'proxy.resolved')
  assert.equal(route.fields.networkMode, 'manual'); assert.equal(route.fields.proxyEnabled, true); assert.equal(route.fields.proxyLoopback, true)
  assert.equal(route.fields.transport, 'http'); assert.equal(route.fields.port, proxyServer.server.address().port)
  assert.match(route.fields.proxyEndpointHash, /^[a-f0-9]{20}$/); assert.ok(!JSON.stringify(route).includes(proxyServer.origin), 'proxy endpoint must be fingerprinted')
  const redirected = await run('/redirect', { headers: { Cookie: 'probe-fixture=synthetic', Authorization: 'Bearer fixture-only', Referer: `${originServer.origin}/source` } })
  assert.equal(redirected.ok, true, JSON.stringify(redirected)); assert.equal(redirected.metadata.resumable, false)
  rangedThenPlain('/redirect'); rangedThenPlain('/reject-400', 'redirect')
  for (const row of seen('/reject-400', 'redirect')) {
    assert.equal(row.headers.cookie, undefined); assert.equal(row.headers.authorization, undefined); assert.equal(row.headers.referer, undefined); assert.equal(row.query, '?signature=a%2Bb')
  }
  console.log('PASS native probe: fallback preserves the selected proxy and signed query; cross-origin redirects strip cookie/authorization/referrer on both attempts')
} finally {
  for (const socket of sockets) socket.destroy()
  await Promise.all([originServer, redirectServer, proxyServer].map(({ server }) => new Promise(done => server.close(done))))
}
