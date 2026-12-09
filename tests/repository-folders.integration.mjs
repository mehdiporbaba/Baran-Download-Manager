import assert from 'node:assert/strict'
import {spawn} from 'node:child_process'
import {createInterface} from 'node:readline'
import {createServer} from 'node:http'
import {createServer as tcpServer} from 'node:net'
import {resolve,join,posix} from 'node:path'
import {mkdir,readFile,stat} from 'node:fs/promises'
const directory=resolve('.tools/repository-folders',`${Date.now()}-${process.pid}`)
await mkdir(directory,{recursive:true})
const payloads=new Map([['/root/a.bin',Buffer.from('Baran HTTP folder file')],['/root/sub/b.bin',Buffer.from('Nested Baran folder file')]])
let outside=0,bodyRequests=0
const http=createServer((req,res)=>{
  const path=new URL(req.url,'http://fixture').pathname
  if(path==='/root/'||path==='/root/sub/'||path==='/bad/'){
    const html=path==='/root/'?'<a href="a.bin">a</a><a href="sub/">sub</a><a href="../outside/">outside</a><a href="https://attacker.invalid/escape">cross origin</a>':path==='/root/sub/'?'<a href="b.bin">b</a><a href="../">parent</a>':'<a href="CON.txt">unsafe</a>'
    res.writeHead(200,{'Content-Type':'text/html','Content-Length':Buffer.byteLength(html)});res.end(html);return
  }
  const body=payloads.get(path)
  if(!body){outside++;res.writeHead(404);res.end();return}
  bodyRequests++;const range=/^bytes=(\d+)-(\d*)$/.exec(req.headers.range||'');const start=range?Number(range[1]):0,end=range&&range[2]?Math.min(Number(range[2]),body.length-1):body.length-1
  res.writeHead(range?206:200,{'Content-Type':'application/octet-stream','Content-Length':end-start+1,'ETag':'"folder-fixture"',...(range?{'Content-Range':`bytes ${start}-${end}/${body.length}`}:{})});res.end(body.subarray(start,end+1))
})
await new Promise(ok=>http.listen(0,'127.0.0.1',ok));const origin=`http://127.0.0.1:${http.address().port}`
const controls=new Set(),listeners=new Set(),ftpCommands=[]
const ftp=tcpServer(control=>{
  controls.add(control);control.on('error',()=>{});let pending='',chain=Promise.resolve(),passive,data,waitData,cwd='/',offset=0
  const reply=line=>{if(!control.destroyed)control.write(line+'\r\n')}
  const close=()=>{if(passive){passive.close();listeners.delete(passive);passive=null}if(data){data.destroy();data=null}}
  control.on('close',()=>{controls.delete(control);close()});reply('220 Baran folder FTP fixture')
  const absolute=arg=>posix.resolve(cwd,arg||'.')
  async function command(line){
    const split=line.indexOf(' '),cmd=(split<0?line:line.slice(0,split)).toUpperCase(),arg=split<0?'':line.slice(split+1)
    ftpCommands.push({cmd,arg:cmd==='PASS'?'[redacted]':arg})
    switch(cmd){
      case 'USER':reply('331 Password required');break
      case 'PASS':reply('230 Logged in');break
      case 'SYST':reply('215 UNIX Type: L8');break
      case 'FEAT':reply('211-Features\r\n SIZE\r\n MDTM\r\n REST STREAM\r\n211 End');break
      case 'OPTS':case 'TYPE':reply('200 OK');break
      case 'CWD':{const path=absolute(arg);if(['/','/root','/root/sub'].includes(path)){cwd=path;reply('250 Directory changed')}else reply('550 Directory unavailable');break}
      case 'PWD':reply(`257 "${cwd}" is current directory`);break
      case 'SIZE':{const body=payloads.get(absolute(arg));reply(body?'213 '+body.length:'550 Not a file');break}
      case 'MDTM':reply('213 20261201000000');break
      case 'REST':offset=Number(arg);reply('350 Restarting');break
      case 'PASV':case 'EPSV':{
        close();waitData=new Promise(ok=>{passive=tcpServer(socket=>{data=socket;controls.add(socket);socket.on('error',()=>{});socket.on('close',()=>controls.delete(socket));ok(socket)});listeners.add(passive)})
        await new Promise(ok=>passive.listen(0,'127.0.0.1',ok));const port=passive.address().port
        reply(cmd==='EPSV'?`229 Entering Extended Passive Mode (|||${port}|)`:`227 Entering Passive Mode (127,0,0,1,${Math.floor(port/256)},${port%256})`);break
      }
      case 'NLST':case 'RETR':{
        const path=absolute(arg)
        const bytes=cmd==='RETR'?payloads.get(path):path==='/root'?Buffer.from('a.bin\r\nsub\r\n'):path==='/root/sub'?Buffer.from('b.bin\r\n'):null
        if(!bytes){reply('550 Missing entry');break}reply('150 Opening data');const socket=await waitData
        await new Promise(ok=>socket.end(bytes.subarray(cmd==='RETR'?offset:0),ok));reply('226 Transfer complete');offset=0;break
      }
      case 'QUIT':reply('221 Goodbye');control.end();break
      case 'AUTH':reply('502 TLS fixture unavailable');break
      case 'ABOR':reply('226 Aborted');close();break
      default:reply('502 Unsupported');break
    }
  }
  control.on('data',bytes=>{pending+=bytes;let at;while((at=pending.indexOf('\r\n'))>=0){const line=pending.slice(0,at);pending=pending.slice(at+2);chain=chain.then(()=>command(line)).catch(()=>control.destroy())}})
})
await new Promise(ok=>ftp.listen(0,'127.0.0.1',ok));const ftpOrigin=`ftp://127.0.0.1:${ftp.address().port}`
const child=spawn(resolve('dist/native/Baran Download Manager.exe'),['--test-driver','--profile',join(directory,'profile')],{windowsHide:true,stdio:['pipe','pipe','pipe']})
let serial=0,stderr='';const pending=new Map();child.stderr.on('data',data=>{stderr+=data})
createInterface({input:child.stdout}).on('line',line=>{const message=JSON.parse(line),entry=pending.get(message.id);if(!entry)return;clearTimeout(entry.timeout);pending.delete(message.id);message.error?entry.reject(Error(message.error)):entry.resolve(message.result)})
const exit=new Promise(done=>child.on('exit',done))
function invoke(method,...args){return new Promise((resolve,reject)=>{const id=++serial,timeout=setTimeout(()=>{pending.delete(id);reject(Error(`Timeout ${method}: ${stderr}`))},30000);pending.set(id,{resolve,reject,timeout});child.stdin.write(JSON.stringify({id,method,args})+'\n')})}
const connected=(action,input)=>invoke('connected',action,input)
async function wait(id){const end=Date.now()+25000;while(Date.now()<end){const row=(await invoke('snapshot')).tasks.find(t=>t.id===id);if(row.status==='error')throw Error(row.error);if(row.status==='completed')return row;await new Promise(ok=>setTimeout(ok,50))}throw Error('Folder download timed out')}
try{
  await invoke('updateSettings',{launchAtStartup:false,archiveTestEnabled:false})
  await assert.rejects(connected('repositoryPreview',{provider:'http',repository:origin+'/bad/'}),/Unsafe/)
  const preview=await connected('repositoryPreview',{provider:'http',repository:origin+'/root/'})
  assert.deepEqual(preview.files.map(f=>f.path).sort(),['a.bin','sub/b.bin']);assert.equal(outside,0);assert.equal(bodyRequests,0,'Preview must not download file bodies')
  assert.ok(preview.files.every(f=>!Object.hasOwn(f,'headers')&&!Object.hasOwn(f,'url')))
  const destination=join(directory,'http-downloads')
  await assert.rejects(connected('repositoryQueue',{previewId:preview.id,ids:[0],directory:destination,confirm:false}),/Confirm/)
  const queued=await connected('repositoryQueue',{previewId:preview.id,ids:preview.files.map(f=>f.id),directory:destination,confirm:true})
  await Promise.all(queued.map(t=>wait(t.id)))
  assert.deepEqual(await readFile(join(destination,'a.bin')),payloads.get('/root/a.bin'));assert.deepEqual(await readFile(join(destination,'sub','b.bin')),payloads.get('/root/sub/b.bin'))
  await assert.rejects(connected('repositoryQueue',{previewId:preview.id,ids:[0],directory:destination,confirm:true}),/already queued/)
  await assert.rejects(connected('repositoryPreview',{provider:'ftp',repository:ftpOrigin+'/root/',ftpUser:'private',ftpPassword:'private',authorized:true}),/anonymous/)
  const ftpPreview=await connected('repositoryPreview',{provider:'ftp',repository:ftpOrigin+'/root/'})
  assert.deepEqual(ftpPreview.files.map(f=>f.path).sort(),['a.bin','sub/b.bin']);assert.ok(!ftpCommands.some(c=>c.cmd==='RETR'),'FTP preview must not retrieve files')
  const ftpDestination=join(directory,'ftp-downloads'),target=ftpPreview.files.find(f=>f.path==='sub/b.bin')
  const ftpQueued=await connected('repositoryQueue',{previewId:ftpPreview.id,ids:[target.id],directory:ftpDestination,confirm:true})
  await wait(ftpQueued[0].id);assert.deepEqual(await readFile(join(ftpDestination,'sub','b.bin')),payloads.get('/root/sub/b.bin'))
  await assert.rejects(stat(join(ftpDestination,'a.bin')))
  console.log('PASS folder repositories: real HTTP/FTP bounded previews, origin/path safety, consent, preserved directories, selected exact files and duplicate queue refusal')
}finally{
  child.stdin.end();const code=await Promise.race([exit,new Promise(done=>setTimeout(()=>{child.kill();done(-1)},10000).unref())])
  http.closeAllConnections();await new Promise(ok=>http.close(ok));for(const socket of controls)socket.destroy();for(const server of listeners)server.close();await new Promise(ok=>ftp.close(ok));assert.equal(code,0,stderr)
}
