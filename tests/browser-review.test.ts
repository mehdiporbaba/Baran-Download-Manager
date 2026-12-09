import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { runInNewContext } from 'node:vm'
import { test } from 'node:test'

function review(options: { reply?: any; cookies?: any[]; permission?: boolean; tab?: any; armed?: any; urls?: string[] } = {}) {
  const calls: any[] = [], events: string[] = []
  const session: any = { browserRecapture: options.armed }
  let listener: any
  const event = { addListener() {} }
  const tab = options.tab || { id: 4, url: 'https://example.com/account', incognito: false }
  const api: any = {
    runtime: {
      id: 'baran-fixture', getURL: (path: string) => 'chrome-extension://baran-fixture/' + path,
      onInstalled: event, onMessage: { addListener(fn: any) { listener = fn } },
      async sendNativeMessage(_host: string, value: any) { calls.push(JSON.parse(JSON.stringify(value))); return options.reply || { ok: true, count: 1, replaced: true, downloadPrompt: true } }
    },
    storage: {
      local: { async get() { return { captureDownloads: true } }, async set() {} },
      session: { async get() { return { ...session } }, async set(value: any) { Object.assign(session,value) }, async remove(key: string) { delete session[key] } }
    },
    permissions: { onAdded: event, async contains() { return options.permission !== false } },
    contextMenus: { onClicked: event },
    action: { async setTitle() {}, async setBadgeText() {} },
    tabs: { async query() { return [tab] } },
    cookies: {
      async getAllCookieStores() { events.push('stores'); return [{id:'normal',tabIds:[4]}] },
      async getAll(value: any) { events.push('cookies');assert.equal(value.storeId,'normal');return options.cookies || [] }
    },
    scripting: { async executeScript(input: any) { assert.equal(input.world,'ISOLATED');return [{result: options.urls || []}] } },
    downloads: {
      onCreated: event, async pause() { events.push('pause') },
      async search() { return [{state:'in_progress',paused:true}] },
      async cancel() { events.push('cancel') }, async resume() { events.push('resume') }
    }
  }
  const scope: any = { chrome: api, URL, TextEncoder }
  runInNewContext(readFileSync('browser-extension/background.js','utf8'),scope)
  const popup = {id:api.runtime.id,url:api.runtime.getURL('popup.html')}
  async function message(value: any, sender = popup): Promise<any> {
    return new Promise(resolve => { if (!listener(value,sender,resolve)) resolve(undefined) })
  }
  return { scope, calls, events, session, message, popup }
}

