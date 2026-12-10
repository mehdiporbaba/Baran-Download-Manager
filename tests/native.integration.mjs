import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { deflateRawSync } from 'node:zlib'
import { createServer, get } from 'node:http'
import { spawn, spawnSync } from 'node:child_process'
import { createInterface } from 'node:readline'
import { mkdir, readdir, readFile, writeFile, stat } from 'node:fs/promises'
import { resolve, join } from 'node:path'
import WebTorrent from 'webtorrent'
import { Server as TrackerServer } from 'bittorrent-tracker'
import { createServer as createTcpServer, createConnection } from 'node:net'
const profile = resolve('.tools/native-integration', `${Date.now()}-${process.pid}`)
const nativePipeName = `baran-native-integration-${Date.now()}-${process.pid}`
const automationPipeName = `${nativePipeName}-automation`
const downloads = join(profile, 'downloads')
await mkdir(downloads, { recursive: true })
const fixtureDirectory = join(profile, 'bin'); await mkdir(fixtureDirectory, { recursive: true })
const archiveFixture = join(fixtureDirectory, '7z.exe')
const archiveCompiled = spawnSync(process.env.WINDIR + '\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe', ['/nologo','/target:exe','/out:'+archiveFixture,resolve('tests/ArchiveToolFixture.cs')], {encoding:'utf8'})
assert.equal(archiveCompiled.status,0,archiveCompiled.stdout+archiveCompiled.stderr)
const mediaFixture = join(fixtureDirectory, 'yt-dlp.exe')
const compiled = spawnSync(`${process.env.WINDIR}\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe`, ['/nologo', '/target:exe', `/out:${mediaFixture}`, resolve('tests/NativeMediaFixture.cs')], { encoding: 'utf8' })
assert.equal(compiled.status, 0, compiled.stdout + compiled.stderr)
await writeFile(join(fixtureDirectory, 'gallery-dl.exe'), await readFile(mediaFixture))
const payload = Buffer.alloc(256 * 1024)
const multiPayload = Buffer.alloc(2 * 1024 * 1024)
let seeded = 0x125ad73b; for(let i=0;i<multiPayload.length;i++){seeded ^= seeded<<13;seeded ^= seeded>>>17;seeded ^= seeded<<5;multiPayload[i]=seeded&255}
for (let i = 0; i < payload.length; i++) payload[i] = (i * 31 + i % 251) % 256
const largePayload=Buffer.alloc(24*1024*1024);for(let i=0;i<largePayload.length;i++){seeded^=seeded<<13;seeded^=seeded>>>17;seeded^=seeded<<5;largePayload[i]=seeded&255}
let blockStalled=false;let hedgeRequests=0,hedgeLoserClosed=false;
function zipCrc(bytes){let crc=0xffffffff;for(const byte of bytes){crc^=byte;for(let i=0;i<8;i++)crc=(crc>>>1)^((crc&1)?0xedb88320:0)}return (crc^0xffffffff)>>>0}
function makeZip(entries){
  const local=[],central=[];let offset=0
  for(const entry of entries){
    const name=Buffer.from(entry.name),data=Buffer.from(entry.data),method=entry.deflate?8:0,packed=method?deflateRawSync(data):data,crc=entry.bad?(zipCrc(data)^1)>>>0:zipCrc(data)
    const l=Buffer.alloc(30);l.writeUInt32LE(0x04034b50);l.writeUInt16LE(20,4);l.writeUInt16LE(2048,6);l.writeUInt16LE(method,8);l.writeUInt32LE(crc,14);l.writeUInt32LE(packed.length,18);l.writeUInt32LE(data.length,22);l.writeUInt16LE(name.length,26)
    const c=Buffer.alloc(46);c.writeUInt32LE(0x02014b50);c.writeUInt16LE(0x0314,4);c.writeUInt16LE(20,6);c.writeUInt16LE(2048,8);c.writeUInt16LE(method,10);c.writeUInt32LE(crc,16);c.writeUInt32LE(packed.length,20);c.writeUInt32LE(data.length,24);c.writeUInt16LE(name.length,28);c.writeUInt32LE(0x81a40000,38);c.writeUInt32LE(offset,42)
    local.push(l,name,packed);central.push(c,name);offset+=l.length+name.length+packed.length
  }
  const cd=Buffer.concat(central),end=Buffer.alloc(22);end.writeUInt32LE(0x06054b50);end.writeUInt16LE(entries.length,8);end.writeUInt16LE(entries.length,10);end.writeUInt32LE(cd.length,12);end.writeUInt32LE(offset,16)
  return Buffer.concat([...local,cd,end])
}
const zipBody=makeZip([{name:'skip.bin',data:multiPayload},{name:'docs/hello.txt',data:'Baran ZIP fixture',deflate:true},{name:'../escape.txt',data:'unsafe'},{name:'CON.txt',data:'unsafe'}])
const badZipBody=makeZip([{name:'broken.txt',data:'CRC mismatch',bad:true}])
const repairZip=makeZip([{name:'large.bin',data:multiPayload},{name:'repair.txt',data:'Repair this member'}])
const repairBad=Buffer.from(repairZip),repairMemberOffset=30+'large.bin'.length+multiPayload.length+30+'repair.txt'.length
repairBad[repairMemberOffset]^=0xff
let zipReadBytes=0,zipTag='"zip-v1"';
let modifiedDate='Tue, 01 Dec 2026 00:00:00 GMT';
const rarCorpus=JSON.parse(await readFile(resolve('tests/fixtures/plexo-rar-volumes.json'),'utf8'));
const rarBodies=new Map(rarCorpus.files.map(f=>[f.name,Buffer.from(f.base64,'base64')]));
const requests = []
let diagnosticSuccessId, diagnosticErrorId, diagnosticBrowserStreamId
let remoteTorrentMetadata, origin, redirectReceived = [], budgetActive=0, budgetPeak=0, refusedAt=0, retriedAt=0;
const redirectTarget=createServer((req,res)=>{redirectReceived.push(req.headers);res.writeHead(200,{'Content-Length':payload.length,'Content-Type':'application/octet-stream'});res.end(payload)})
await new Promise(done=>redirectTarget.listen(0,'127.0.0.1',done))
const otherOrigin=`http://127.0.0.1:${redirectTarget.address().port}`;
const rateServer=createServer((req,res)=>{
  const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||"");
  const start=match?+match[1]:0,end=match?+match[2]:multiPayload.length-1;
  if(end!==0&&!refusedAt){refusedAt=Date.now();res.writeHead(429,{"Retry-After":"1"});res.end();return}
  if(end!==0&&!retriedAt)retriedAt=Date.now();
  const headers={ETag:'"rate-only-fixture"',"Content-Length":end-start+1};if(match)headers["Content-Range"]="bytes "+start+"-"+end+"/"+multiPayload.length;
  res.writeHead(match?206:200,headers);res.end(multiPayload.subarray(start,end+1));
});
await new Promise(done=>rateServer.listen(0,"127.0.0.1",done));
const rateOrigin=`http://127.0.0.1:${rateServer.address().port}`;
const server = createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost'); requests.push({ path: url.pathname, range: req.headers.range, ifRange: req.headers['if-range'], userAgent:req.headers['user-agent'],language:req.headers['accept-language'] })
  if(url.pathname==='/wp-admin/admin-post.php'){
    res.writeHead(400,{'Content-Type':'text/html'});res.end('<html><body>Fixture export requires its browser response</body></html>');return
  }
  if(url.pathname.startsWith('/date-bound')){
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:multiPayload.length-1;
    const h={'Last-Modified':modifiedDate,'Content-Length':end-start+1};
    if(url.pathname==='/date-bound-digest')h['Repr-Digest']='sha-256=:'+createHash('sha256').update(multiPayload).digest('base64')+':';
    if(match)h['Content-Range']='bytes '+start+'-'+end+'/'+multiPayload.length;
    res.writeHead(match?206:200,h);res.end(multiPayload.subarray(start,end+1));return;
  }
  if(['/zip-candidate.zip','/zip-invalid.zip','/zip-repair.zip','/zip-repair-bad.zip'].includes(url.pathname)){
    const body=url.pathname==='/zip-candidate.zip'?zipBody:url.pathname==='/zip-repair.zip'?repairZip:url.pathname==='/zip-repair-bad.zip'?repairBad:badZipBody,tag=url.pathname==='/zip-candidate.zip'?zipTag:url.pathname.includes('repair')?'"repair-v1"':'"zip-invalid"';
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:body.length-1;
    if(start<0||end>=body.length||end<start){res.writeHead(416);res.end();return}
    const headers={ETag:tag,'Content-Type':'application/zip','Content-Length':end-start+1};
    if(match)headers['Content-Range']='bytes '+start+'-'+end+'/'+body.length;
    zipReadBytes+=end-start+1;res.writeHead(match?206:200,headers);res.end(body.subarray(start,end+1));return;
  }
  if(url.pathname==='/block-tail'||url.pathname==='/block-hedge'){
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:largePayload.length-1;
    const h={ETag:'"adaptive-fixture"','Content-Length':end-start+1};
    if(match)h['Content-Range']='bytes '+start+'-'+end+'/'+largePayload.length;
    res.writeHead(match?206:200,h);
    if(url.pathname==='/block-hedge'&&start===0&&end===128*1024-1){
      hedgeRequests++;if(hedgeRequests===1){res.flushHeaders();res.on('close',()=>{hedgeLoserClosed=true});return;}
    }
    if(url.pathname==='/block-tail'&&start===0&&end>0){
      // A slow first segment with a much faster sibling. Split after a
      // completed chunk, not while another worker is writing it.
      let cursor=start;const timer=setInterval(()=>{if(res.destroyed){clearInterval(timer);return}const next=Math.min(cursor+65536,end+1);res.write(largePayload.subarray(cursor,next));cursor=next;if(cursor>end){clearInterval(timer);res.end()}},35)
      res.on('close',()=>clearInterval(timer));return;
    }
    res.end(largePayload.subarray(start,end+1));return;
  }
  if(url.pathname==='/block-queue'||url.pathname==='/block-stall'){
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:largePayload.length-1;
    const h={ETag:'"block-fixture"','Content-Length':end-start+1};
    if(match)h['Content-Range']='bytes '+start+'-'+end+'/'+largePayload.length;
    res.writeHead(match?206:200,h);
    if(url.pathname==='/block-stall'&&end!==0&&!blockStalled){blockStalled=true;res.flushHeaders();return;}
    res.end(largePayload.subarray(start,end+1));return
  }
  if(url.pathname.startsWith('/real-rar/')){
    const name=decodeURIComponent(url.pathname.slice('/real-rar/'.length));const body=rarBodies.get(name);
    if(!body){res.writeHead(404);res.end();return}
    res.writeHead(200,{'Content-Length':body.length,'Content-Type':'application/octet-stream'});res.end(body);return
  }
  if(url.pathname==='/redirect-private'){res.writeHead(302,{Location:otherOrigin+'/file'});res.end();return}
  if(url.pathname.startsWith('/budget-')){
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:multiPayload.length-1;
    if(url.pathname==='/budget-rate'&&end!==0&&!refusedAt){refusedAt=Date.now();res.writeHead(429,{'Retry-After':'1'});res.end();return}
    if(url.pathname==='/budget-rate'&&end!==0&&!retriedAt)retriedAt=Date.now();
    const headers={ETag:'"budget-fixture"','Content-Length':end-start+1};
    if(match)headers['Content-Range']='bytes '+start+'-'+end+'/'+multiPayload.length;
    budgetActive++;budgetPeak=Math.max(budgetPeak,budgetActive);
    let counted=true;const release=()=>{if(counted){counted=false;budgetActive--}};
    res.on('finish',release);res.on('close',release);
    res.writeHead(match?206:200,headers);setTimeout(()=>res.end(multiPayload.subarray(start,end+1)),120);return
  }
  if(url.pathname.startsWith('/server-digest-')){
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:payload.length-1;
    const hash=createHash('sha256').update(url.pathname.endsWith('bad')?Buffer.from('different'):payload).digest('base64');
    const headers={ETag:'"digest-fixture"','Content-Length':end-start+1};
    if(match)headers['Content-Range']='bytes '+start+'-'+end+'/'+payload.length;
    if(url.pathname.endsWith('range-only'))headers['Content-Digest']='sha-256=:'+createHash('sha256').update(payload.subarray(start,end+1)).digest('base64')+':';
    else headers['Repr-Digest']='sha-256=:'+hash+':';
    res.writeHead(match?206:200,headers);res.end(payload.subarray(start,end+1));return
  }
  if (url.pathname === '/opaque-verification-download') {
    const text = 'google-site-verification: google-fixture.html';
    res.writeHead(200, { 'Content-Type': 'text/html', 'Content-Disposition': 'attachment; filename="google-fixture.html"', 'Content-Length': Buffer.byteLength(text) }); res.end(text); return;
  }
  if (url.pathname==='/html-disguised.zip' || url.pathname==='/allowed.html') { const html='<html><body>Authorized page fixture</body></html>';res.writeHead(200,{'Content-Type':'text/html','Content-Length':Buffer.byteLength(html)});res.end(html);return }
  if (url.pathname === '/stall-body') {
    const range = /^bytes=(\d+)-(\d+)$/.exec(req.headers.range || '')
    const start = range ? +range[1] : 0, end = range ? +range[2] : payload.length-1
    res.writeHead(range ? 206 : 200, { ETag: '"stall-test"', 'Content-Range': `bytes ${start}-${end}/${payload.length}`, 'Content-Length': end-start+1, 'Content-Type': 'application/octet-stream' })
    if (start === 0 && end === 0) res.end(payload.subarray(0,1))
    else { res.flushHeaders(); res.write(payload.subarray(start,start+1)) }
    return
  }
  if (url.pathname === '/no-validator' || url.pathname === '/missing-validator') {
    const match = /^bytes=(\d+)-(\d+)$/.exec(req.headers.range || '');
    const start = match ? +match[1] : 0, end = match ? +match[2] : multiPayload.length-1;
    const headers = {'Content-Type':'application/octet-stream', 'Content-Length':end-start+1};
    if (match) headers['Content-Range'] = `bytes ${start}-${end}/${multiPayload.length}`;
    if (url.pathname === '/missing-validator' && start === 0 && end === 0) headers.ETag = '"probe-only"';
    res.writeHead(match ? 206 : 200, headers); res.end(multiPayload.subarray(start,end+1)); return;
  }
  if (url.pathname.startsWith('/queue-')) {
    const match = /^bytes=(\d+)-(\d+)$/.exec(req.headers.range || '');
    const start = match ? +match[1] : 0, end = match ? +match[2] : payload.length-1;
    const headers = {ETag:'"queue-fixture"', 'Content-Length':end-start+1};
    if (match) headers['Content-Range'] = `bytes ${start}-${end}/${payload.length}`;
    res.writeHead(match ? 206 : 200, headers);
    if (start === 0 && end === 0) res.end(payload.subarray(0,1)); else setTimeout(()=>res.end(payload.subarray(start,end+1)),1200);
    return;
  }
  if (url.pathname === '/expired') { res.writeHead(403); res.end(); return }
  if (url.pathname === '/fresh' && req.headers['x-baran-test'] !== 'keep') { res.writeHead(401); res.end(); return }
  if (url.pathname === '/metadata.torrent' && remoteTorrentMetadata) { res.writeHead(200, { 'Content-Type': 'application/x-bittorrent', 'Content-Length': remoteTorrentMetadata.length }); res.end(remoteTorrentMetadata); return }
  if (url.pathname === '/unknown-confirmed' || url.pathname === '/unknown-short') {
    const tag='"unknown-size-fixture"';
    if (req.headers.range === 'bytes=0-0') { res.writeHead(206,{'Content-Range':'bytes 0-0/*','Content-Length':1,ETag:tag}); res.end(payload.subarray(0,1)); return }
    const match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    if(match){const start=+match[1], end=Math.min(+match[2],payload.length-1);res.writeHead(206,{'Content-Range':'bytes '+start+'-'+end+'/'+payload.length,'Content-Length':end-start+1,ETag:tag});res.end(payload.subarray(start,end+1));return}
    const got=url.pathname==='/unknown-short'?payload.length-4096:payload.length;
    res.writeHead(200,{'Content-Type':'application/octet-stream',ETag:tag});res.write(payload.subarray(0,got));res.end();return
  }
  if (url.pathname.startsWith('/archive-fixture-')) {
    const body=Buffer.from('BARAN-ARCHIVE-'+url.pathname.slice('/archive-fixture-'.length));
    res.writeHead(200,{'Content-Type':'application/octet-stream','Content-Length':body.length});res.end(body);return
  }
  if (url.pathname === '/unknown') {
    if (req.headers.range) { res.writeHead(206, { 'Content-Range': 'bytes 0-0/*', 'Content-Length': 1 }); res.end(payload.subarray(0, 1)) }
    else { res.writeHead(200, { 'Content-Type': 'application/octet-stream' }); res.write(payload.subarray(0, 100)); res.end(payload.subarray(100)) }
    return
  }
  if (url.pathname === '/folder/') { res.writeHead(200, { 'Content-Type': 'text/html' }); res.end('<a href="file.zip?sig=a%2Bb">file</a><a href="nested/">nested</a><a href="/outside/">outside</a>'); return }
  if (url.pathname === '/folder/nested/') { res.writeHead(200, { 'Content-Type': 'text/html' }); res.end('<a href="../">cycle</a><a href="second.pdf">second</a>'); return }
  if (url.pathname.startsWith('/outside/')) { res.writeHead(500); res.end(); return }
  if (url.pathname === '/folder/redirect/') { res.writeHead(302, { Location: '/outside/' }); res.end(); return }
  const body = url.pathname === '/multi-limit' ? multiPayload : url.pathname === '/lying' ? Buffer.alloc(payload.length, 1) : payload
  const etag = url.pathname === '/different' ? '"different"' : '"baran-native-test"'
  const match = /^bytes=(\d+)-(\d+)$/.exec(req.headers.range || '')
  let start = 0, end = body.length - 1
  if (match && url.pathname !== '/no-range') { start = +match[1]; end = +match[2]; res.writeHead(206, { ETag: etag, 'Content-Range': `bytes ${start}-${end}/${body.length}`, 'Content-Length': end - start + 1, 'Content-Type': 'application/octet-stream' }) }
  else res.writeHead(200, { ETag: etag, 'Content-Length': body.length, 'Content-Type': 'application/octet-stream' })
  res.end(body.subarray(start, end + 1))
})
await new Promise(done => server.listen(0, '127.0.0.1', done))
origin = `http://127.0.0.1:${server.address().port}`
let proxied = 0
const proxy = createServer((req, res) => {
  proxied++
  const incoming = new URL(req.url)
  const forward = get(`${origin}${incoming.pathname}${incoming.search}`, { headers: req.headers }, response => { res.writeHead(response.statusCode, response.headers); response.pipe(res) })
  forward.on('error', error => { res.writeHead(502); res.end(error.message) })
})
await new Promise(done => proxy.listen(0, '127.0.0.1', done))
let socksConnections = 0
const socksSockets = new Set()
const socks = createTcpServer(socket => {
  socksSockets.add(socket); socket.on('close', () => socksSockets.delete(socket)); socket.on('error', () => {})
  let buffered = Buffer.alloc(0), stage = 0
  const receive = chunk => {
    buffered = Buffer.concat([buffered, chunk])
    if (stage === 0) { if (buffered.length < 3) return; assert.equal(buffered[0], 5); buffered = buffered.subarray(3); socket.write(Buffer.from([5, 0])); stage = 1 }
    if (stage !== 1 || buffered.length < 5) return
    const hostLength = buffered[3] === 3 ? buffered[4] : buffered[3] === 1 ? 4 : 16
    const prefix = buffered[3] === 3 ? 5 : 4, length = prefix + hostLength + 2
    if (buffered.length < length) return
    assert.equal(buffered[1], 1); socksConnections++; stage = 2
    const remainder = buffered.subarray(length)
    socket.removeListener('data', receive)
    const remote = createConnection({ host: '127.0.0.1', port: server.address().port }, () => {
      socket.write(Buffer.from([5, 0, 0, 1, 127, 0, 0, 1, 0, 0])); if (remainder.length) remote.write(remainder); socket.pipe(remote); remote.pipe(socket)
    })
    remote.on('error', () => socket.destroy()); socket.on('close', () => remote.destroy())
  }
  socket.on('data', receive)
})
await new Promise(done => socks.listen(0, '127.0.0.1', done))
const partialPath = join(downloads, 'legacy.bin')
const partial = Buffer.alloc(payload.length)
payload.copy(partial, 0, 0, 65536); payload.copy(partial, 131072, 131072, 163840)
await writeFile(`${partialPath}.pulse-part`, partial)
const meta = { version: 1, finalUrl: `${origin}/expired`, size: payload.length, etag: '"baran-native-test"', resumable: true, segments: [{ start: 0, end: 131072, position: 65536 }, { start: 131072, end: payload.length, position: 163840 }], downloaded: 98304, savedAt: Date.now() }
await writeFile(`${partialPath}.pulse-meta`, JSON.stringify(meta))
const state = { version: 1, settings: { downloadDir: downloads, launchAtStartup: false, notifyOnComplete: false, maxConcurrent: 2 }, tasks: [{ id: 'legacy', kind: 'http', url: `${origin}/expired`, headers: { 'X-Baran-Test': 'keep' }, name: 'legacy.bin', fileName: 'legacy.bin', filePath: partialPath, dir: downloads, size: payload.length, downloaded: 98304, resumable: true, status: 'paused', createdAt: Date.now(), updatedAt: Date.now(), order: 1 }] }
await writeFile(join(profile, 'pulse-state.json'), JSON.stringify(state))
const fixtureEnvironment = Object.fromEntries(Object.entries(process.env).filter(([key])=>key.toLowerCase()!=='path'))
const child = spawn(resolve('dist/native/Baran Download Manager.exe'), ['--test-driver', '--profile', profile], { windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'], env: { ...fixtureEnvironment, PATH: `${fixtureDirectory};${process.env.WINDIR}\\System32`, BARAN_NATIVE_TEST_PIPE: nativePipeName, BARAN_AUTOMATION_TEST_PIPE: automationPipeName } })
let tracker, seeder, occupiedPeerPort
let serial = 0; const pending = new Map(); const tasks = new Map(); const phases = new Map(); const errors = []; const browserPrompts = []; const browserImports = []
child.stderr.on('data', value => errors.push(value.toString()))
createInterface({ input: child.stdout }).on('line', line => {
  let value; try { value = JSON.parse(line) } catch { errors.push(line); return }
  if (value.event?.task) { tasks.set(value.event.task.id, value.event.task); const seen=phases.get(value.event.task.id)||new Set(); seen.add(value.event.task.status); phases.set(value.event.task.id,seen) }
  if (value.event?.type === 'open-add') browserPrompts.push(value.event.url)
  if (value.event?.type === 'navigate' && value.event.view === 'links') browserImports.push(value.event.linkIds)
  const request = pending.get(value.id); if (!request) return
  pending.delete(value.id); clearTimeout(request.timeout)
  if (value.error) request.reject(new Error(value.error)); else request.resolve(value.result)
})
const exited = new Promise(done => child.once('exit', code => { for (const request of pending.values()) request.reject(new Error(`Native driver exited ${code}: ${errors.join('\n')}`)); pending.clear(); done(code) }))
function invoke(method, ...args) {
  return new Promise((resolveRequest, reject) => {
    const id = ++serial; const timeout = setTimeout(() => { pending.delete(id); reject(new Error(`Native IPC timeout: ${method}: ${errors.join('\n')}`)) }, 20000)
    pending.set(id, { resolve: resolveRequest, reject, timeout }); child.stdin.write(JSON.stringify({ id, method, args }) + '\n')
  })
}
async function waitTask(id, status = 'completed', timeout = 10000) {
  const end = Date.now() + timeout
  while (Date.now() < end) {
    const snapshot = await invoke('snapshot'); const task = snapshot.tasks.find(row => row.id === id)
    if (task?.status === status) return task
    if (task?.status === 'error' && status !== 'error') throw new Error(task.error)
    await new Promise(done => setTimeout(done, 50))
  }
  throw new Error(`Task ${id} did not become ${status}`)
}
try {
  const snapshot = await invoke('snapshot')
  assert.equal(snapshot.system.runtime.electron, '')
  assert.equal(snapshot.tasks[0].downloaded, 98304)
  assert.equal(await readFile(join(profile, 'pulse-state.before-native.json'), 'utf8'), JSON.stringify(state))
  console.log('PASS native: legacy profile copied before migration; saved partial offsets retained')
  const hostPath = join(profile, 'NativeHostTest.exe')
  const hostBuild = spawnSync(`${process.env.WINDIR}\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe`, ['/nologo', '/target:exe', '/define:TEST', `/out:${hostPath}`, resolve('browser-extension/native-host/NativeHost.cs')], { encoding: 'utf8' })
  assert.equal(hostBuild.status, 0, hostBuild.stdout + hostBuild.stderr)
  async function sendBrowser(message) {
  const host = spawn(hostPath, [], { windowsHide: true, stdio: ['pipe', 'pipe', 'pipe'], env: { ...process.env, BARAN_NATIVE_TEST_PIPE: nativePipeName } })
  const hostBytes = []; host.stdout.on('data', bytes => hostBytes.push(bytes))
  const hostDone = new Promise(done => host.once('close', done))
  const nativeMessage = Buffer.from(JSON.stringify(message))
  const nativeHeader = Buffer.alloc(4); nativeHeader.writeUInt32LE(nativeMessage.length); host.stdin.end(Buffer.concat([nativeHeader, nativeMessage]))
  assert.equal(await hostDone, 0)
  const reply = Buffer.concat(hostBytes); assert.equal(reply.readUInt32LE(), reply.length - 4)
  return JSON.parse(reply.subarray(4).toString())
  }
  const ping = await sendBrowser({ action: 'ping' }); assert.equal(ping.ok, true); assert.equal(ping.downloadPrompt, true)
  assert.equal(ping.panelTransfer, true)
  const verificationUrl = 'https://search.google.com/u/2/search-console/verification-download?resource_id=https%3A%2F%2Fexample.com%2F';
  const beforeVerification = (await invoke('linksList')).length;
  const verificationReply = await sendBrowser({ action: 'import', intent: 'download', urls: [verificationUrl] });
  assert.equal(verificationReply.ok, false);
  assert.match(verificationReply.error, /browser session/);
  assert.equal((await invoke('linksList')).length, beforeVerification, 'session-bound file must not enter Inbox or acknowledge capture');
  assert.equal(ping.version, JSON.parse(await readFile('package.json', 'utf8')).version, 'browser handshake must identify the packaged desktop version')
  const contextUrl = 'https://example.com/native-host-test.zip'
  assert.deepEqual(await sendBrowser({ action: 'import', urls: [contextUrl] }), { ok: true, count: 1 })
  assert.equal(browserPrompts.length, 0, 'collecting links must not open a download prompt')
  const contextRow = (await invoke('linksList')).find(link => link.url === contextUrl)
  assert.ok(contextRow)
  const groupedUrls = ['https://example.com/group-one.rar?signature=a%2Bb', 'https://example.com/group-two.rar']
  assert.deepEqual(await sendBrowser({ action: 'import', urls: groupedUrls }), { ok: true, count: 2 })
  const groupedRows = (await invoke('linksList')).filter(link => groupedUrls.includes(link.url))
  assert.equal(groupedRows.length, 2, 'grouped context-menu URLs must reach the durable Inbox unchanged')
  assert.equal(browserImports.length, 0, 'cold-start import focus must wait for renderer readiness')
  const captureUrl = 'https://example.com/captured.zip'
  assert.deepEqual(await sendBrowser({ action: 'import', intent: 'download', urls: [captureUrl] }), { ok: true, count: 1, downloadPrompt: true })
  const capturedRow=(await invoke('linksList')).find(link=>link.url===captureUrl)
  assert.ok(capturedRow)
  assert.ok(JSON.parse(await readFile(join(profile, 'baran-inbox.json'), 'utf8')).links.some(link => link.id===capturedRow.id && link._baranProtectedV1 && !('url' in link)))
  assert.equal(browserPrompts.length, 0, 'a cold-start prompt must wait for renderer readiness')
  await invoke('browserReady'); assert.deepEqual(browserPrompts, [captureUrl])
  assert.equal(browserImports.length, 1, 'all pending context-menu imports must be delivered when the renderer is ready')
  assert.deepEqual([...browserImports[0]].sort(), [contextRow.id, ...groupedRows.map(link => link.id)].sort())
  await invoke('browserReady')
  assert.equal(browserImports.length, 1, 'renderer readiness must not replay an already consumed import')
  assert.deepEqual(await sendBrowser({ action: 'import', urls: [contextUrl, groupedUrls[0], contextUrl + '#same-link', 'not-a-url'] }), { ok: true, count: 0 })
  await invoke('snapshot')
  assert.equal(browserImports.length, 2)
  assert.deepEqual([...browserImports[1]].sort(), [contextRow.id, groupedRows.find(link => link.url === groupedUrls[0]).id].sort(), 'duplicate URLs must focus their existing canonical Inbox rows')
  await sendBrowser({ action: 'import', intent: 'download', urls: [captureUrl] })
  await invoke('snapshot'); assert.deepEqual(browserPrompts, [captureUrl, captureUrl])
  assert.equal((await sendBrowser({ action: 'import', intent: 'download', urls: [] })).ok, false)
  console.log('PASS native: capture persists before acknowledgement, waits for renderer readiness, and opens New download even for an existing inbox URL')
  console.log('PASS native: compiled browser host forwards a framed request to the native engine and receives a durable inbox acknowledgement')
  console.log('PASS native: single and grouped context-menu imports preserve URLs and focus canonical Inbox rows after cold start or duplicate sends')
  await invoke('resumeTask', 'legacy'); await waitTask('legacy', 'error')
  assert.deepEqual(await readFile(`${partialPath}.pulse-part`), partial)
  const saved = await readFile(`${partialPath}.pulse-meta`, 'utf8')
  for (const path of ['different', 'no-range', 'lying']) {
    await assert.rejects(invoke('replaceUrl', 'legacy', `${origin}/${path}`))
    assert.equal(await readFile(`${partialPath}.pulse-meta`, 'utf8'), saved)
  }
  await invoke('replaceUrl', 'legacy', `${origin}/fresh?token=new`)
  const updated = JSON.parse(await readFile(`${partialPath}.pulse-meta`, 'utf8'))
  assert.equal(updated.segments[0].position, 65536); assert.equal(updated.segments[1].position, 163840)
  assert.ok(updated._baranProtectedV1 && !('finalUrl' in updated)); assert.ok(!JSON.stringify(updated).includes('token=new'))
  const beforeRecapture = await invoke('snapshot')
  const recapture = await invoke('connected', 'browserRecaptureBegin', { id: 'legacy' })
  const beforeRecaptureMeta = await readFile(`${partialPath}.pulse-meta`, 'utf8')
  const wrongRecapture = await sendBrowser({ action: 'recapture', ticket: recapture.ticket, url: `${origin}/different` })
  assert.equal(wrongRecapture.ok, false, 'a browser recapture must verify the same partial file')
  assert.equal(await readFile(`${partialPath}.pulse-meta`, 'utf8'), beforeRecaptureMeta)
  assert.deepEqual(await readFile(`${partialPath}.pulse-part`), partial)
  const recaptured = await sendBrowser({ action: 'recapture', ticket: recapture.ticket, url: `${origin}/file?recapture=1` })
  assert.deepEqual(recaptured, { ok: true, replaced: true, paused: true })
  const afterRecapture = await invoke('snapshot'), recapturedTask = afterRecapture.tasks.find(task => task.id === 'legacy')
  assert.equal(afterRecapture.tasks.length, beforeRecapture.tasks.length, 'recapture must reuse the selected task')
  assert.equal(recapturedTask.status, 'paused'); assert.equal(recapturedTask.url, `${origin}/file?recapture=1`)
  const recapturedMeta = JSON.parse(await readFile(`${partialPath}.pulse-meta`, 'utf8'))
  assert.equal(recapturedMeta.segments[0].position, 65536); assert.equal(recapturedMeta.segments[1].position, 163840)
  assert.equal((await sendBrowser({ action: 'recapture', ticket: recapture.ticket, url: `${origin}/file?recapture=2` })).ok, false, 'successful recapture tickets are single use')
  assert.equal((await invoke('snapshot')).tasks.find(task => task.id === 'legacy').url, `${origin}/file?recapture=1`)
  console.log('PASS native: browser recapture verifies identity, preserves partial offsets on rejection, replaces only the selected paused task and rejects ticket replay')
  requests.length = 0; await invoke('resumeTask', 'legacy'); await waitTask('legacy')
  assert.deepEqual(await readFile(partialPath), payload)
  assert.ok(requests.some(req => req.range === 'bytes=65536-131071'))
  assert.ok(requests.some(req => req.range === `bytes=163840-${payload.length - 1}`))
  console.log('PASS native: expired links preserve data; wrong files and missing Range rejected; refreshed multi-segment download completes byte-for-byte')
  // Any attempt to fetch the authenticated URLs again will open a TCP connection,
  // even if the client rejects the local endpoint before a TLS handshake.
  let replayAttempts = 0
  const panelServer = createTcpServer(socket => { replayAttempts++; socket.destroy() })
  await new Promise(done => panelServer.listen(0, '127.0.0.1', done))
  try {
    const panelOrigin = 'https://127.0.0.1:' + panelServer.address().port
    const wordpress = panelOrigin + '/wp-admin/admin-post.php?action=export&_wpnonce=fixture'
    const cpanel = panelOrigin + '/cpsess1234567890/frontend/theme/filemanager/download?file=backup.bin'
    const priorInbox = (await invoke('linksList')).length
    const priorPrompts = browserPrompts.length
    const panelStart = (fileName, size, options = {}) => sendBrowser({
      action: 'panelStart', url: wordpress, fileName, size, contentType: 'application/octet-stream', ...options
    })
    async function beginPanel(fileName, size, options) {
      const response = await panelStart(fileName, size, options)
      assert.equal(response.ok, true, response.error)
      assert.ok(typeof response.token === 'string' && response.token.length > 0)
      assert.equal(response.offset, 0)
      return response.token
    }
    const panelChunk = (token, offset, bytes) => sendBrowser({ action: 'panelChunk', token, offset, data: bytes.toString('base64') })
    const panelEnd = (token, offset) => sendBrowser({ action: 'panelEnd', token, offset })
    const checkUnpublished = fileName => assert.rejects(stat(join(downloads, fileName)), { code: 'ENOENT' })
    const report = Buffer.from('id,result\r\n1,success\r\n')
    for (const { fileName, bytes, size, options } of [
      { fileName: 'browser-report.csv', bytes: report, size: report.length, options: { contentType: 'text/csv' } },
      { fileName: 'browser-backup.bin', bytes: payload, size: -1, options: { url: cpanel } }
    ]) {
      const token = await beginPanel(fileName, size, options)
      const live = (await invoke('snapshot')).tasks.find(task => task.fileName === fileName)
      assert.equal(live.status, 'downloading')
      assert.equal(live.resumable, false)
      assert.equal(new URL(live.url).href, panelOrigin + '/')
      for (let offset = 0; offset < bytes.length; offset += 96 * 1024) {
        const block = bytes.subarray(offset, offset + 96 * 1024)
        const receipt = await panelChunk(token, offset, block)
        assert.equal(receipt.ok, true, receipt.error)
        assert.equal(receipt.offset, offset + block.length)
      }
      await checkUnpublished(fileName)
      const end = await panelEnd(token, bytes.length)
      assert.equal(end.ok, true, end.error)
      assert.equal(end.complete, true)
      assert.equal(end.offset, bytes.length)
      assert.equal((await panelEnd(token, bytes.length)).ok, false, 'completed token must not be reusable')
      const matches = (await invoke('snapshot')).tasks.filter(task => task.fileName === fileName)
      assert.equal(matches.length, 1)
      const [task] = matches
      assert.equal(task.id, live.id)
      assert.equal(task.status, 'completed')
      assert.equal(task.size, bytes.length)
      assert.equal(task.downloaded, bytes.length)
      assert.equal(new URL(task.url).href, panelOrigin + '/')
      assert.deepEqual(await readFile(task.filePath), bytes)
    }
    const badStarts = [
      { url: panelOrigin + '/wp-content/uploads/public.bin' },
      { contentType: 'text/html; charset=utf-8' },
      { finalUrl: 'https://other.example/wp-admin/admin-post.php?action=export' }
    ]
    for (const [index, options] of badStarts.entries()) {
      const name = 'browser-rejected-' + index + '.bin'
      assert.equal((await panelStart(name, report.length, options)).ok, false)
      await checkUnpublished(name)
    }
    for (const { failure, size = -1, offset = 0, bytes = report, rejectChunk = false } of [
      { failure: 'truncated', size: report.length + 1 },
      { failure: 'aborted', size: report.length },
      { failure: 'out-of-order', offset: 1, rejectChunk: true },
      { failure: 'oversize', bytes: payload.subarray(0, 96 * 1024 + 1), rejectChunk: true },
      { failure: 'disguised-html', bytes: Buffer.from('<!DOCTYPE html><html><body>Log in</body></html>'), rejectChunk: true }
    ]) {
      const name = 'browser-' + failure + '.bin'
      const token = await beginPanel(name, size)
      assert.equal((await panelChunk(token, offset, bytes)).ok, !rejectChunk, failure)
      if (failure === 'aborted') assert.equal((await sendBrowser({ action: 'panelAbort', token })).ok, true)
      assert.equal((await panelEnd(token, bytes.length)).ok, false, failure)
      await checkUnpublished(name)
      const failed = (await invoke('snapshot')).tasks.find(task => task.fileName === name)
      assert.equal(failed.status, 'error')
      await assert.rejects(invoke('resumeTask', failed.id))
      if(failure==='aborted')diagnosticBrowserStreamId=failed.id
    }
    assert.ok(!(await readdir(downloads)).some(name => name.startsWith('.baran-panel-')), 'temporary data must be discarded')
    assert.doesNotMatch(JSON.stringify((await invoke('snapshot')).tasks), /_wpnonce=fixture|cpsess1234567890/)
    assert.equal((await invoke('linksList')).length, priorInbox)
    assert.equal(browserPrompts.length, priorPrompts)
    assert.equal(replayAttempts, 0, 'desktop must consume Firefox bytes without replaying the private URL')
    console.log('PASS native: authenticated WordPress and cPanel bytes saved exactly once, no URL replay, incomplete or unsafe transfers rejected')
  } finally {
    await new Promise(done => panelServer.close(done))
  }
  const sessionUrlTask = await invoke('addDownload', {url: `${origin}/wp-admin/admin-post.php?action=export&_wpnonce=diagnostic-fixture`, kind:'http', fileName:'url-only-export.bin'})
  await waitTask(sessionUrlTask.id,'error')
  await invoke('pauseTask',sessionUrlTask.id)
  await invoke('resumeTask',sessionUrlTask.id)
  await waitTask(sessionUrlTask.id,'error')
  let provenance=[]
  const provenanceDeadline=Date.now()+5000
  while(Date.now()<provenanceDeadline){
    const files=(await readdir(join(profile,'diagnostics'))).filter(name=>/^events(?:\.[1-4])?\.jsonl$/.test(name))
    const text=await Promise.all(files.map(name=>readFile(join(profile,'diagnostics',name),'utf8')))
    // The writer is active; a trailing partial line is not yet a log record.
    provenance=text.flatMap(value=>value.slice(0,value.lastIndexOf('\n')+1).split(/\r?\n/).filter(Boolean).map(line=>JSON.parse(line)))
    if(provenance.some(row=>row.taskId===sessionUrlTask.id&&row.component==='task'&&row.event==='resume.requested'))break
    await new Promise(done=>setTimeout(done,25))
  }
  for(const [id,browserStream,requiresBrowser] of [['legacy',false,false],[sessionUrlTask.id,false,true],[diagnosticBrowserStreamId,true,true]]){
    assert.ok(id,'browser transfer fixture must identify its task')
    for(const event of ['start','resume.requested']){
      const actual=provenance.filter(row=>row.taskId===id&&row.component==='task'&&row.event===event)
      assert.ok(actual.length>0,`${id} emits ${event} through the real native engine`)
      assert.ok(actual.every(row=>row.fields.kind==='http'&&row.fields.browserStream===browserStream&&row.fields.requiresBrowser===requiresBrowser),`${event} distinguishes a URL request from a live browser response`)
    }
  }
  assert.ok(requests.some(req=>req.path==='/wp-admin/admin-post.php'),'the URL-only case actually exercised HTTP')
  assert.ok(!provenance.some(row=>row.taskId===diagnosticBrowserStreamId&&row.component==='http'),'a refused live-response resume must not replay its URL')
  assert.ok(!JSON.stringify(provenance).includes('diagnostic-fixture'),'provenance must retain query redaction')
  console.log('PASS native: emitted start/resume diagnostics distinguish direct URLs, session-bound URLs and live browser responses without changing retry semantics')
  const future = await invoke('addDownload', { url: `${origin}/scheduled`, kind: 'http', fileName: 'scheduled.bin', startAt: Date.now() + 1500 })
  const before = requests.length; await new Promise(done => setTimeout(done, 250)); assert.equal(requests.length, before)
  const completed = await waitTask(future.id); assert.deepEqual(await readFile(completed.filePath), payload)
  await invoke('updateSettings', { sidebarAlwaysOpen: true, torrentDownloadLimit: 2048, torrentUploadLimit: 1024 })
  const persisted = JSON.parse(await readFile(join(profile, 'pulse-state.json'), 'utf8')); assert.equal(persisted.settings.sidebarAlwaysOpen, true)
  assert.equal(persisted.requestProtection,'DPAPI-current-user-v1'); assert.ok(persisted.settings._baranProtectedV1)
  assert.ok(persisted.tasks.every(t=>!('url' in t)&&!('headers' in t)&&t._baranProtectedV1))
  assert.ok(!JSON.stringify(persisted).includes('token=new')); assert.ok(!JSON.stringify(persisted).includes('X-Baran-Test'))
  console.log('PASS native: DPAPI request fields protected in new state, inbox and sidecars')
  const cli=(args,input)=>spawnSync(resolve('dist/native/baran-cli.exe'),args,{input,encoding:'utf8',timeout:22000,windowsHide:true,env:{...process.env,BARAN_AUTOMATION_TEST_PIPE:automationPipeName}})
  assert.notEqual(cli(['list']).status,0,'automation must be opt-in')
  await invoke('updateSettings',{automationEnabled:true})
  const listed=cli(['list']);assert.equal(listed.status,0,listed.stderr)
  const safeList=JSON.parse(listed.stdout)
  assert.ok(safeList.tasks.every(t=>!('url' in t)&&!('headers' in t)&&!('filePath' in t)))
  const cliAdd=cli(['add',origin+'/cli-fixture','--name','cli-fixture.bin'])
  assert.equal(cliAdd.status,0,cliAdd.stderr)
  const cliId=JSON.parse(cliAdd.stdout).id
  assert.deepEqual(await readFile((await waitTask(cliId)).filePath),payload)
  const cliStatus=cli(['status',cliId]);assert.equal(cliStatus.status,0,cliStatus.stderr)
  assert.equal(JSON.parse(cliStatus.stdout).status,'completed')
  assert.notEqual(cli(['delete',cliId]).status,0)
  const mcp=cli(['mcp'],[
    {jsonrpc:'2.0',id:1,method:'initialize',params:{protocolVersion:'2024-11-05',capabilities:{},clientInfo:{name:'fixture',version:'1'}}},
    {jsonrpc:'2.0',method:'notifications/initialized'},
    {jsonrpc:'2.0',id:2,method:'tools/list'},
    {jsonrpc:'2.0',id:3,method:'tools/call',params:{name:'download_status',arguments:{id:cliId}}}
  ].map(x=>JSON.stringify(x)).join('\n')+'\n')
  assert.equal(mcp.status,0,mcp.stderr)
  const replies=mcp.stdout.trim().split(/\r?\n/).map(x=>JSON.parse(x))
  assert.equal(replies.length,3);assert.equal(replies[1].result.tools.length,5)
  assert.equal(JSON.parse(replies[2].result.content[0].text).id,cliId)
  await invoke('updateSettings',{automationEnabled:false})
  assert.notEqual(cli(['list']).status,0,'disabling must close local automation')
  console.log('PASS native: opt-in same-account CLI and MCP share core, redact request fields and reject delete')
  assert.equal((await invoke('connected','rpcStatus')).running,false)
  const freePort=createTcpServer();await new Promise(ok=>freePort.listen(0,'127.0.0.1',ok));const rpcPort=freePort.address().port;await new Promise(ok=>freePort.close(ok))
  const rpc=await invoke('connected','rpcConfigure',{enabled:true,port:rpcPort});assert.equal(rpc.running,true);assert.match(rpc.secret,/^[a-f0-9]{64}$/)
  const rpcCall=async(method,params=[],extra={})=>{
    try{
      const response=await fetch(rpc.url,{method:'POST',headers:{'Content-Type':'application/json',...extra},body:JSON.stringify({jsonrpc:'2.0',id:1,method,params})})
      return {status:response.status,body:await response.json()}
    }catch(error){throw new Error('RPC fixture '+method+(extra.Origin?' origin rejection':'')+' failed: '+error.message,{cause:error})}
  }
  assert.equal((await rpcCall('aria2.getVersion',['token:wrong'])).body.error.code,1)
  const key='token:'+rpc.secret
  assert.equal((await rpcCall('aria2.getVersion',[key],{Origin:'https://example.invalid'})).status,403)
  const rpcVersion=await rpcCall('aria2.getVersion',[key]);assert.ok(rpcVersion.body.result.version)
  const addedRpc=await rpcCall('aria2.addUri',[key,[origin+'/rpc-fixture?token=redact'],{out:'rpc-fixture.bin',checksum:'sha-256='+createHash('sha256').update(payload).digest('hex')}])
  const gid=addedRpc.body.result;assert.match(gid,/^[a-f0-9]{16}$/)
  const rpcTask=(await invoke('snapshot')).tasks.find(t=>t.fileName==='rpc-fixture.bin');assert.ok(rpcTask)
  assert.deepEqual(await readFile((await waitTask(rpcTask.id)).filePath),payload)
  const rpcStatus=await rpcCall('aria2.tellStatus',[key,gid]);assert.equal(rpcStatus.body.result.status,'complete');assert.ok(!JSON.stringify(rpcStatus).includes('token=redact'))
  assert.deepEqual((await rpcCall('aria2.tellStatus',[key,gid,['gid','status']])).body.result,{gid,status:'complete'})
  assert.equal((await rpcCall('aria2.remove',[key,gid])).body.error.code,-32601)
  assert.equal((await rpcCall('aria2.addUri',[key,[origin+'/bad-rpc'],{dir:'C:\\Windows'}])).body.error.code,-32602)
  const rpcMulti=await rpcCall('system.multicall',[[{methodName:'aria2.getVersion',params:[key]},{methodName:'aria2.tellStatus',params:[key,gid,['gid']]}]])
  assert.equal(rpcMulti.body.result[1][0].gid,gid)
  const rotated=await invoke('connected','rpcConfigure',{enabled:true,port:rpcPort,rotate:true});assert.notEqual(rotated.secret,rpc.secret);assert.equal((await rpcCall('aria2.getVersion',[key])).body.error.code,1)
  assert.equal((await rpcCall('aria2.tellStatus',['token:'+rotated.secret,gid,['gid']])).body.result.gid,gid)
  const rpcStored=await readFile(join(profile,'local-rpc-secret.bin'));assert.ok(!rpcStored.includes(Buffer.from(rotated.secret)))
  await invoke('connected','rpcConfigure',{enabled:false,port:rpcPort})
  await assert.rejects(rpcCall('aria2.getVersion',['token:'+rotated.secret]))
  console.log('PASS native: opt-in loopback aria2 RPC, auth/origin rejection, stable GID, field selection, multicall, exact download, token rotation and revoke')
  console.log('PASS native: scheduled jobs do not connect early, complete correctly and persist pinned navigation and independent torrent limits')
  assert.equal(await invoke('linksImport', 'https://example.com/file?sig=a%2Bb#x\nhttps://example.com/file?sig=a%2Bb#y\nfile:///C:/secret'), 1)
  const signedRow=(await invoke('linksList')).find(link=>link.url==='https://example.com/file?sig=a%2Bb')
  const persistedInbox=await readFile(join(profile,'baran-inbox.json'),'utf8')
  assert.ok(JSON.parse(persistedInbox).links.some(link=>link.id===signedRow.id && link._baranProtectedV1), 'acknowledged imports must already be durable')
  assert.ok(!persistedInbox.includes('sig=a%2Bb'))
  const links = await invoke('linksList'); assert.ok(links.some(link => link.url === 'https://example.com/file?sig=a%2Bb'))
  const scan = await invoke('scanStart', { url: `${origin}/folder/`, depth: 2, maxPages: 10 })
  assert.equal(scan.found, 2); assert.ok(!requests.some(req => req.path.startsWith('/outside/')))
  await invoke('scanStart', { url: `${origin}/folder/redirect/`, depth: 0, maxPages: 3 })
  assert.ok(!requests.some(req => req.path.startsWith('/outside/')))
  console.log('PASS native: inbox URL deduplication preserves signed queries; recursive scan stays within origin/folder and blocks outside redirects')
  const portable=await invoke('connected','portablePreferencesExport');
  assert.equal(portable.format,'baran-preferences');assert.ok(!('githubToken' in portable.settings)&&!('downloadDir' in portable.settings)&&!('siteRules' in portable.settings)&&!('automationEnabled' in portable.settings))
  const prefDoc={format:'baran-preferences',version:1,settings:{connections:4,theme:'light'}};
  assert.deepEqual(await invoke('connected','portablePreferencesPreview',{document:prefDoc}),prefDoc.settings);
  await assert.rejects(invoke('connected','portablePreferencesImport',{document:prefDoc}),/Confirm/)
  await assert.rejects(invoke('connected','portablePreferencesPreview',{document:{...prefDoc,settings:{githubToken:'fixture-secret'}}}),/Nonportable/)
  await assert.rejects(invoke('connected','portablePreferencesPreview',{document:{...prefDoc,settings:{connections:33}}}),/range/)
  await assert.rejects(invoke('connected','portablePreferencesPreview',{document:{...prefDoc,settings:{theme:"system"}}}),/Invalid language or theme/)
  assert.deepEqual(await invoke('connected','portablePreferencesPreview',{document:{...prefDoc,settings:{language:"ja",theme:"dark"}}}),{language:"ja",theme:"dark"})
  const previousPrefs=(await invoke('snapshot')).settings
  await invoke('connected','portablePreferencesImport',{document:prefDoc,confirmed:true})
  const afterPrefs=(await invoke('snapshot')).settings
  assert.equal(afterPrefs.connections,4);assert.equal(afterPrefs.theme,'light');assert.equal(afterPrefs.downloadDir,previousPrefs.downloadDir)
  await invoke('updateSettings',{connections:previousPrefs.connections,theme:previousPrefs.theme})
  console.log('PASS native: portable preferences allowlist, preview confirmation, range validation and no secret/path export')
  const packageDoc={format:'baran-link-package',version:1,name:'Fixture pack',links:[{url:'https://example.com/package-a.zip',fileName:'A.zip'},{url:'https://example.com/package-a.zip',fileName:'Duplicate.zip'},{url:'https://example.com/package-b.zip',fileName:'B.zip'}]}
  const taskCount=(await invoke('snapshot')).tasks.length
  assert.equal((await invoke('connected','linksPackageImport',{document:packageDoc})).added,2)
  assert.equal((await invoke('connected','linksPackageImport',{document:packageDoc})).added,0)
  assert.equal((await invoke('snapshot')).tasks.length,taskCount)
  await assert.rejects(invoke('connected','linksPackageImport',{document:{...packageDoc,links:[{url:'https://example.com/package-c.zip',headers:{Cookie:'fixture'}}]}}),/Unexpected/)
  await assert.rejects(invoke('connected','linksPackageImport',{document:{...packageDoc,links:[{url:'https://example.com/package-c.zip?token=fixture'}]}}),/query-bearing/)
  const packageRows=(await invoke('linksList')).filter(x=>x.packageName==='Fixture pack')
  assert.equal(packageRows.length,2)
  const packageExport=await invoke('connected','linksPackageExport',{ids:[...packageRows.map(x=>x.id),signedRow.id],name:'Export'})
  assert.equal(packageExport.exported,2);assert.equal(packageExport.skipped,1);assert.ok(!JSON.stringify(packageExport).includes('sig='))
  assert.ok(packageExport.document.links.every(x=>Object.keys(x).sort().join(',')==='fileName,url'))
  console.log('PASS native: bounded portable link packages import only for review, dedup and omit query-bearing links')
  const ruleDir=join(downloads,'rule-match');const route={id:'fixture-route',label:'Fixture category',host:'127.0.0.1',extension:'.bin',folder:ruleDir,enabled:true}
  await assert.rejects(invoke('connected','destinationRulesSave',{rules:[{...route,host:'*.example.com'}]}),/exact/)
  await invoke('connected','destinationRulesSave',{rules:[route]})
  assert.equal((await invoke('connected','destinationPreview',{url:origin+'/route-fixture',fileName:'routed.bin'})).folder,ruleDir)
  const routed=await invoke('addDownload',{url:origin+'/route-fixture',kind:'http',fileName:'routed.bin',dir:downloads,useDestinationRules:true})
  const routedDone=await waitTask(routed.id);assert.equal(routedDone.dir,ruleDir);assert.equal(routedDone.categoryLabel,route.label);assert.deepEqual(await readFile(routedDone.filePath),payload)
  const manualRoute=await invoke('addDownload',{url:origin+'/route-manual-fixture',kind:'http',fileName:'manual-route.bin',dir:downloads})
  const manualDone=await waitTask(manualRoute.id);assert.equal(manualDone.dir,downloads)
  await invoke('connected','destinationRulesSave',{rules:[]})
  console.log('PASS native: exact host/extension destination rules and custom label, manual folder preserved')
  const plain = await invoke('addDownload', { url: `${origin}/no-range`, kind: 'http', fileName: 'plain.bin' })
  const plainDone = await waitTask(plain.id); assert.deepEqual(await readFile(plainDone.filePath), payload)
  console.log('PASS native: servers without Range complete via a single stream')
  const noValidator = await invoke('addDownload',{url:`${origin}/no-validator`,kind:'http',fileName:'no-validator.bin',connections:8});
  const noValidatorDone = await waitTask(noValidator.id); assert.deepEqual(await readFile(noValidatorDone.filePath),multiPayload);
  assert.ok(requests.filter(r=>r.path==='/no-validator'&&r.range).every(r=>r.range==='bytes=0-0'),'unvalidated server uses only one full-body request');
  const missingValidator = await invoke('addDownload',{url:`${origin}/missing-validator`,kind:'http',fileName:'missing-validator.bin',connections:4});
  const missingDone = await waitTask(missingValidator.id,'error'); assert.match(missingDone.error,/validator/); await assert.rejects(stat(missingDone.filePath),{code:'ENOENT'});
  console.log('PASS native: unvalidated parallel ranges are blocked, full-stream bytes preserved');
  await invoke('updateSettings',{maxConcurrent:3});
  const batch=[]; for(let i=0;i<5;i++) batch.push(await invoke('addDownload',{url:`${origin}/queue-${i}`,kind:'http',fileName:`queue-${i}.bin`}));
  const ids=new Set(batch.map(t=>t.id)); const queued=(await invoke('snapshot')).tasks.filter(t=>ids.has(t.id));
  assert.equal(queued.filter(t=>['connecting','downloading','verifying'].includes(t.status)).length,3); assert.equal(queued.filter(t=>t.status==='queued').length,2);
  for(const item of batch) assert.deepEqual(await readFile((await waitTask(item.id,'completed',20000)).filePath),payload);
  await invoke('updateSettings',{maxConcurrent:2});
  console.log('PASS native: five downloads with three active slots queue and complete byte-for-byte');
  const verificationProbe = await invoke('probe', `${origin}/opaque-verification-download`);
  assert.equal(verificationProbe.fileName, 'google-fixture.html');
  const verification = await invoke('addDownload', { url: `${origin}/opaque-verification-download`, kind: 'http', fileName: 'opaque-verification-download', dir: downloads });
  const verificationDone = await waitTask(verification.id);
  assert.equal(verificationDone.fileName, 'google-fixture.html');
  assert.equal(await readFile(verificationDone.filePath, 'utf8'), 'google-site-verification: google-fixture.html');
  console.log('PASS verification download: server attachment filename and exact HTML payload are preserved');
  const pageAsFile=await invoke('addDownload',{url:`${origin}/html-disguised.zip`,kind:'http',fileName:'archive.zip'})
  assert.match((await waitTask(pageAsFile.id,'error')).error,/HTML page/)
  const page=await invoke('addDownload',{url:`${origin}/allowed.html`,kind:'http',fileName:'page.html'})
  assert.match(await readFile((await waitTask(page.id)).filePath,'utf8'),/Authorized page fixture/)
  await writeFile(join(downloads,'occupied.bin'),'keep existing file')
  const collision=await invoke('addDownload',{url:`${origin}/collision`,kind:'http',fileName:'occupied.bin',dir:downloads})
  const renamed=await waitTask(collision.id); assert.notEqual(renamed.filePath,join(downloads,'occupied.bin'))
  assert.equal(await readFile(join(downloads,'occupied.bin'),'utf8'),'keep existing file'); assert.deepEqual(await readFile(renamed.filePath),payload)
  const freshName=await invoke('addDownload',{url:`${origin}/fresh-name`,kind:'http',fileName:'unchanged.bin',dir:downloads})
  assert.equal((await waitTask(freshName.id)).fileName,'unchanged.bin')
  console.log('PASS MDM regressions #701/#597/#1143: HTML is not saved as an archive; explicit HTML is allowed; collisions preserve old files and unchanged destinations keep their name')
  const unknown = await invoke('addDownload', { url: `${origin}/unknown`, kind: 'http', fileName: 'unknown.bin' })
  const unknownDone = await waitTask(unknown.id); assert.deepEqual(await readFile(unknownDone.filePath), payload); assert.equal(unknownDone.sizeVerified,false)
  const confirmed=await invoke('addDownload',{url:origin+'/unknown-confirmed',kind:'http',fileName:'unknown-confirmed.bin'})
  const confirmedDone=await waitTask(confirmed.id); assert.equal(confirmedDone.sizeVerified,true);assert.deepEqual(await readFile(confirmedDone.filePath),payload)
  const short=await invoke('addDownload',{url:origin+'/unknown-short',kind:'http',fileName:'unknown-short.bin'})
  const shortError=await waitTask(short.id,'error');assert.match(shortError.error,/confirmed size/);await assert.rejects(stat(shortError.filePath),{code:'ENOENT'});assert.equal((await stat(shortError.filePath+'.pulse-part')).size,payload.length-4096)
  console.log('PASS native: unknown-size exact EOF confirmed, short body preserved, unconfirmed size visible')
  await invoke('updateSettings',{archiveToolPath:archiveFixture})
  for(const [suffix,verdict,status] of [['ok','verified','completed'],['bad','damaged','error'],['locked','unverified_password','completed'],['other','unverified_tool_error','completed']]){
    const added=await invoke('addDownload',{url:origin+'/archive-fixture-'+suffix,kind:'http',fileName:'fixture-'+suffix+'.rar'})
    const done=await waitTask(added.id,status);assert.equal(done.archiveVerification,verdict)
    if(status==='error'){await assert.rejects(stat(done.filePath),{code:'ENOENT'});assert.ok((await stat(done.filePath+'.pulse-part')).size>0)}
  }
  const volume=await invoke('addDownload',{url:origin+'/archive-fixture-bad',kind:'http',fileName:'fixture.part1.rar'})
  assert.equal((await waitTask(volume.id)).archiveVerification,'unverified_multipart')
  await invoke('updateSettings',{archiveToolPath:join(fixtureDirectory,'missing','7z.exe')})
  const noTool=await invoke('addDownload',{url:origin+'/archive-fixture-ok',kind:'http',fileName:'unchecked.rar'})
  assert.equal((await waitTask(noTool.id)).archiveVerification,'unverified_missing_tool')
  await invoke('updateSettings',{archiveToolPath:''})
  console.log('PASS native: archive-verdict process fixture, damaged staging preserved, missing tool/password/multipart explicit')
  const real7z=join(process.env.ProgramFiles||'C:\\Program Files','7-Zip','7z.exe')
  const have7z=await stat(real7z).then(s=>s.isFile(),()=>false);
  if(have7z){
    await invoke('updateSettings',{archiveToolPath:real7z});
    const names=['Multi.Release.part1.rar','Multi.Release.part2.rar','Multi.Release.part3.rar'];
    const added=[]; for(const name of names)added.push(await invoke('addDownload',{url:origin+'/real-rar/'+encodeURIComponent(name),kind:'http',fileName:name}));
    for(const row of added) await waitTask(row.id,'completed',20000);
    let verifiedSet=false;const until=Date.now()+20000;
    while(Date.now()<until){const s=await invoke('snapshot');const members=s.tasks.filter(t=>added.some(a=>a.id===t.id));if(members.length===added.length&&members.every(t=>t.archiveVerification==='group_verified')){verifiedSet=true;break}await new Promise(done=>setTimeout(done,150))}
    assert.ok(verifiedSet,'real multipart codec must verify '+names[0]);
    await invoke('updateSettings',{archiveToolPath:''});
    console.log('PASS native: actual 7-Zip verifies pinned multipart RAR set');
  }else{
    console.log('SKIP native: real 7-Zip unavailable; real RAR codec acceptance remains open');
  }
  const redirected=await invoke('addDownload',{url:origin+'/redirect-private',kind:'http',fileName:'redirect-safe.bin',headers:{'X-Fixture-Secret':'local-test-only','Cookie':'fixture=private','Authorization':'Bearer fixture-only','Referer':origin+'/private'}});
  assert.deepEqual(await readFile((await waitTask(redirected.id)).filePath),payload);
  assert.ok(redirectReceived.length>=2);
  assert.ok(redirectReceived.every(h=>!h['x-fixture-secret']&&!h.cookie&&!h.authorization&&!h.referer),'cross-origin probe and body must not leak headers');
  console.log('PASS native: redirect origin scoping strips sensitive/custom headers for probe and transfer')
  await invoke('updateSettings',{hostMaxConnections:2,maxConcurrent:5});
  const bounded=[]; for(let i=0;i<5;i++)bounded.push(await invoke('addDownload',{url:origin+'/budget-'+i,kind:'http',fileName:'budget-'+i+'.bin',connections:4}));
  for(const item of bounded)assert.deepEqual(await readFile((await waitTask(item.id,'completed',25000)).filePath),multiPayload)
  assert.ok(budgetPeak<=2,'shared host connection budget, including probes, must not be exceeded: '+budgetPeak)
  const rate=await invoke('addDownload',{url:rateOrigin+'/budget-rate',kind:'http',fileName:'budget-rate.bin',connections:1})
  assert.deepEqual(await readFile((await waitTask(rate.id,'completed',25000)).filePath),multiPayload)
  assert.ok(refusedAt>0&&retriedAt-refusedAt>=950,'Retry-After must be respected')
  await invoke('updateSettings',{hostMaxConnections:16,maxConcurrent:2})
  console.log('PASS native: five jobs share the host budget; 429 backoff preserves exact bytes')
  await invoke('updateSettings',{adaptiveBlocks:true,bodyIdleSeconds:2})
  const adaptive=await invoke('addDownload',{url:origin+'/block-queue',kind:'http',fileName:'adaptive.bin',connections:2,expectedSha256:createHash('sha256').update(largePayload).digest('hex')})
  const adaptiveDone=await waitTask(adaptive.id,'completed',30000)
  assert.ok(adaptiveDone.blockCount>2,'large transfer has more blocks than workers')
  assert.deepEqual(await readFile(adaptiveDone.filePath),largePayload)
  const rescued=await invoke('addDownload',{url:origin+'/block-stall',kind:'http',fileName:'block-stall.bin',connections:2,expectedSha256:createHash('sha256').update(largePayload).digest('hex')})
  const rescuedDone=await waitTask(rescued.id,'completed',35000);assert.ok(blockStalled);assert.deepEqual(await readFile(rescuedDone.filePath),largePayload)
  await invoke('updateSettings',{bodyIdleSeconds:30})
  console.log('PASS native: bounded block queue reuses workers and rescues a stalled HTTP body, exact independent SHA-256')
  await invoke('updateSettings',{adaptiveBlocks:false,adaptiveTailSplit:true,hedgedPrefix:false})
  const tailTask=await invoke('addDownload',{url:origin+'/block-tail',kind:'http',fileName:'tail-split.bin',connections:2,expectedSha256:createHash('sha256').update(largePayload).digest('hex')})
  const tailDone=await waitTask(tailTask.id,'completed',35000);assert.ok(tailDone.tailSplits>=1);assert.ok(tailDone.blockCount>2);assert.deepEqual(await readFile(tailDone.filePath),largePayload)
  await invoke('updateSettings',{adaptiveBlocks:true,adaptiveTailSplit:false,hedgedPrefix:true})
  const hedgeTask=await invoke('addDownload',{url:origin+'/block-hedge',kind:'http',fileName:'hedge.bin',connections:2,expectedSha256:createHash('sha256').update(largePayload).digest('hex')})
  const hedgeDone=await waitTask(hedgeTask.id,'completed',35000);assert.equal(hedgeRequests,2);assert.equal(hedgeDone.hedgeRaces,1);assert.ok(hedgeLoserClosed);assert.ok(hedgeDone.hedgeExtraBytes<=128*1024);assert.deepEqual(await readFile(hedgeDone.filePath),largePayload)
  await invoke('updateSettings',{hedgedPrefix:false})
  console.log('PASS native: cooperative tail split, bounded hedged prefix winner and loser cancellation with exact SHA-256')
  const services=await invoke('connected','status');
  const nic=services.interfaces.find(n=>n.up&&n.addresses.length);
  assert.ok(nic,'Windows runner must have a bound IPv4 adapter')
  const address=nic.addresses[0]
  let boundSource=[]
  const boundServer=createServer((req,res)=>{
    boundSource.push(req.socket.remoteAddress)
    const range=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=range?+range[1]:0,end=range?+range[2]:payload.length-1;
    const headers={ETag:'"bound-fusion"','Content-Length':end-start+1};if(range)headers['Content-Range']='bytes '+start+'-'+end+'/'+payload.length;
    res.writeHead(range?206:200,headers);res.end(payload.subarray(start,end+1))
  });
  await new Promise((ok,fail)=>{boundServer.once('error',fail);boundServer.listen(0,address,ok)})
  try {
    await assert.rejects(invoke('connected','fusion',{routes:[{id:'missing-fixture',name:'invalid',color:'#2563eb',speedLimit:0}]}),/installed interfaces/)
    await invoke('connected','fusion',{routes:[{id:nic.id,name:'Fixture',color:'#2563eb',speedLimit:0}]})
    await assert.rejects(invoke('connected','vpn',{id:nic.id}),/Disable multiple interfaces/)
    await assert.rejects(invoke('updateSettings',{proxyMode:'system'}),/Multiple interfaces/)
    const bound=await invoke('addDownload',{url:'http://'+address+':'+boundServer.address().port+'/bound',kind:'http',fileName:'bound.bin'})
    const boundDone=await waitTask(bound.id,'completed',30000);assert.equal(boundDone.networkMode,'fusion')
    assert.deepEqual(await readFile(boundDone.filePath),payload);assert.ok(boundSource.every(ip=>ip===address))
    const routeStats=await invoke('connected','fusionStats');assert.ok(routeStats.find(r=>r.id===nic.id).bytes>=payload.length)
    console.log('PASS native: selected real IPv4 adapter carries HTTP body; per-route bytes and exclusive VPN conflict')
  }finally{await invoke('connected','fusion',{routes:[]});boundServer.closeAllConnections();await new Promise(ok=>boundServer.close(ok))}
  // Multi-origin fixture: one matching source and one same-size wrong source.
  let mirrorData=0,mirrorHeaders=[];
  const mirrorServer=createServer((req,res)=>{
    mirrorHeaders.push(req.headers);
    const wrong=req.url==='/wrong',match=/^bytes=(\d+)-(\d+)$/.exec(req.headers.range||'');
    const start=match?+match[1]:0,end=match?+match[2]:largePayload.length-1;
    const h={ETag:'"mirror-specific-validator"','Content-Length':end-start+1};if(match)h['Content-Range']='bytes '+start+'-'+end+'/'+largePayload.length;
    if(!wrong&&end-start>8192)mirrorData++;
    res.writeHead(match?206:200,h);
    res.end(wrong?Buffer.alloc(end-start+1,19):largePayload.subarray(start,end+1));
  });
  await new Promise(ok=>mirrorServer.listen(0,'127.0.0.1',ok));
  try{
    const base='http://127.0.0.1:'+mirrorServer.address().port;
    await assert.rejects(invoke('addDownload',{url:origin+'/block-queue',kind:'http',mirrors:[base+'/good']}),/trusted full-file SHA-256/);
    const mirror=await invoke('addDownload',{url:origin+'/block-queue',kind:'http',fileName:'mirror.bin',connections:3,expectedSha256:createHash('sha256').update(largePayload).digest('hex'),mirrors:[base+'/good',base+'/wrong'],headers:{Cookie:'fixture=only','X-Fixture-Secret':'local-test-only'}});
    const mirrorDone=await waitTask(mirror.id,'completed',45000);
    assert.equal(mirrorDone.verifiedMirrors,1);assert.ok(mirrorData>0);assert.deepEqual(await readFile(mirrorDone.filePath),largePayload);assert.ok(mirrorHeaders.every(h=>!h.cookie&&!h['x-fixture-secret']));
    console.log('PASS native: cross-origin mirror samples and final SHA-256; same-size wrong mirror rejected and no source headers leaked');
  }finally{mirrorServer.closeAllConnections();await new Promise(ok=>mirrorServer.close(ok))}
  const rule={id:'fixture-queue',name:'Fixture',enabled:false,maxConcurrent:1,days:127,startMinute:0,endMinute:0};
  await invoke('connected','queueSave',rule);
  const a=await invoke('addDownload',{url:origin+'/queue-named-low',kind:'http',fileName:'named-low.bin',queueId:rule.id,priority:-5});
  const b=await invoke('addDownload',{url:origin+'/queue-named-high',kind:'http',fileName:'named-high.bin',queueId:rule.id,priority:5});
  await new Promise(ok=>setTimeout(ok,250));
  assert.ok(!requests.some(r=>r.path==='/queue-named-low'||r.path==='/queue-named-high'),'disabled queue must make no requests');
  await invoke('connected','queueSave',{...rule,enabled:true});
  await waitTask(b.id,'downloading',15000);
  assert.equal((await invoke('snapshot')).tasks.find(t=>t.id===a.id).status,'queued');
  await waitTask(b.id);await waitTask(a.id);
  assert.ok(requests.findIndex(r=>r.path==='/queue-named-high')<requests.findIndex(r=>r.path==='/queue-named-low'));
  await invoke('connected','queueSave',{...rule,enabled:true});
  const held=await invoke('addDownload',{url:origin+'/multi-limit',kind:'http',fileName:'queue-held.bin',queueId:rule.id,speedLimit:65536,connections:1});
  await waitTask(held.id,'downloading');
  await invoke('connected','queueSave',{...rule,enabled:false});
  const heldDone=await waitTask(held.id,'paused',10000);assert.equal(heldDone.queueHeld,true);
  await invoke('setTaskSpeedLimit',held.id,0);
  await invoke('connected','queueSave',{...rule,enabled:true});
  assert.deepEqual(await readFile((await waitTask(held.id,'completed',20000)).filePath),multiPayload);
  await invoke('connected','queueSave',{...rule,enabled:false});await invoke('connected','queueRemove',{id:rule.id});
  console.log('PASS native: named queue gates priority and concurrency, stopping holds active task, reopening resumes bytes');
  await invoke('updateSettings',{slowMode:true,slowModeLimit:65536});
  const slow=await invoke('addDownload',{url:origin+'/slow-mode',kind:'http',fileName:'slow-mode.bin',connections:1});
  await waitTask(slow.id,'downloading');await new Promise(ok=>setTimeout(ok,200));
  assert.notEqual((await invoke('snapshot')).tasks.find(t=>t.id===slow.id).status,'completed');
  await invoke('updateSettings',{slowMode:false});
  assert.deepEqual(await readFile((await waitTask(slow.id,'completed',10000)).filePath),payload);
  console.log('PASS native: temporary slow cap can be removed without changing normal cap')
  const beforeBudget=await invoke('connected','dataBudget')
  await invoke('updateSettings',{quotaDailyBytes:beforeBudget.used[0]+65536})
  const budgeted=await invoke('addDownload',{url:origin+'/multi-limit',kind:'http',fileName:'budgeted.bin',connections:1})
  const heldByQuota=await waitTask(budgeted.id,'paused',15000)
  assert.equal(heldByQuota.quotaHeld,true);assert.equal(heldByQuota.downloaded,65536)
  const spent=await invoke('connected','dataBudget');assert.equal(spent.used[0],spent.limits[0]);assert.equal(spent.exhausted,true)
  assert.ok((await stat(heldByQuota.filePath+'.pulse-part')).isFile())
  await invoke('updateSettings',{quotaDailyBytes:0})
  assert.deepEqual(await readFile((await waitTask(budgeted.id,'completed',20000)).filePath),multiPayload)
  console.log('PASS native: shared persisted direct HTTP budget holds a resumable transfer and resumes exact bytes')
  const siteRule={origin,maxConnections:1,userAgent:'Baran-Site-Fixture',accept:'application/octet-stream',acceptLanguage:'fa-IR',referer:'',proxy:''}
  await assert.rejects(invoke('connected','siteRulesSave',{rules:[{...siteRule,origin:origin+'/path'}]}),/exact HTTP/)
  await invoke('connected','siteRulesSave',{rules:[siteRule]})
  const site=await invoke('addDownload',{url:origin+'/site-rule',kind:'http',fileName:'site-rule.bin'})
  assert.deepEqual(await readFile((await waitTask(site.id)).filePath),payload)
  assert.ok(requests.filter(r=>r.path==='/site-rule').every(r=>r.userAgent==='Baran-Site-Fixture'&&r.language==='fa-IR'))
  await invoke('connected','siteRulesSave',{rules:[]})
  console.log('PASS native: exact-origin site rule headers and validation')
  const dateProbe=await invoke('probe',origin+'/date-bound');assert.ok(Number.isInteger(dateProbe.probeElapsedMs)&&dateProbe.probeElapsedMs>=0)
  const dateHash=createHash('sha256').update(multiPayload).digest('hex')
  const waitDateProgress=async id=>{const deadline=Date.now()+10000;while(Date.now()<deadline){const row=(await invoke('snapshot')).tasks.find(t=>t.id===id);if(row.status==='error')throw new Error(row.error);if(row.downloaded>0)return row;await new Promise(ok=>setTimeout(ok,50))}throw new Error('No date-bound progress')}
  const dateTask=await invoke('addDownload',{url:origin+'/date-bound',kind:'http',fileName:'date-bound.bin',connections:1,speedLimit:65536,expectedSha256:dateHash})
  const datePartial=await waitDateProgress(dateTask.id);assert.equal(datePartial.validatorMode,'date-sha256')
  await invoke('pauseTask',dateTask.id)
  await invoke('setTaskSpeedLimit',dateTask.id,0);await invoke('resumeTask',dateTask.id)
  assert.deepEqual(await readFile((await waitTask(dateTask.id,'completed',20000)).filePath),multiPayload)
  assert.ok(requests.some(r=>r.path==='/date-bound'&&r.ifRange===modifiedDate&&r.range&&!r.range.startsWith('bytes=0-')))
  const dateChanged=await invoke('addDownload',{url:origin+'/date-bound-change',kind:'http',fileName:'date-bound-change.bin',connections:1,speedLimit:65536,expectedSha256:dateHash})
  const dateChangedPartial=await waitDateProgress(dateChanged.id);await invoke('pauseTask',dateChanged.id)
  modifiedDate='Wed, 02 Dec 2026 00:00:00 GMT'
  await invoke('setTaskSpeedLimit',dateChanged.id,0);await invoke('resumeTask',dateChanged.id)
  assert.match((await waitTask(dateChanged.id,'error',15000)).error,/validator/)
  assert.ok((await stat(dateChangedPartial.filePath+'.pulse-part')).isFile())
  modifiedDate='Tue, 01 Dec 2026 00:00:00 GMT'
  const noHashDate=await invoke('addDownload',{url:origin+'/date-bound-nohash',kind:'http',fileName:'date-nohash.bin',connections:4})
  const noHashResult=await waitTask(noHashDate.id);assert.equal(noHashResult.resumable,false);assert.equal(noHashResult.validatorMode,'whole-file')
  const digestDate=await invoke('addDownload',{url:origin+'/date-bound-digest',kind:'http',fileName:'date-digest.bin',connections:3})
  const digestDateDone=await waitTask(digestDate.id);assert.equal(digestDateDone.validatorMode,'date-sha256');assert.equal(digestDateDone.checksum,dateHash)
  console.log('PASS native: Last-Modified range resume only with pinned whole-file SHA-256, changed dates refused, no-hash fallback, probe elapsed time')
  const feedMagnet='magnet:?xt=urn:btih:'+'1'.repeat(40)
  const feedServer=createServer((req,res)=>{
    res.setHeader('Content-Type','application/xml')
    if(req.url==='/bad'){res.end('<!DOCTYPE rss [<!ENTITY x SYSTEM "file:///C:/Windows/win.ini">]><rss><channel><item><title>&x;</title></item></channel></rss>');return}
    if(req.url==='/atom'){res.end('<feed xmlns="http://www.w3.org/2005/Atom"><entry><title>Episode Atom</title><link rel="enclosure" href="'+feedMagnet+'"/></entry></feed>');return}
    res.end('<rss version="2.0"><channel><item><title>Episode 1</title><link>'+feedMagnet+'</link></item><item><title>Episode Sample</title><link>magnet:?xt=urn:btih:'+'2'.repeat(40)+'</link></item><item><title>Other</title><link>magnet:?xt=urn:btih:'+'3'.repeat(40)+'</link></item><item><title>Episode Outside</title><link>https://example.invalid/a.torrent</link></item></channel></rss>')
  })
  await new Promise(ok=>feedServer.listen(0,'127.0.0.1',ok))
  try{
    const feedOrigin='http://127.0.0.1:'+feedServer.address().port
    const preview=await invoke('connected','feedPreview',{url:feedOrigin+'/rss'});assert.equal(preview.length,3)
    const atom=await invoke('connected','feedPreview',{url:feedOrigin+'/atom'});assert.equal(atom[0].uri,feedMagnet)
    await assert.rejects(invoke('connected','feedPreview',{url:feedOrigin+'/bad'}))
    const sq={id:'subscription-fixture',name:'Subscription fixture',enabled:false,maxConcurrent:1,days:127,startMinute:0,endMinute:0}
    await invoke('connected','queueSave',sq)
    const rule={id:'fixture-feed',name:'Fixture',url:feedOrigin+'/rss',include:'Episode',exclude:'Sample',queueId:sq.id,enabled:true,interval:15}
    await assert.rejects(invoke('connected','feedRulesSave',{rules:[{...rule,include:''}]}),/include phrase/)
    await invoke('connected','feedRulesSave',{rules:[rule]})
    await invoke('connected','subscriptionScan')
    const watchFolder=join(profile,'watch-fixture');await mkdir(watchFolder)
    const metainfo=Buffer.concat([Buffer.from('d4:infod6:lengthi1e4:name11:fixture.bin12:piece lengthi16384e6:pieces20:'),createHash('sha1').update(Buffer.from([1])).digest(),Buffer.from('ee')])
    await writeFile(join(watchFolder,'fixture.torrent'),metainfo)
    await writeFile(join(watchFolder,'duplicate.torrent'),metainfo)
    await new Promise(ok=>setTimeout(ok,2200))
    await invoke('connected','torrentWatchSave',{folder:watchFolder,queueId:sq.id,enabled:true})
    await invoke('connected','subscriptionScan')
    await invoke('connected','subscriptionScan')
    const state=await invoke('snapshot')
    const imported=state.tasks.filter(x=>x.queueId===sq.id)
    assert.equal(imported.length,2)
    assert.ok(imported.every(x=>x.status==='queued'&&x.subscriptionKey))
    assert.ok(imported.some(x=>x.url===feedMagnet))
    assert.equal((await invoke('connected','subscriptionStatus')).seen,2)
    assert.deepEqual(await readFile(join(watchFolder,'fixture.torrent')),metainfo)
    await invoke('connected','feedRulesSave',{rules:[]})
    await invoke('connected','torrentWatchSave',{folder:watchFolder,queueId:sq.id,enabled:false})
    console.log('PASS native: RSS/Atom preview, DTD blocked, opt-in literal feed rules, held queue and watch-folder infohash dedup with source retained')
  }finally{feedServer.closeAllConnections();await new Promise(ok=>feedServer.close(ok))}
  const remoteZip={url:origin+'/zip-candidate.zip'}
  zipReadBytes=0;const directory=await invoke('connected','zipPreview',remoteZip)
  assert.equal(directory.entries.length,4)
  assert.equal(directory.entries.find(e=>e.name==='../escape.txt').selectable,false)
  assert.equal(directory.entries.find(e=>e.name==='CON.txt').selectable,false)
  const chosen=directory.entries.find(e=>e.name==='docs/hello.txt')
  await assert.rejects(invoke('connected','zipExtract',{...remoteZip,fingerprint:directory.fingerprint,ids:[2],destination:downloads}),/unsafe/)
  zipTag='"zip-v2"'
  await assert.rejects(invoke('connected','zipExtract',{...remoteZip,fingerprint:directory.fingerprint,ids:[chosen.id],destination:downloads}),/changed since preview/)
  zipTag='"zip-v1"'
  const extracted=await invoke('connected','zipExtract',{...remoteZip,fingerprint:directory.fingerprint,ids:[chosen.id],destination:downloads})
  assert.equal(await readFile(join(extracted.directory,'docs','hello.txt'),'utf8'),'Baran ZIP fixture')
  assert.ok(zipReadBytes<zipBody.length,'remote ZIP must not fetch skipped member')
  await assert.rejects(stat(join(extracted.directory,'skip.bin')))
  const invalidZip={url:origin+'/zip-invalid.zip'}
  const broken=await invoke('connected','zipPreview',invalidZip)
  await assert.rejects(invoke('connected','zipExtract',{...invalidZip,fingerprint:broken.fingerprint,ids:[0],destination:downloads}),/CRC32/)
  await invoke('updateSettings',{archiveTestEnabled:false})
  const localZipTask=await invoke('addDownload',{url:remoteZip.url,kind:'http',fileName:'local-preview.zip'})
  await waitTask(localZipTask.id)
  await invoke('updateSettings',{archiveTestEnabled:true})
  const localSource={taskId:localZipTask.id},localPreview=await invoke('connected','zipPreview',localSource)
  const localOutput=await invoke('connected','zipExtract',{...localSource,fingerprint:localPreview.fingerprint,ids:[1],destination:downloads})
  assert.equal(await readFile(join(localOutput.directory,'docs','hello.txt'),'utf8'),'Baran ZIP fixture')
  console.log('PASS native: remote ZIP range-only preview and selection, ETag/CRC validation, traversal/device path rejection and local extraction')
  await invoke('updateSettings',{archiveTestEnabled:false})
  const damagedZip=await invoke('addDownload',{url:origin+'/zip-repair-bad.zip',kind:'http',fileName:'repair-bad.zip'})
  const damagedDone=await waitTask(damagedZip.id)
  await invoke('updateSettings',{archiveTestEnabled:true})
  const repairDigest=createHash('sha256').update(repairZip).digest('hex')
  await assert.rejects(invoke('connected','zipRepair',{taskId:damagedZip.id,url:origin+'/zip-repair.zip',sha256:'0'.repeat(64)}),/SHA-256/)
  assert.deepEqual(await readFile(damagedDone.filePath),repairBad)
  zipReadBytes=0
  const repairedZip=await invoke('connected','zipRepair',{taskId:damagedZip.id,url:origin+'/zip-repair.zip',sha256:repairDigest})
  assert.equal(repairedZip.repairedEntries,1);assert.equal(repairedZip.repairedBytes,Buffer.byteLength('Repair this member'))
  assert.deepEqual(await readFile(repairedZip.path),repairZip);assert.deepEqual(await readFile(damagedDone.filePath),repairBad)
  assert.ok(zipReadBytes<repairZip.length,'repair must not fetch the intact large member')
  console.log('PASS native: selective ZIP repair downloads damaged member only, proves full SHA-256 and preserves original on wrong digest and success')
  // An isolated passive FTP server, with real TCP control and data sockets.
  const ftpSockets=new Set(),ftpListeners=new Set(),ftpCommands=[];
  const ftpServer=createTcpServer(control=>{
    ftpSockets.add(control);control.on('error',()=>{});let pending='',chain=Promise.resolve(),passive=null,data=null,waitData=null,offset=0;
    const reply=s=>{if(!control.destroyed)control.write(s+'\r\n')};
    const closePassive=()=>{if(passive){passive.close();ftpListeners.delete(passive);passive=null}if(data){data.destroy();data=null}};
    control.on('close',()=>{ftpSockets.delete(control);closePassive()});reply('220 Baran FTP fixture');
    async function command(line){
      const space=line.indexOf(' '),cmd=(space<0?line:line.slice(0,space)).toUpperCase(),arg=space<0?'':line.slice(space+1);
      ftpCommands.push({cmd,arg:cmd==='PASS'?'[redacted]':arg});
      switch(cmd){
        case 'USER':reply('331 Password required');break;
        case 'PASS':reply('230 Logged in');break;
        case 'SYST':reply('215 UNIX Type: L8');break;
        case 'FEAT':reply('211-Features\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n211 End');break;
        case 'OPTS':case 'TYPE':reply('200 OK');break;
        case 'CWD':reply('250 Directory changed');break;
        case 'PWD':reply('257 "/" is current directory');break;
        case 'SIZE':reply('213 '+multiPayload.length);break;
        case 'MDTM':reply('213 20261201000000');break;
        case 'REST':offset=Number(arg);reply('350 Restarting at '+offset);break;
        case 'PASV':case 'EPSV':{
          closePassive();waitData=new Promise(ok=>{passive=createTcpServer(socket=>{data=socket;ftpSockets.add(socket);socket.on('error',()=>{});socket.on('close',()=>ftpSockets.delete(socket));ok(socket)});ftpListeners.add(passive)});
          await new Promise(ok=>passive.listen(0,'127.0.0.1',ok));const port=passive.address().port;
          reply(cmd==='EPSV'?'229 Entering Extended Passive Mode (|||'+port+'|)':'227 Entering Passive Mode (127,0,0,1,'+Math.floor(port/256)+','+port%256+')');break
        }
        case 'RETR':{
          reply('150 Opening binary data connection');
          const socket=await waitData;
          await new Promise(ok=>socket.end(multiPayload.subarray(offset),ok));reply('226 Transfer complete');offset=0;break
        }
        case 'AUTH':reply('502 TLS fixture intentionally unavailable');break;
        case 'QUIT':reply('221 Goodbye');control.end();break;
        case 'ABOR':reply('226 Aborted');closePassive();break;
        default:reply('502 Not implemented');break
      }
    }
    control.on('data',chunk=>{pending+=chunk.toString();let i;while((i=pending.indexOf('\r\n'))>=0){const line=pending.slice(0,i);pending=pending.slice(i+2);chain=chain.then(()=>command(line)).catch(()=>control.destroy())}});
  });
  await new Promise(ok=>ftpServer.listen(0,'127.0.0.1',ok));
  try{
    const ftpUrl='ftp://127.0.0.1:'+ftpServer.address().port+'/fixture.bin'
    const ftpInfo=await invoke('probe',ftpUrl);assert.equal(ftpInfo.size,multiPayload.length)
    await assert.rejects(invoke('addDownload',{url:ftpUrl,kind:'http',headers:{ftpUser:'private-user',ftpPassword:'private-password'}}),/anonymous/)
    const ftpTask=await invoke('addDownload',{url:ftpUrl,kind:'http',fileName:'ftp-fixture.bin',speedLimit:65536,expectedSha256:createHash('sha256').update(multiPayload).digest('hex')})
    const ftpDeadline=Date.now()+15000;let ftpProgress
    while(Date.now()<ftpDeadline){ftpProgress=(await invoke('snapshot')).tasks.find(t=>t.id===ftpTask.id);if(ftpProgress.status==='error')throw new Error(ftpProgress.error);if(ftpProgress.downloaded>0)break;await new Promise(ok=>setTimeout(ok,50))}
    assert.ok(ftpProgress.downloaded>0&&ftpProgress.downloaded<multiPayload.length)
    await invoke('pauseTask',ftpTask.id);await waitTask(ftpTask.id,'paused')
    await invoke('setTaskSpeedLimit',ftpTask.id,0);await invoke('resumeTask',ftpTask.id)
    const ftpDone=await waitTask(ftpTask.id,'completed',25000);assert.deepEqual(await readFile(ftpDone.filePath),multiPayload)
    assert.ok(ftpCommands.some(c=>c.cmd==='REST'&&Number(c.arg)>0),'FTP resume must send a nonzero offset')
    await assert.rejects(invoke('probe',ftpUrl.replace(/^ftp:/,'ftps:'),{ftpUser:'fixture-user',ftpPassword:'fixture-pass'}))
    assert.ok(ftpCommands.some(c=>c.cmd==='AUTH'))
    assert.ok(!ftpCommands.some(c=>c.cmd==='USER'&&c.arg==='fixture-user'),'FTPS credentials must not be sent before TLS')
    console.log('PASS native: real passive FTP SIZE/MDTM and REST resume with SHA-256; anonymous-only plaintext and failed TLS without login')
  }finally{for(const socket of ftpSockets)socket.destroy();for(const listener of ftpListeners)listener.close();await new Promise(ok=>ftpServer.close(ok))}
  // Each hash is computed independently from the expected fixture bytes.
  const announced=await invoke('addDownload',{url:origin+'/server-digest-good',kind:'http',fileName:'server-digest-good.bin'})
  const announcedDone=await waitTask(announced.id);assert.equal(announcedDone.sourceChecksumVerified,true);assert.equal(announcedDone.sourceSha256,createHash('sha256').update(payload).digest('hex'))
  assert.ok(['marked','policy_disabled','unavailable'].includes(announcedDone.webMarkStatus))
  if(announcedDone.webMarkStatus==='marked')assert.match(await readFile(announcedDone.filePath+':Zone.Identifier','utf8'),/ZoneId=3/)
  const badDigest=await invoke('addDownload',{url:origin+'/server-digest-bad',kind:'http',fileName:'server-digest-bad.bin'})
  const badDigestDone=await waitTask(badDigest.id,'error');assert.match(badDigestDone.error,/Server SHA-256 mismatch/);assert.equal(badDigestDone.sourceChecksumVerified,false);await assert.rejects(stat(badDigestDone.filePath),{code:'ENOENT'});
  const onlyRange=await invoke('addDownload',{url:origin+'/server-digest-range-only',kind:'http',fileName:'range-digest.bin'})
  const onlyRangeDone=await waitTask(onlyRange.id);assert.equal(onlyRangeDone.sourceChecksumVerified,undefined);assert.deepEqual(await readFile(onlyRangeDone.filePath),payload)
  console.log('PASS native: whole representation digest, mismatch retained, range-only digest not promoted, Windows provenance outcome')
  await invoke('updateSettings', { proxyMode: 'manual', proxy: `http://127.0.0.1:${proxy.address().port}` })
  const proxyProbe = await invoke('probe', `http://baran-proxy-test.invalid:${server.address().port}/proxy`)
  assert.equal(proxyProbe.size, payload.length); assert.ok(proxied > 0, 'manual proxy must receive the request')
  await invoke('updateSettings', { proxyMode: 'manual', proxy: `socks5h://127.0.0.1:${socks.address().port}` })
  const socksProbe = await invoke('probe', `http://baran-socks-test.invalid:${server.address().port}/socks`)
  assert.equal(socksProbe.size, payload.length); assert.ok(socksConnections > 0, 'SOCKS5h adapter must tunnel the HTTP request')
  await invoke('updateSettings', { proxyMode: 'direct', proxy: '', globalSpeedLimit: 65536 })
  const paused = await invoke('addDownload', { url: `${origin}/pause`, kind: 'http', fileName: 'pause.bin' })
  const pauseDeadline = Date.now() + 6000
  let pausedTask
  while (Date.now() < pauseDeadline) {
    pausedTask = (await invoke('snapshot')).tasks.find(task => task.id === paused.id)
    if (pausedTask.downloaded > 0) break
    await new Promise(done => setTimeout(done, 50))
  }
  assert.ok(pausedTask.downloaded > 0 && pausedTask.downloaded < payload.length)
  await invoke('pauseTask', paused.id)
  const pauseMeta = JSON.parse(await readFile(`${pausedTask.filePath}.pulse-meta`, 'utf8'))
  assert.ok(pauseMeta.downloaded > 0)
  await invoke('updateSettings', { globalSpeedLimit: 0 })
  await invoke('resumeTask', paused.id)
  const resumed = await waitTask(paused.id); assert.deepEqual(await readFile(resumed.filePath), payload)
  console.log('PASS native: HTTP proxy and SOCKS5h tunnel receive traffic, rate limit delays bytes, pause drains writers and resume preserves exact data')
  const stalled = await invoke('addDownload', { url: `${origin}/stall-body`, kind: 'http', fileName: 'stall.bin', connections: 1 })
  await waitTask(stalled.id, 'downloading'); await new Promise(done => setTimeout(done, 200))
  const pauseStart = Date.now(); await invoke('pauseTask',stalled.id)
  assert.ok(Date.now()-pauseStart < 2000, 'stalled body cancellation must not wait for the socket timeout')
  assert.ok((await stat(`${(await invoke('snapshot')).tasks.find(t=>t.id===stalled.id).filePath}.pulse-part`)).isFile())
  console.log('PASS MDM regression #1328: pause aborts a stalled response promptly and retains partial data')
  await assert.rejects(invoke('addDownload', { url: `${origin}/hash`, kind: 'http', expectedSha256: 'bad' }), /SHA-256/)
  const digest = createHash('sha256').update(payload).digest('hex')
  const verified = await invoke('addDownload', { url: `${origin}/hash-good`, kind: 'http', fileName: 'hash-good.bin', expectedSha256: digest })
  const verifiedDone = await waitTask(verified.id); assert.equal(verifiedDone.checksum,digest)
  const mismatch = await invoke('addDownload', { url: `${origin}/hash-bad`, kind: 'http', fileName: 'hash-bad.bin', expectedSha256: '0'.repeat(64) })
  const failedHash = await waitTask(mismatch.id,'error'); assert.match(failedHash.error,/SHA-256 mismatch/)
  diagnosticSuccessId = verified.id; diagnosticErrorId = mismatch.id
  await assert.rejects(stat(failedHash.filePath), { code: 'ENOENT' }); assert.deepEqual(await readFile(`${failedHash.filePath}.pulse-part`),payload)
  await invoke('pauseTask',mismatch.id); await invoke('setTaskChecksum',mismatch.id,digest); await invoke('resumeTask',mismatch.id)
  assert.equal((await waitTask(mismatch.id)).checksum,digest)
  console.log('PASS native integrity: valid digest completes, mismatch preserves unpublished partial data, corrected expected digest reuses verified bytes')
  const limited = await invoke('addDownload', { url: `${origin}/per-file-limit`, kind: 'http', fileName:'limited.bin', connections:1, speedLimit:32768 })
  const fastStart=Date.now(); const fast = await invoke('addDownload',{url:`${origin}/uncapped`,kind:'http',fileName:'uncapped.bin',connections:1})
  await waitTask(fast.id); assert.ok(Date.now()-fastStart < 3000,'one limited task must not block an unlimited task')
  assert.notEqual((await invoke('snapshot')).tasks.find(t=>t.id===limited.id).status,'completed')
  await assert.rejects(invoke('setTaskSpeedLimit',limited.id,-1))
  const wakeLimit=Date.now(); await invoke('setTaskSpeedLimit',limited.id,0); await invoke('setTaskCloseOnComplete',limited.id,true)
  const unlimited=await waitTask(limited.id); assert.deepEqual(await readFile(unlimited.filePath),payload); assert.equal(unlimited.closeProgressOnComplete,true)
  assert.ok(Date.now()-wakeLimit < 2000,'removing a limit wakes the active transfer without pause/resume')
  const rateWait=await invoke('addDownload',{url:`${origin}/rate-wait`,kind:'http',fileName:'rate-wait.bin',connections:1,speedLimit:1024})
  await waitTask(rateWait.id,'downloading'); const limitPause=Date.now(); await invoke('pauseTask',rateWait.id)
  assert.ok(Date.now()-limitPause < 2000,'rate waiting must remain cancelable')
  await invoke('updateSettings',{showProgressWindow:false})
  assert.equal(JSON.parse(await readFile(join(profile,'pulse-state.json'),'utf8')).settings.showProgressWindow,false)
  console.log('PASS MDM regression #621: per-file cap is independent, removing it wakes the live transfer, rate waits cancel promptly, and window preferences persist')
  const multi=await invoke('addDownload',{url:`${origin}/multi-limit`,kind:'http',fileName:'multi-limit.bin',connections:8,speedLimit:65536})
  await waitTask(multi.id,'downloading'); await new Promise(done=>setTimeout(done,200)); await invoke('pauseTask',multi.id)
  await invoke('resumeTask',multi.id)
  const resumeDeadline=Date.now()+3000; let resumedBytes=0
  while(Date.now()<resumeDeadline) { resumedBytes=(await invoke('snapshot')).tasks.find(t=>t.id===multi.id).downloaded; if(resumedBytes>0)break; await new Promise(done=>setTimeout(done,50)) }
  assert.ok(resumedBytes>0,'a resumed segmented task must discard throttle reservations from its canceled run')
  await invoke('setTaskSpeedLimit',multi.id,0); const multiDone=await waitTask(multi.id)
  assert.deepEqual(await readFile(multiDone.filePath),multiPayload)
  console.log('PASS native: segmented resume discards canceled throttle debt and completes with exact bytes')
  await invoke('updateSettings',{globalSpeedLimit:65536})
  const globalMulti=await invoke('addDownload',{url:`${origin}/multi-limit`,kind:'http',fileName:'global-multi.bin',connections:8})
  await waitTask(globalMulti.id,'downloading'); await new Promise(done=>setTimeout(done,200)); await invoke('pauseTask',globalMulti.id); await invoke('resumeTask',globalMulti.id)
  const globalDeadline=Date.now()+3000; let globalBytes=0
  while(Date.now()<globalDeadline) { globalBytes=(await invoke('snapshot')).tasks.find(t=>t.id===globalMulti.id).downloaded; if(globalBytes>0)break; await new Promise(done=>setTimeout(done,50)) }
  assert.ok(globalBytes>0,'global cap must not retain canceled segment reservations either')
  await invoke('updateSettings',{globalSpeedLimit:0}); assert.deepEqual(await readFile((await waitTask(globalMulti.id)).filePath),multiPayload)
  console.log('PASS native: global throttling also resumes without canceled-worker debt')
  const video = await invoke('probeYoutube', 'https://www.youtube.com/watch?v=local-native-fixture')
  assert.equal(video.chapters[0].title,'Intro')
  assert.equal(video.title, 'Native media fixture'); assert.ok(video.formats.some(format => format.id === '22'))
  for (const name of ['baran-sign-in-test', 'baran-private-test', 'baran-age-test']) {
    await assert.rejects(invoke('probeYoutube', `https://www.youtube.com/watch?v=${name}`), /Settings . Tools/)
  }
  const mediaTask = await invoke('addDownload', { kind: 'youtube', url: 'https://www.youtube.com/watch?v=local-native-fixture', fileName: 'media-fixture.mp4', youtube: { selector: '22' } })
  const mediaDone = await waitTask(mediaTask.id)
  assert.ok(phases.get(mediaTask.id).has('verifying'), 'postprocessing reported on stderr must reach the progress window')
  assert.equal(await readFile(mediaDone.filePath, 'utf8'), 'Baran native media fixture')
  assert.equal(mediaDone.size, (await stat(mediaDone.filePath)).size, 'final file size must override inaccurate CLI progress')
  const needsFfmpeg=await invoke('addDownload',{kind:'youtube',url:'https://www.youtube.com/watch?v=local-native-fixture',fileName:'separate-tracks.mp4',youtube:{selector:'137+bestaudio/best'}})
  assert.match((await waitTask(needsFfmpeg.id,'error')).error,/FFmpeg is required/)
  const galleryPreview=await invoke('connected','galleryPreview',{url:'https://www.instagram.com/p/native-fixture/'})
  assert.equal(galleryPreview.entries.length,2)
  await assert.rejects(invoke('connected','galleryCollect',{previewId:'stale',ids:[0]}),/expired/)
  assert.equal((await invoke('connected','galleryCollect',{previewId:galleryPreview.previewId,ids:[0]})).added,1)
  await invoke('linksRemove',(await invoke('linksList')).filter(x=>x.source==='public-gallery').map(x=>x.id))
  assert.equal(await invoke('instagramCollect', 'https://www.instagram.com/p/native-fixture/'), 2)
  const instagram = (await invoke('linksList')).filter(link => link.source.includes('instagram.com'))
  assert.equal(instagram.length, 2); assert.ok(instagram.some(link => link.fileName.endsWith('.mp4')))
  assert.ok(!instagram.some(link => link.url.includes('malicious.invalid')))
  console.log('PASS native: media CLI boundaries handle video metadata, completed output files and Instagram photo/video filtering (fixture tools, no live account)')
  tracker = new TrackerServer({ http: true, udp: false, ws: false })
  tracker.on('warning', error => errors.push(`tracker: ${error.message}`))
  await new Promise(done => tracker.listen(0, '127.0.0.1', done))
  const announce = `http://127.0.0.1:${tracker.http.address().port}/announce`
  seeder = new WebTorrent({ dht: false, lsd: false, utp: false, tracker: { udp: false, ws: false } })
  seeder.on('error', error => errors.push(`seeder: ${error.message}`))
  const torrent = await new Promise((done, reject) => {
    seeder.once('error', reject)
    seeder.seed(Buffer.from(payload), { name: 'private-test.bin', private: true, announce: [announce] }, done)
  })
  occupiedPeerPort = createTcpServer(socket => socket.destroy())
  await new Promise(done => occupiedPeerPort.listen(0, '0.0.0.0', done))
  await invoke('updateSettings', { torrentPort: occupiedPeerPort.address().port, torrentDownloadLimit: 0, torrentUploadLimit: 0, seedAfterComplete: false })
  const torrentTask = await invoke('addTorrent', { data: Buffer.from(torrent.torrentFile).toString('base64'), name: 'private-test', dir: downloads })
  const torrentDone = await waitTask(torrentTask.id, 'completed', 30000)
  assert.deepEqual(await readFile(torrentDone.filePath), payload)
  assert.ok(torrentDone.torrent.files.length > 0)
  console.log('PASS native: with the configured peer port occupied, bundled aria2 downloads a private torrent with exact final file contents')
  // Multi-file selection is validated against actual aria2 metadata before transfer.
  const selectedSeedFolder=join(profile,'selected-torrent-seed'),selectedDestination=join(profile,'selected-torrent-downloads')
  await mkdir(selectedSeedFolder,{recursive:true});await mkdir(selectedDestination,{recursive:true})
  const firstSelected=Buffer.alloc(512*1024),secondSelected=Buffer.alloc(512*1024)
  for(let i=0;i<firstSelected.length;i++){firstSelected[i]=(i*73+17)%251;secondSelected[i]=(i*31+29)%253}
  await writeFile(join(selectedSeedFolder,'first.bin'),firstSelected);await writeFile(join(selectedSeedFolder,'second.bin'),secondSelected)
  const multiSelectedSeed=await new Promise(done=>seeder.seed([join(selectedSeedFolder,'first.bin'),join(selectedSeedFolder,'second.bin')],{name:'selected-private',pieceLength:65536,private:true,announce:[announce]},done))
  const chosenIndex=multiSelectedSeed.files.findIndex(file=>file.name==='second.bin');assert.ok(chosenIndex>=0)
  const collisionDirectory=join(profile,'torrent-owner-collision'),collisionPath=join(collisionDirectory,...multiSelectedSeed.files[chosenIndex].path.split('/'))
  await mkdir(join(collisionPath,'..'),{recursive:true});await writeFile(collisionPath,'Existing owner bytes')
  const collisionTask=await invoke('addTorrent',{data:Buffer.from(multiSelectedSeed.torrentFile).toString('base64'),name:'owner-collision',dir:collisionDirectory,fileIndices:[chosenIndex],seedMinutes:0})
  const collisionError=await waitTask(collisionTask.id,'error')
  assert.match(collisionError.error,/already exists/);assert.equal(await readFile(collisionPath,'utf8'),'Existing owner bytes')
  await invoke('removeTask',collisionTask.id,false)
  const unrelated=join(selectedDestination,'unrelated.bin');await writeFile(unrelated,'Keep this owner file')
  await invoke('updateSettings',{torrentDownloadLimit:65536})
  const selectedTask=await invoke('addTorrent',{data:Buffer.from(multiSelectedSeed.torrentFile).toString('base64'),name:'selected-private',dir:selectedDestination,fileIndices:[chosenIndex],seedMinutes:0,seedRatioPercent:0})
  let selectedProgress;const selectedDeadline=Date.now()+15000
  while(Date.now()<selectedDeadline){selectedProgress=(await invoke('snapshot')).tasks.find(t=>t.id===selectedTask.id);if(selectedProgress.status==='error')throw Error(selectedProgress.error);if(selectedProgress.downloaded>0&&selectedProgress.downloaded<secondSelected.length)break;await new Promise(ok=>setTimeout(ok,50))}
  assert.ok(selectedProgress.downloaded>0&&selectedProgress.downloaded<secondSelected.length)
  await invoke('pauseTask',selectedTask.id);await waitTask(selectedTask.id,'paused')
  const torrentDetails=await invoke('connected','torrentDetails',{taskId:selectedTask.id})
  assert.equal(torrentDetails.files.filter(f=>f.selected).length,1);assert.equal(torrentDetails.files.find(f=>f.selected).index,chosenIndex)
  assert.ok(torrentDetails.trackers.every(url=>!url.includes('/announce')),'Tracker detail strips paths and passkeys')
  await assert.rejects(invoke('connected','torrentConfigure',{taskId:selectedTask.id,fileIndices:[99999],seedMinutes:1}),/not present/)
  await assert.rejects(invoke('connected','torrentConfigure',{taskId:selectedTask.id,fileIndices:[chosenIndex],seedMinutes:1,trackers:[announce]}),/Confirm/)
  await invoke('connected','torrentConfigure',{taskId:selectedTask.id,fileIndices:[chosenIndex],seedMinutes:1,seedRatioPercent:100,trackers:[announce],confirmTrackers:true})
  await invoke('updateSettings',{torrentDownloadLimit:0});await invoke('resumeTask',selectedTask.id)
  const selectedDone=await waitTask(selectedTask.id,'completed',30000)
  assert.equal(selectedDone.size,secondSelected.length);assert.equal(selectedDone.downloaded,secondSelected.length)
  const selectedFile=selectedDone.torrent.files.find(f=>f.selected);assert.deepEqual(await readFile(selectedFile.path),secondSelected)
  assert.equal(await readFile(unrelated,'utf8'),'Keep this owner file')
  await invoke('pauseTask',selectedTask.id)
  console.log('PASS native: real private multi-file torrent selection, metadata bounds, paused configuration, seed policy, tracker consent and selected-byte accounting')
  const remoteSeed = await new Promise(done => seeder.seed(Buffer.from(payload), { name: 'remote-test.bin', private: true, announce: [announce] }, done))
  remoteTorrentMetadata = Buffer.from(remoteSeed.torrentFile)
  await invoke('updateSettings', { proxyMode: 'manual', proxy: `http://127.0.0.1:${proxy.address().port}` })
  const remoteTorrent = await invoke('addTorrent', { uri: `http://baran-torrent-test.invalid:${server.address().port}/metadata.torrent`, name: 'remote metadata', dir: downloads, startAt: Date.now() + 1200 })
  const proxyBefore = proxied
  await new Promise(done => setTimeout(done, 250)); assert.equal(proxied, proxyBefore, 'future torrent must not fetch metadata early')
  const remoteDone = await waitTask(remoteTorrent.id, 'completed', 30000)
  assert.deepEqual(await readFile(remoteDone.filePath), payload)
  assert.ok(proxied > proxyBefore, 'HTTP torrent metadata must use the selected web proxy')
  console.log('PASS native: scheduled HTTP torrent metadata respects time and web proxy before the local torrent engine starts')
} finally {
  child.stdin.end(); const code = await Promise.race([exited, new Promise(done => setTimeout(() => { child.kill(); done(-1) }, 10000).unref())])
  rateServer.closeAllConnections(); await new Promise(done=>rateServer.close(done));
  redirectTarget.closeAllConnections(); await new Promise(done=>redirectTarget.close(done));
  server.closeAllConnections(); await new Promise(done => server.close(done))
  proxy.closeAllConnections(); await new Promise(done => proxy.close(done))
  for (const socket of socksSockets) socket.destroy(); await new Promise(done => socks.close(done))
  if (seeder) await new Promise(done => seeder.destroy(done))
  if (tracker) await new Promise(done => tracker.close(done))
  if (occupiedPeerPort) await new Promise(done => occupiedPeerPort.close(done))
  assert.equal(code, 0, errors.join('\n'))
}
const diagnosticFolder = join(profile, 'diagnostics')
const diagnosticFiles = (await readdir(diagnosticFolder)).filter(name => /^events(?:\.[1-4])?\.jsonl$/.test(name))
assert.ok(diagnosticFiles.length > 0 && diagnosticFiles.length <= 5)
const diagnosticText = (await Promise.all(diagnosticFiles.map(name => readFile(join(diagnosticFolder, name), 'utf8')))).join('\n')
const diagnosticRows = diagnosticText.split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line))
const successfulEvents = diagnosticRows.filter(row => row.taskId === diagnosticSuccessId)
const failedEvents = diagnosticRows.filter(row => row.taskId === diagnosticErrorId)
assert.ok(successfulEvents.some(row => row.component === 'http' && row.event === 'request.begin' && row.fields.requestId))
assert.ok(successfulEvents.some(row => row.component === 'http' && row.event === 'response' && [200, 206].includes(row.fields.status)))
assert.ok(successfulEvents.some(row => row.component === 'storage' && row.event === 'published'))
assert.ok(failedEvents.some(row => row.event === 'failed' && row.fields.exceptions?.length > 0))
assert.ok(failedEvents.some(row => row.event === 'state' && row.fields.state === 'error' && /SHA-256 mismatch/.test(row.fields.reason)))
for (const sensitive of [profile, 'fixture=private', 'Bearer fixture-only', 'local-test-only', 'sig=a%2Bb']) assert.ok(!diagnosticText.includes(sensitive), 'diagnostic history excludes private request data')
console.log('PASS native: real download phases and typed failures correlate by task with sanitized bounded JSONL')
const restart = spawnSync(resolve('dist/native/Baran Download Manager.exe'), ['--test-driver', '--profile', profile], {
  input: JSON.stringify({ id: 'restored', method: 'linksList', args: [] }) + '\n', encoding: 'utf8', timeout: 10000
})
assert.equal(restart.status, 0, restart.stderr)
const restoredInbox = restart.stdout.split(/\r?\n/).filter(Boolean).map(line => JSON.parse(line)).find(message => message.id === 'restored').result
assert.ok(restoredInbox.some(link => link.url === 'https://example.com/file?sig=a%2Bb'))
assert.ok(restoredInbox.some(link => link.fileName === 'instagram_fixture_2.mp4'))
console.log('PASS native: acknowledged inbox links and extracted Instagram filenames survive a full process restart')
// A distinct isolated profile runs the production headless entry point. The
// named event is only available to this Windows user and shares the GUI mutex.
const headlessProfile=join(profile,'headless')
await mkdir(headlessProfile,{recursive:true})
await writeFile(join(headlessProfile,'pulse-state.json'),JSON.stringify({version:1,settings:{downloadDir:downloads,automationEnabled:true,launchAtStartup:false,wakeToRun:false},tasks:[]}))
const headless=spawn(resolve('dist/native/Baran Download Manager.exe'),['--headless','--profile',headlessProfile],{windowsHide:true,stdio:'ignore'})
const headlessExit=new Promise(ok=>headless.once('exit',ok))
try{
  let listed
  const deadline=Date.now()+12000
  while(Date.now()<deadline){
    listed=spawnSync(resolve('dist/native/baran-cli.exe'),['list'],{encoding:'utf8',timeout:3000,windowsHide:true,env:{...process.env,BARAN_AUTOMATION_TEST_PIPE:''}})
    if(listed.status===0)break
    await new Promise(ok=>setTimeout(ok,150))
  }
  assert.equal(listed.status,0,listed.stderr)
  assert.deepEqual(JSON.parse(listed.stdout).tasks,[])
  const second=spawnSync(resolve('dist/native/Baran Download Manager.exe'),['--headless','--profile',headlessProfile],{windowsHide:true,timeout:5000})
  assert.equal(second.status,1,'headless and GUI share singleton ownership')
  const stop=spawnSync(resolve('dist/native/Baran Download Manager.exe'),['--headless-stop'],{windowsHide:true,timeout:5000})
  assert.equal(stop.status,0)
  assert.equal(await Promise.race([headlessExit,new Promise(ok=>setTimeout(()=>ok(-1),10000))]),0)
  console.log('PASS native: production headless core starts without WebView, same-user CLI works, singleton enforced, graceful local stop')
}finally{if(headless.exitCode===null){headless.kill();await headlessExit}}
