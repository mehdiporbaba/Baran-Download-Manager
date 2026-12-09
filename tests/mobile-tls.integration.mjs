import assert from 'node:assert/strict'
import { spawn, spawnSync } from 'node:child_process'
import { createInterface } from 'node:readline'
import { resolve, join } from 'node:path'
import { mkdir, writeFile } from 'node:fs/promises'
import { request } from 'node:https'
import { connect as tlsConnect } from 'node:tls'
import { X509Certificate, createHash, randomUUID } from 'node:crypto'

assert.equal(process.platform,'win32','Mobile TLS integration requires the Windows certificate store')
const directory=resolve('.tools/mobile-tls',`${Date.now()}-${process.pid}`)
await mkdir(directory,{recursive:true})
const setup=join(directory,'certificate.ps1'),remove=join(directory,'certificate-cleanup.ps1')
// Node is an intermediate process when CI starts in pwsh. Windows PowerShell
// must rebuild its own module path rather than loading inherited PS7 modules.
const certificateEnvironment={...process.env,BARAN_TLS_FIXTURE_SUBJECT:'CN=Baran isolated TLS fixture '+randomUUID().replaceAll('-','')}
for(const name of Object.keys(certificateEnvironment))if(/^(PSModulePath|WinPSModulePath)$/i.test(name))delete certificateEnvironment[name]
const powershell=join(process.env.SystemRoot||process.env.WINDIR,'System32','WindowsPowerShell','v1.0','powershell.exe')
const certificateBootstrap=String.raw`$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1') -ErrorAction Stop
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1') -ErrorAction Stop
Import-Module (Join-Path $PSHOME 'Modules\PKI\PKI.psd1') -ErrorAction Stop -WarningAction SilentlyContinue
if (-not (Get-PSDrive -Name Cert -ErrorAction SilentlyContinue)) { throw 'Windows certificate provider did not initialize' }
if ($env:BARAN_TLS_FIXTURE_SUBJECT -cnotmatch '^CN=Baran isolated TLS fixture [a-f0-9]{32}$') { throw 'Invalid fixture certificate ownership marker' }
`
const certificateCommand=file=>spawnSync(powershell,['-NoLogo','-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',file],{encoding:'utf8',timeout:30000,windowsHide:true,env:certificateEnvironment})
// A temporary leaf in CurrentUser/My. It is never added to a trusted root store;
// only this Node process receives the exact public certificate as its CA input.
await writeFile(setup,certificateBootstrap+String.raw`
$cert=New-SelfSignedCertificate -Subject $env:BARAN_TLS_FIXTURE_SUBJECT -CertStoreLocation 'Cert:\CurrentUser\My' -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -NotBefore (Get-Date).AddMinutes(-5) -NotAfter (Get-Date).AddDays(1) -TextExtension @('2.5.29.17={text}IPAddress=127.0.0.1','2.5.29.37={text}1.3.6.1.5.5.7.3.1')
@{thumbprint=$cert.Thumbprint;public=[Convert]::ToBase64String($cert.RawData)}|ConvertTo-Json -Compress
`)
await writeFile(remove,certificateBootstrap+String.raw`
$owned=@(Get-ChildItem -LiteralPath 'Cert:\CurrentUser\My' | Where-Object { $_.Subject -ceq $env:BARAN_TLS_FIXTURE_SUBJECT })
if ($owned.Count -gt 1) { throw 'Ambiguous fixture certificate cleanup' }
foreach ($cert in $owned) {
  if ($cert.Thumbprint -cnotmatch '^[A-F0-9]{40}$') { throw 'Invalid fixture certificate thumbprint' }
  Remove-Item -LiteralPath ('Cert:\CurrentUser\My\'+$cert.Thumbprint) -DeleteKey -Force -ErrorAction Stop
}
if (@(Get-ChildItem -LiteralPath 'Cert:\CurrentUser\My' | Where-Object { $_.Subject -ceq $env:BARAN_TLS_FIXTURE_SUBJECT }).Count -ne 0) { throw 'Fixture certificate cleanup failed' }
`)
try{
const prepared=certificateCommand(setup)
assert.equal(prepared.error,undefined,prepared.error?.message)
assert.equal(prepared.status,0,prepared.stdout+prepared.stderr)
const certificate=JSON.parse(prepared.stdout.trim()),ca=new X509Certificate(Buffer.from(certificate.public,'base64')).toString()
assert.match(certificate.thumbprint,/^[A-F0-9]{40}$/)
const child=spawn(resolve('dist/native/Baran Download Manager.exe'),['--test-driver','--profile',join(directory,'profile')],{windowsHide:true,stdio:['pipe','pipe','pipe']})
let serial=0,stderr='';const pending=new Map()
child.stderr.on('data',data=>{stderr+=data})
createInterface({input:child.stdout}).on('line',line=>{const message=JSON.parse(line),entry=pending.get(message.id);if(!entry)return;clearTimeout(entry.timeout);pending.delete(message.id);message.error?entry.reject(Error(message.error)):entry.resolve(message.result)})
const exit=new Promise(done=>{child.on('exit',done);child.on('error',error=>{stderr+=error.message;done(-1)})})
function invoke(action,input){return new Promise((resolve,reject)=>{const id=++serial,timeout=setTimeout(()=>{pending.delete(id);reject(Error(`Timeout ${action}: ${stderr}`))},15000);pending.set(id,{resolve,reject,timeout});child.stdin.write(JSON.stringify({id,method:'connected',args:[action,input]})+'\n')})}
function call(url,headers={},data,trust=ca){return new Promise((resolve,reject)=>{
  const body=data===undefined?null:Buffer.from(typeof data==='string'?data:JSON.stringify(data))
  const req=request(url,{method:body?'POST':'GET',agent:false,ca:trust,minVersion:'TLSv1.2',maxVersion:'TLSv1.2',headers:{...headers,...(body?{'Content-Type':'application/json','Content-Length':body.length}:{})}},res=>{const chunks=[];res.on('data',chunk=>chunks.push(chunk));res.on('end',()=>{const bytes=Buffer.concat(chunks);assert.equal(bytes.length,Number(res.headers['content-length']));resolve({status:res.statusCode,text:bytes.toString(),headers:res.headers})})})
  req.on('error',reject);req.setTimeout(12000,()=>req.destroy(Error('TLS request timeout')));req.end(body)
})}
async function raw(url,wire){const parsed=new URL(url);return new Promise((resolve,reject)=>{const socket=tlsConnect({host:parsed.hostname,port:Number(parsed.port),ca,minVersion:'TLSv1.2',maxVersion:'TLSv1.2'},()=>socket.write(wire));const chunks=[];socket.on('data',b=>chunks.push(b));socket.on('end',()=>resolve(Buffer.concat(chunks).toString()));socket.on('error',reject);socket.setTimeout(12000,()=>socket.destroy(Error('Raw TLS timeout')))})}
try{
  const mobile=await invoke('mobileStart',{address:'127.0.0.1',certificateThumbprint:certificate.thumbprint})
  assert.equal(mobile.tls,true);assert.match(mobile.url,/^https:\/\//)
  assert.equal(mobile.fingerprint,createHash('sha256').update(Buffer.from(certificate.public,'base64')).digest('hex').toUpperCase())
  await assert.rejects(call(mobile.url,{},undefined,[]),'Untrusted certificate must fail standard TLS validation')
  const auth={Authorization:'Bearer '+mobile.token}
  const status=await call(mobile.url+'api/status',auth);assert.equal(status.status,200);assert.equal(JSON.parse(status.text).scope,'control')
  const read=await invoke('mobileDeviceAdd',{name:'Read TLS fixture',scope:'read',minutes:1})
  const readonlyStatus=await call(mobile.url+'api/status',{Authorization:'Bearer '+read.token})
  assert.equal(readonlyStatus.status,200);assert.equal(JSON.parse(readonlyStatus.text).scope,'read');assert.equal(JSON.parse(readonlyStatus.text).expiresAt,read.expiresAt)
  assert.equal((await call(mobile.url+'api/command',{Authorization:'Bearer '+read.token},{action:'collect',url:'https://example.com/refused'})).status,403)
  const review=await invoke('mobileDeviceAdd',{name:'Review TLS fixture',scope:'review',minutes:1})
  assert.equal((await call(mobile.url+'api/command',{Authorization:'Bearer '+review.token},{action:'collect',url:'https://example.com/tls-review.zip'})).status,200)
  assert.equal((await call(mobile.url+'api/command',{Authorization:'Bearer '+review.token},{action:'resume',id:'missing'})).status,403)
  // Pending request starts while token is valid and finishes after revocation.
  const parsed=new URL(mobile.url),body=JSON.stringify({action:'collect',url:'https://example.com/revoked'})
  const pendingRequest=new Promise((resolve,reject)=>{
    const socket=tlsConnect({host:parsed.hostname,port:Number(parsed.port),ca,minVersion:'TLSv1.2',maxVersion:'TLSv1.2'},async()=>{
      socket.write(`POST /api/command HTTP/1.1\r\nHost: ${parsed.host}\r\nAuthorization: Bearer ${review.token}\r\nContent-Type: application/json\r\nContent-Length: ${Buffer.byteLength(body)}\r\n\r\n`)
      try{await invoke('mobileDeviceRevoke',{id:review.id});socket.write(body)}catch(e){reject(e);socket.destroy()}
    });let text='';socket.on('data',b=>{text+=b});socket.on('end',()=>resolve(text));socket.on('error',reject);socket.setTimeout(12000,()=>socket.destroy(Error('Revocation timeout')))
  })
  assert.match(await pendingRequest,/^HTTP\/1\.1 401 /)
  const extra=[]
  for(let i=0;i<6;i++)extra.push(await invoke('mobileDeviceAdd',{name:`Bounded device ${i}`,scope:'read',minutes:1}))
  await assert.rejects(invoke('mobileDeviceAdd',{name:'Ninth device',scope:'read',minutes:1}),/Maximum 8/)
  for(const device of extra)await invoke('mobileDeviceRevoke',{id:device.id})
  const held=[]
  try{
    for(let i=0;i<8;i++)await new Promise((resolve,reject)=>{
      const socket=tlsConnect({host:parsed.hostname,port:Number(parsed.port),ca,minVersion:'TLSv1.2',maxVersion:'TLSv1.2'},resolve)
      held.push(socket);socket.on('error',reject);socket.setTimeout(5000,()=>socket.destroy(Error('TLS slot fixture timeout')))
    })
    await assert.rejects(call(mobile.url+'api/status',auth),'A ninth simultaneous TLS connection must be refused')
  }finally{for(const socket of held)socket.destroy()}
  let recovered=false
  for(let i=0;i<20&&!recovered;i++){
    try{recovered=(await call(mobile.url+'api/status',auth)).status===200}catch{}
    if(!recovered)await new Promise(done=>setTimeout(done,25))
  }
  assert.ok(recovered,'Closing stalled TLS clients must release every connection slot')
  assert.equal((await call(mobile.url+'api/command',{...auth,Origin:'https://attacker.invalid'},{action:'collect',url:'https://example.com/blocked'})).status,403)
  const malformed=await raw(mobile.url,`POST /api/command HTTP/1.1\r\nHost: ${parsed.host}\r\nAuthorization: Bearer ${mobile.token}\r\nContent-Type: application/jsonp\r\nContent-Length: 2\r\n\r\n{}`)
  assert.match(malformed,/^HTTP\/1\.1 400 /)
  assert.equal((await call(mobile.url+'api/command',auth,'{invalid')).status,400)
  const page=await call(mobile.url);assert.match(page.text,/scope==='control'/);assert.match(page.headers['content-security-policy'],/frame-ancestors 'none'/)
  let limited=false;for(let i=0;i<125;i++){const result=await call(mobile.url+'api/status',{Authorization:'Bearer invalid'});if(result.status===429){limited=true;break}assert.equal(result.status,401)}assert.ok(limited,'TLS requests share the bounded rate limit')
  // Exercise the real server clock and real minimum pairing lifetime. Waiting
  // here also crosses the rate window; neither clock nor TLS is stubbed.
  while(Date.now()<=read.expiresAt)await new Promise(done=>setTimeout(done,Math.min(30000,Math.max(1,read.expiresAt-Date.now()+100))))
  assert.equal((await call(mobile.url+'api/status',{Authorization:'Bearer '+read.token})).status,401,'Expired device tokens must fail over TLS')
  assert.ok(!(await invoke('status')).mobile.devices.some(device=>device.id===read.id),'Expired device secrets must be pruned')
  await invoke('mobileStop');await assert.rejects(call(mobile.url+'api/status',auth))
  const restart=await invoke('mobileStart',{address:'127.0.0.1',certificateThumbprint:certificate.thumbprint})
  assert.notEqual(restart.token,mobile.token);assert.equal((await call(restart.url+'api/status',auth)).status,401)
  await invoke('mobileStop')
  console.log('PASS mobile TLS: real TLS 1.2, certificate trust/fingerprint, scoped device expiry, in-flight revoke, device/client bounds, framing, rate limiting and restart')
}finally{
  child.stdin.end();const code=await Promise.race([exit,new Promise(done=>setTimeout(()=>{child.kill();done(-1)},10000).unref())])
  assert.equal(code,0,stderr)
}
}finally{
  // This also runs when certificate creation output cannot be parsed or the
  // native driver fails to start. Only this invocation's exact leaf is owned.
  const cleanup=certificateCommand(remove)
  assert.equal(cleanup.error,undefined,cleanup.error?.message)
  assert.equal(cleanup.status,0,cleanup.stdout+cleanup.stderr)
}