test('only the popup can request session cookies, task data or arm recapture', async () => {
  const ext = review()
  for (const action of ['sessionCollect','recentDownloads','recaptureArm']) {
    const reply = await ext.message({action,url:'https://example.com/file'}, {id:'baran-fixture',url:'https://example.com'} as any)
    assert.equal(reply,undefined)
  }
  assert.deepEqual(ext.calls,[]);assert.deepEqual(ext.events,[])
})
test('one-link session uses the normal active tab store and exact site, excluding invalid cookie prefixes', async () => {
  const base = {name:'__Host-session',value:'fixture',path:'/',domain:'example.com',hostOnly:true,secure:true}
  const ext = review({cookies:[base,{...base,name:'__Host-wrong',hostOnly:false},{...base,name:'__Secure-wrong',secure:false},{...base,name:'old',expirationDate:1}]})
  const reply=await ext.message({action:'sessionCollect',url:'https://example.com/file#fragment'})
  assert.equal(reply.ok,true);assert.equal(ext.calls.length,1)
  assert.equal(ext.calls[0].action,'sessionImport');assert.equal(ext.calls[0].url,'https://example.com/file')
  assert.equal(ext.calls[0].cookie,'__Host-session=fixture')
  assert.ok(ext.calls[0].expiresAt>Date.now()&&ext.calls[0].expiresAt<=Date.now()+600000)
  for (const options of [{permission:false},{tab:{id:4,url:'https://example.com',incognito:true}},{tab:{id:4,url:'https://other.example',incognito:false}}]) {
    const denied=review({...options,cookies:[base]})
    assert.equal((await denied.message({action:'sessionCollect',url:'https://example.com/file'})).ok,false)
    assert.equal(denied.events.includes('cookies'),false);assert.equal(denied.calls.length,0)
  }
})
test('armed recapture replaces exactly one existing task instead of importing a duplicate', async () => {
  const armed={ticket:'one-use',origin:'https://example.com',expiresAt:Date.now()+300000}
  const ext=review({armed})
  await ext.scope.captureDownload({id:1,state:'in_progress',url:'https://example.com/new.zip?token=changed'})
  assert.deepEqual(ext.calls,[{action:'recapture',ticket:'one-use',url:'https://example.com/new.zip?token=changed'}])
  assert.deepEqual(ext.events,['pause','cancel']);assert.equal(ext.session.browserRecapture,undefined)
})
test('failed file verification preserves the browser download and recapture ticket', async () => {
  const armed={ticket:'retry',origin:'https://example.com',expiresAt:Date.now()+300000}
  const ext=review({armed,reply:{ok:false,error:'File version differs'}})
  await ext.scope.captureDownload({id:1,state:'in_progress',url:'https://example.com/new.zip'})
  assert.deepEqual(ext.events,['pause','resume']);assert.equal(ext.session.browserRecapture.ticket,'retry')
  assert.equal(ext.calls[0].action,'recapture')
})
test('expired tickets are deleted and unrelated origins never consume a pending task', async () => {
  for (const expired of [true,false]) {
    const armed={ticket:'bounded',origin:expired?'https://example.com':'https://elsewhere.example',expiresAt:Date.now()+(expired?-1:300000)}
    const ext=review({armed})
    await ext.scope.captureDownload({id:1,state:'in_progress',url:'https://example.com/file'})
    assert.equal(ext.calls[0].action,'import');assert.equal(ext.calls[0].intent,'download')
    assert.equal(Boolean(ext.session.browserRecapture),!expired)
  }
})
test('overlay collection revalidates the visible URL and refuses private or forged content senders', async () => {
  const ext=review({urls:['https://cdn.example/media.m3u8']})
  const sender:any={id:'baran-fixture',url:'https://example.com',tab:{id:4,incognito:false}}
  assert.equal((await ext.message({action:'overlayCollect',url:'https://cdn.example/media.m3u8'},sender)).ok,true)
  assert.equal(ext.calls[0].action,'import');assert.deepEqual(ext.calls[0].urls,['https://cdn.example/media.m3u8'])
  assert.equal((await ext.message({action:'overlayCollect',url:'https://unrelated.example/file'},sender)).ok,false)
  assert.equal(await ext.message({action:'overlayCollect',url:'https://cdn.example/media.m3u8'},{...sender,tab:{id:4,incognito:true}}),undefined)
  assert.equal(await ext.message({action:'overlayCollect',url:'https://cdn.example/media.m3u8'},{...sender,id:'other'}),undefined)
  assert.equal(ext.calls.length,1)
})
test('visible media discovery keeps HLS/DASH links but rejects hidden, DRM, blob and empty elements', () => {
  const ext=review()
  const node=(patch:any={})=>({tagName:'VIDEO',currentSrc:'',src:'',dataset:{},getClientRects:()=>[{}],querySelectorAll:()=>[],...patch})
  const nodes=[node({src:'https://example.com/list.m3u8'}),node({src:'https://example.com/list.mpd'}),node({currentSrc:'blob:https://example.com/id',src:'https://example.com/fallback.mp4'}),node({src:'https://example.com/drm.mp4',mediaKeys:{}}),node({src:'https://example.com/hidden.mp4',getClientRects:()=>[]}),node(),node({src:'https://example.com/invisible.mp4',hidden:true})]
  ext.scope.document={baseURI:'https://example.com/page',querySelectorAll:()=>nodes}
  ext.scope.window={getSelection:()=>null}
  ext.scope.getComputedStyle=(node:any)=>({visibility:node.hidden?'hidden':'visible'})
  assert.deepEqual(Array.from(ext.scope.pageLinks(true)),['https://example.com/list.m3u8','https://example.com/list.mpd'])
})
test('Firefox capture exclusions inspect encoded attachment filenames', async () => {
  const ext=review()
  assert.equal(ext.scope.attachmentFileName([{name:'Content-Disposition',value:"attachment; filename*=UTF-8''sample%2Epdf"}]),'sample.pdf')
  assert.equal(ext.scope.captureAllowed({excludedExtensions:['.pdf']},'https://example.com/get?id=1',3000,'sample.pdf'),false)
  assert.equal(ext.scope.captureAllowed({},'file:///tmp/file',3000,''),false)
})

