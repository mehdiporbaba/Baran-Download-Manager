import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { randomBytes, createHash } from 'node:crypto'
import { createSocket } from 'node:dgram'
import { createServer as createHttpServer } from 'node:http'
import { createServer, createConnection } from 'node:net'
import { mkdir, readFile, writeFile } from 'node:fs/promises'
import { resolve, join, dirname } from 'node:path'
import WebTorrent from 'webtorrent'
import bencode from 'bencode'
import { proveBoundTls } from './aria2-bound-tls.mjs'

assert.equal(process.platform, 'win32', 'This gate needs the actual Windows socket implementation')
const binary = resolve(process.argv[2] || 'dist/aria2-transport/aria2-baran/aria2c.exe')
const work = resolve('.tools/aria2-route-integration', `${Date.now()}-${process.pid}`)
await mkdir(work, { recursive: true })
const cleanEnv = Object.fromEntries(Object.entries(process.env).filter(([key]) => !/^(?:PSModulePath|WinPSModulePath|BARAN_ARIA2_ROUTES_FILE)$/i.test(key)))
const shell = join(process.env.SystemRoot, 'System32/WindowsPowerShell/v1.0/powershell.exe')
const adapterScript = String.raw`
$ErrorActionPreference='Stop'
Import-Module (Join-Path $PSHOME 'Modules/Microsoft.PowerShell.Utility/Microsoft.PowerShell.Utility.psd1')
Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class RouteProbe { [DllImport("iphlpapi.dll")] public static extern uint ConvertInterfaceIndexToLuid(uint index,out ulong luid); }'
$rows=@(foreach($nic in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
  if($nic.OperationalStatus -ne 'Up' -or $nic.NetworkInterfaceType -eq 'Loopback') {continue}
  $p=$nic.GetIPProperties(); $ip=@($p.UnicastAddresses | Where-Object {$_.Address.AddressFamily -eq 'InterNetwork' -and $_.Address.ToString() -notlike '169.254.*'})
  if(-not $ip.Count) {continue}; $index=$p.GetIPv4Properties().Index; [UInt64]$luid=0
  if([RouteProbe]::ConvertInterfaceIndexToLuid($index,[ref]$luid) -ne 0) {throw 'Cannot resolve interface LUID'}
  [pscustomobject]@{id=$nic.Id;address=$ip[0].Address.ToString();index=$index;luid=$luid.ToString('x16');gateway=($p.GatewayAddresses.Count -gt 0)}
})
if(-not $rows.Count) {throw 'No active non-loopback IPv4 adapter'}
$rows | Sort-Object -Property gateway -Descending | Select-Object -First 1 | ConvertTo-Json -Compress
`
const adapterResult = spawnSync(shell, ['-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(adapterScript, 'utf16le').toString('base64')], { encoding: 'utf8', env: cleanEnv, windowsHide: true, timeout: 20000 })
assert.equal(adapterResult.status, 0, adapterResult.stdout + adapterResult.stderr)
const route = JSON.parse(adapterResult.stdout.trim()), ip = route.address
assert.match(route.luid, /^[a-f0-9]{16}$/)
const policyText = `BARAN-ARIA2-IPV4-V1\n${ip}|${route.index}|${route.luid}|${ip}\n`
const policyFile = join(work, 'routes.txt'); await writeFile(policyFile, policyText, 'ascii')
const socketProbe = spawnSync(join(dirname(binary), 'baran-route-socket-probe.exe'), [], { encoding: 'utf8', env: { ...cleanEnv, BARAN_ARIA2_ROUTES_FILE: policyFile }, windowsHide: true, timeout: 15000 })
assert.equal(socketProbe.error, undefined, socketProbe.error?.message)
assert.equal(socketProbe.status, 0, socketProbe.stdout + socketProbe.stderr)
const socketProof = JSON.parse(socketProbe.stdout.trim())
assert.equal(socketProof.protocol, 'BARAN-ARIA2-IPV4-V1'); assert.equal(socketProof.socketInspection, true); assert.equal(socketProof.rpcIsolation, true); assert.equal(socketProof.failClosed, true)
const dnsRequests = [], tcpRequests = [], trackerRequests = [], udpRequests = [], dhtRequests = [], sockets = new Set(), children = new Set()
let compactPeer, seed, seeder, dns, trackerUdp, dht, http, peerProxy
function delay(ms) { return new Promise(done => setTimeout(done, ms)) }
function ipv4(value) { return String(value).replace(/^::ffff:/, '') }
async function listen(server, address = ip) { await new Promise((ok, no) => { server.once('error', no); server.listen(0, address, () => { server.removeListener('error', no); ok() }) }); return server.address().port }
async function bind(socket, port = 0) { await new Promise((ok, no) => { socket.once('error', no); socket.bind(port, ip, () => { socket.removeListener('error', no); ok() }) }); return socket.address().port }
async function engine(config, extra = []) {
  const reserve = createServer(), rpcPort = await listen(reserve, '127.0.0.1'); await new Promise(done => reserve.close(done))
  const secret = randomBytes(24).toString('hex'), folder = join(work, `engine-${randomBytes(8).toString('hex')}`)
  await mkdir(folder, { recursive: true })
  const args = ['--no-conf', '--enable-rpc=true', '--rpc-listen-all=false', '--rpc-allow-origin-all=false', `--rpc-listen-port=${rpcPort}`, `--rpc-secret=${secret}`, '--disable-ipv6=true', '--enable-dht=false', '--enable-dht6=false', '--enable-peer-exchange=false', '--bt-enable-lpd=false', '--seed-time=0', '--check-integrity=true', '--allow-overwrite=false', '--auto-file-renaming=false', '--file-allocation=none', '--listen-port=49152-65535', '--dht-listen-port=49152-65535', '--summary-interval=0', '--console-log-level=error', '--connect-timeout=3', '--timeout=3', '--max-tries=1', '--retry-wait=0', `--dir=${folder}`, ...extra]
  const child = spawn(binary, args, { cwd: folder, env: { ...cleanEnv, BARAN_ARIA2_ROUTES_FILE: config }, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] })
  children.add(child); let log = ''; child.stdout.on('data', x => { log += x }); child.stderr.on('data', x => { log += x })
  const exited = new Promise(done => child.once('exit', code => { children.delete(child); done(code) }))
  child.once('error', error => { log += error.message })
  async function rpc(method, ...values) {
    const response = await fetch(`http://127.0.0.1:${rpcPort}/jsonrpc`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ jsonrpc: '2.0', id: 'route-proof', method: `aria2.${method}`, params: [`token:${secret}`, ...values] }), signal: AbortSignal.timeout(3000) })
    const data = await response.json(); if (data.error) throw Error(data.error.message); return data.result
  }
  return { child, folder, rpc, exited, get log() { return log }, async ready() {
    let last
    for (let n = 0; n < 80; n++) { if (child.exitCode !== null) throw Error(`Route engine exited: ${log}`); try { return await rpc('getVersion') } catch (error) { last = error }; await delay(100) }
    throw Error(`No route RPC handshake: ${last}\n${log}`)
  }, async stop() { if (child.exitCode === null) { child.kill(); await exited } } }
}
async function waitStatus(client, gid, wanted, timeout = 30000) {
  const end = Date.now() + timeout
  while (Date.now() < end) { const status = await client.rpc('tellStatus', gid); if (status.status === wanted) return status; if (status.status === 'error') throw Error(`Transfer error ${status.errorCode}: ${status.errorMessage}\n${client.log}`); await delay(100) }
  throw Error(`Timed out waiting for ${wanted}\n${client.log}`)
}
try {
  dns = createSocket('udp4')
  dns.on('message', (message, remote) => {
    if (message.length < 17 || message.readUInt16BE(4) !== 1) return
    let offset = 12; const labels = []
    while (offset < message.length && message[offset] > 0) { const size = message[offset++]; if (size > 63 || offset + size >= message.length) return; labels.push(message.subarray(offset, offset + size).toString('ascii')); offset += size }
    offset++; if (offset + 4 > message.length) return
    const name = labels.join('.').toLowerCase(), type = message.readUInt16BE(offset)
    dnsRequests.push({ name, type, address: ipv4(remote.address) })
    const answer = name === 'baran-route.invalid' && type === 1
    const header = Buffer.alloc(12); message.copy(header, 0, 0, 2); header.writeUInt16BE(answer ? 0x8180 : 0x8183, 2); header.writeUInt16BE(1, 4); header.writeUInt16BE(answer ? 1 : 0, 6)
    const record = Buffer.from([0xc0, 0x0c, 0, 1, 0, 1, 0, 0, 0, 10, 0, 4, ...ip.split('.').map(Number)])
    dns.send(Buffer.concat([header, message.subarray(12, offset + 4), ...(answer ? [record] : [])]), remote.port, remote.address)
  })
  await bind(dns, 53)
  const payload = Buffer.alloc(1024 * 1024); for (let n = 0; n < payload.length; n++) payload[n] = (n * 73 + (n >>> 8)) % 251
  seeder = new WebTorrent({ dht: false, lsd: false, utp: false, natUpnp: false, natPmp: false, tracker: false })
  seed = await new Promise((ok, no) => { seeder.once('error', no); seeder.seed(payload, { name: 'route-private.bin', private: true, announce: [] }, ok) })
  peerProxy = createServer(socket => {
    tcpRequests.push(ipv4(socket.remoteAddress)); sockets.add(socket)
    const upstream = createConnection({ host: '127.0.0.1', port: seeder.torrentPort }); sockets.add(upstream)
    socket.on('error', () => upstream.destroy()); upstream.on('error', () => socket.destroy())
    socket.on('close', () => { sockets.delete(socket); upstream.destroy() }); upstream.on('close', () => { sockets.delete(upstream); socket.destroy() })
    socket.pipe(upstream); upstream.pipe(socket)
  })
  const peerPort = await listen(peerProxy)
  compactPeer = Buffer.alloc(6); Buffer.from(ip.split('.').map(Number)).copy(compactPeer); compactPeer.writeUInt16BE(peerPort, 4)
  http = createHttpServer((req, res) => {
    trackerRequests.push({ path: req.url, address: ipv4(req.socket.remoteAddress) })
    if (req.url.startsWith('/announce')) { const body = bencode.encode({ interval: 1, complete: 1, incomplete: 0, peers: compactPeer }); res.writeHead(200, { 'Content-Type': 'text/plain', 'Content-Length': body.length }); res.end(body) }
    else { res.writeHead(200, { 'Content-Length': payload.length }); res.end(payload) }
  })
  const httpPort = await listen(http)
  trackerUdp = createSocket('udp4')
  trackerUdp.on('message', (packet, remote) => {
    if (packet.length < 16) return; const action = packet.readUInt32BE(8), transaction = packet.readUInt32BE(12)
    udpRequests.push({ action, address: ipv4(remote.address) })
    const response = Buffer.alloc(action === 0 ? 16 : 26); response.writeUInt32BE(action, 0); response.writeUInt32BE(transaction, 4)
    if (action === 0) response.writeBigUInt64BE(0x1020304050607080n, 8)
    else if (action === 1) { response.writeUInt32BE(1, 8); response.writeUInt32BE(1, 16); compactPeer.copy(response, 20) }
    else return
    trackerUdp.send(response, remote.port, remote.address)
  })
  const udpPort = await bind(trackerUdp)
  dht = createSocket('udp4')
  dht.on('message', (packet, remote) => {
    try { const query = bencode.decode(packet); if (!query.t || Buffer.from(query.y).toString() !== 'q') return; dhtRequests.push(ipv4(remote.address)); dht.send(bencode.encode({ t: query.t, y: 'r', r: { id: Buffer.alloc(20, 0x51), nodes: Buffer.alloc(0) } }), remote.port, remote.address) } catch {}
  })
  const dhtPort = await bind(dht)
  const client = await engine(policyFile, ['--check-certificate=false', '--enable-dht=true', `--dht-entry-point=${ip}:${dhtPort}`])
  const handshake = await client.ready()
  assert.equal(handshake.baranRouteProtocol, 'BARAN-ARIA2-IPV4-V1'); assert.equal(handshake.baranRoutePolicyActive, true); assert.equal(Number(handshake.baranRouteCount), 1)
  const metadata = bencode.decode(Buffer.from(seed.torrentFile)); metadata.announce = Buffer.from(`http://baran-route.invalid:${httpPort}/announce`); metadata['announce-list'] = [[metadata.announce]]
  const gid = await client.rpc('addTorrent', Buffer.from(bencode.encode(metadata)).toString('base64'), [], { 'seed-time': '0', 'max-download-limit': '32768' })
  const listenerScript = `$ErrorActionPreference='Stop'; Import-Module (Join-Path $PSHOME 'Modules/NetTCPIP/NetTCPIP.psd1'); $rows=@(Get-NetTCPConnection -OwningProcess ${client.child.pid} -State Listen | ForEach-Object {[pscustomobject]@{kind='tcp';address=$_.LocalAddress;port=$_.LocalPort}}); $rows+=@(Get-NetUDPEndpoint -OwningProcess ${client.child.pid} | ForEach-Object {[pscustomobject]@{kind='udp';address=$_.LocalAddress;port=$_.LocalPort}}); ConvertTo-Json -InputObject $rows -Compress`
  const listenerResult = spawnSync(shell, ['-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(listenerScript, 'utf16le').toString('base64')], { encoding: 'utf8', env: cleanEnv, windowsHide: true, timeout: 20000 })
  assert.equal(listenerResult.status, 0, listenerResult.stdout + listenerResult.stderr)
  const listeners = JSON.parse(listenerResult.stdout.trim())
  assert.ok(listeners.some(x => x.kind === 'tcp' && x.address === '127.0.0.1'), 'RPC is loopback-only')
  assert.ok(listeners.some(x => x.kind === 'tcp' && x.address === ip), 'Peer listener is bound to the selected source')
  assert.ok(listeners.some(x => x.kind === 'udp' && x.address === ip), 'DHT/UDP socket is bound to the primary route')
  assert.ok(listeners.every(x => x.address === ip || x.kind === 'tcp' && x.address === '127.0.0.1'), 'No wildcard or IPv6 listener escapes the selected route')
  await client.rpc('changeOption', gid, { 'max-download-limit': '0' })
  const completed = await waitStatus(client, gid, 'complete')
  assert.ok((await readFile(completed.files[0].path)).equals(payload), 'HTTP tracker swarm output must match every payload byte')
  assert.ok(dnsRequests.some(x => x.name === 'baran-route.invalid' && x.type === 1), 'Hostname must be resolved through the selected DNS socket')
  assert.ok(trackerRequests.some(x => x.path.startsWith('/announce')), 'The real HTTP tracker must be contacted')
  assert.ok(tcpRequests.length > 0, 'Actual peer TCP transfer required')
  const udpMeta = bencode.decode(Buffer.from(seed.torrentFile)); udpMeta.announce = Buffer.from(`udp://${ip}:${udpPort}/announce`); udpMeta['announce-list'] = [[udpMeta.announce]]
  await client.rpc('removeDownloadResult', gid)
  const udpFolder = join(work, 'udp-download'); await mkdir(udpFolder)
  const udpGid = await client.rpc('addTorrent', Buffer.from(bencode.encode(udpMeta)).toString('base64'), [], { dir: udpFolder, 'seed-time': '0' })
  await waitStatus(client, udpGid, 'complete')
  assert.ok((await readFile(join(udpFolder, 'route-private.bin'))).equals(payload), 'UDP tracker swarm output must match every payload byte')
  assert.ok(udpRequests.some(x => x.action === 1), 'Actual UDP tracker announce required')
  for (let n = 0; n < 50 && !dhtRequests.length; n++) await delay(100)
  assert.ok(dhtRequests.length > 0, 'Actual local DHT bootstrap packet required')
  for (const address of [...dnsRequests.map(x => x.address), ...trackerRequests.map(x => x.address), ...tcpRequests, ...udpRequests.map(x => x.address), ...dhtRequests]) assert.equal(address, ip, 'All non-RPC sockets must use the selected source IPv4')
  assert.ok(dnsRequests.every(x => x.type === 1), 'No IPv6 DNS request or fallback')
  const before = trackerRequests.length
  const blocked = await client.rpc('addUri', [`http://baran-denied.invalid:${httpPort}/must-not-connect`], { out: 'denied.bin' })
  let rejected
  for (let n = 0; n < 100; n++) { rejected = await client.rpc('tellStatus', blocked); if (rejected.status === 'error') break; await delay(100) }
  assert.equal(rejected.status, 'error', 'Selected DNS NXDOMAIN must fail closed'); assert.equal(trackerRequests.length, before, 'NXDOMAIN must not lead to an HTTP fallback')
  assert.ok(dnsRequests.some(x => x.name === 'baran-denied.invalid'))
  const tlsProof = await proveBoundTls({ client, ip, work })
  await client.stop()
  for (const [label, text] of [
    ['wrong-interface', policyText.replace(`|${route.index}|`, '|4294967294|')],
    ['wrong-luid', policyText.replace(`|${route.luid}|`, '|ffffffffffffffff|')],
    ['foreign-source', policyText.replace(ip + '|', '192.0.2.123|')],
    ['missing-dns', policyText.replace('|' + ip + '\n', '|\n')],
    ['oversized-policy', 'X'.repeat(4097)],
    ['ipv6-source', policyText.replace(ip + '|', '::1|')]
  ]) {
    const path = join(work, label + '.txt'); await writeFile(path, text, 'ascii')
    const invalid = await engine(path); await assert.rejects(invalid.ready(), /exited|handshake/)
    const rejectedExit = await Promise.race([invalid.exited, delay(1000).then(() => null)])
    assert.notEqual(rejectedExit, null, label + ' must exit without fallback'); assert.notEqual(rejectedExit, 0, label + ' must report startup refusal'); await invalid.stop()
  }
  const proof = { schema: 1, passed: true, protocol: 'BARAN-ARIA2-IPV4-V1', fixture: 'aria2-route-windows-sockets', binarySha256: createHash('sha256').update(await readFile(binary)).digest('hex'), sourceIPv4: ip, interfaceIndex: route.index, routeCount: 1, dnsQueries: dnsRequests.length, tcpPeerConnections: tcpRequests.length, udpAnnounces: udpRequests.filter(x => x.action === 1).length, dhtPackets: dhtRequests.length, socketInspection: socketProof, listenerAddressesVerified: true, invalidPoliciesRejected: 6, nxDomainRejected: true, payloadBytes: payload.length, sha256: createHash('sha256').update(payload).digest('hex') }
  proof.tls = tlsProof
  await writeFile(join(dirname(binary), 'socket-proof.json'), JSON.stringify(proof) + '\n')
  console.log(JSON.stringify(proof))
  console.log('PASS routed aria2: real private swarm bytes, bound DNS/TCP/UDP/DHT/TLS, no certificate retrieval, loopback RPC, NXDOMAIN no fallback and invalid adapter/LUID/source/policy refusal; one physical adapter, no dual-uplink throughput claim')
} finally {
  for (const child of children) { if (child.exitCode === null) child.kill() }
  for (const socket of sockets) socket.destroy()
  if (seeder) await new Promise(done => seeder.destroy(done))
  if (http) { http.closeAllConnections(); await new Promise(done => http.close(done)) }
  if (peerProxy) await new Promise(done => peerProxy.close(done))
  for (const socket of [dns, trackerUdp, dht]) if (socket) { try { socket.close() } catch {} }
}