test('media overlays follow SPA additions, suppress encrypted media, and release observers on removal', async () => {
  const ext = review(), scheduled = new Map<number, () => void>(), windowEvents = new Map(), documentEvents = new Map()
  let nextTimer = 1, observer: any
  class Element {
    tagName: string; children: Element[] = []; parent: Element | null = null; shadow: Element | null = null
    events = new Map<string, any>(); style: any = {}; dataset: any = {}; isConnected = true; textContent = ''; disabled = false; type = ''
    currentSrc = ''; src = ''; mediaKeys: any = null
    constructor(tag: string) { this.tagName = tag.toUpperCase() }
    setAttribute() {}
    append(...children: Element[]) { for (const child of children) { this.children.push(child);child.parent=this } }
    attachShadow() { this.shadow = new Element('shadow');return this.shadow }
    addEventListener(type: string, fn: any) { this.events.set(type,fn) }
    remove() { if (this.parent) this.parent.children=this.parent.children.filter(c=>c!==this);this.isConnected=false }
    getClientRects() { return [{}] }
    getBoundingClientRect() { return {top:50,bottom:200,left:50,right:400,width:350,height:150} }
    querySelector() { return null }
  }
  const media: Element[] = [new Element('video')];media[0].src='https://example.com/a.mp4'
  const root=new Element('html')
  ext.scope.document={baseURI:'https://example.com/page',documentElement:root,createElement:(tag:string)=>new Element(tag),querySelectorAll:()=>media,addEventListener:(type:string,fn:any)=>documentEvents.set(type,fn),removeEventListener:(type:string)=>documentEvents.delete(type)}
  ext.scope.window={addEventListener:(type:string,fn:any)=>windowEvents.set(type,fn),removeEventListener:(type:string)=>windowEvents.delete(type)}
  ext.scope.HTMLMediaElement=Element
  ext.scope.MutationObserver=class { disconnected=false;constructor(public callback:any){observer=this}observe(){}disconnect(){this.disconnected=true} }
  ext.scope.innerHeight=800;ext.scope.innerWidth=1000
  ext.scope.setTimeout=(fn:()=>void)=>{const id=nextTimer++;scheduled.set(id,fn);return id}
  ext.scope.clearTimeout=(id:number)=>scheduled.delete(id)
  ext.scope.getComputedStyle=()=>({visibility:'visible',display:'block'})
  const messages:any[]=[];ext.scope.chrome.runtime.sendMessage=async (m:any)=>{messages.push(m);return {ok:true,count:1}}
  const flush=()=>{for(const [id,fn]of scheduled){scheduled.delete(id);fn()}}
  assert.equal(ext.scope.mediaOverlay(true).count,1)
  let buttons=root.children[0].shadow!.children.filter(c=>c.tagName==='BUTTON')
  await buttons[0].events.get('click')({isTrusted:false});assert.equal(messages.length,0)
  await buttons[0].events.get('click')({isTrusted:true,stopPropagation(){},preventDefault(){}})
  assert.equal(messages[0].url,'https://example.com/a.mp4')
  const second=new Element('audio');second.src='https://example.com/b.mp3';media.push(second)
  observer.callback();flush()
  buttons=root.children[0].shadow!.children.filter(c=>c.tagName==='BUTTON');assert.equal(buttons.length,2)
  documentEvents.get('encrypted')({isTrusted:true,target:second});flush()
  assert.equal(root.children[0].shadow!.children.filter(c=>c.tagName==='BUTTON').length,1)
  assert.equal(ext.scope.mediaOverlay(false).enabled,false)
  assert.equal(root.children.length,0);assert.equal(observer.disconnected,true)
  assert.equal(scheduled.size,0);assert.equal(windowEvents.size,0);assert.equal(documentEvents.size,0)
})
