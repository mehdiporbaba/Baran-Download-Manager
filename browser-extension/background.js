const HOST = 'com.baran.downloadmanager'
const api = globalThis.browser || globalThis.chrome

api.runtime.onInstalled.addListener(async () => {
  await api.contextMenus.removeAll()
    api.contextMenus.create({ id: 'pulse-link', title: 'Send link to Baran', contexts: ['link'], targetUrlPatterns: ['http://*/*', 'https://*/*'] })
    api.contextMenus.create({ id: 'pulse-page', title: 'Collect page links with Baran', contexts: ['page'], documentUrlPatterns: ['http://*/*', 'https://*/*'] })
    api.contextMenus.create({ id: 'pulse-media', title: 'Collect visible media with Baran', contexts: ['page', 'image', 'video', 'audio'], documentUrlPatterns: ['http://*/*', 'https://*/*'] })
})

// Exclusions are literal exact hostnames and file extensions, never executable patterns.
function captureAllowed(settings, value, size, fileName = '') {
  try {
    const url = new URL(value)
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) return false
    const hosts = Array.isArray(settings.excludedHosts) ? settings.excludedHosts : []
    const extensions = Array.isArray(settings.excludedExtensions) ? settings.excludedExtensions : []
    const path = (fileName || url.pathname).toLowerCase()
    const minimum = Number(settings.minimumBytes || 0)
    return !hosts.some(host => typeof host === 'string' && host.toLowerCase() === url.hostname.toLowerCase()) &&
      !extensions.some(ext => typeof ext === 'string' && /^\.[a-z0-9]{1,16}$/i.test(ext) && path.endsWith(ext.toLowerCase())) &&
      !(Number.isFinite(minimum) && minimum > 0 && (!(size >= 0) || size < minimum))
  } catch { return false }
}
function cookieHeader(cookies, target) {
  const valid = []
  for (const cookie of cookies) {
    const domain = String(cookie.domain || '').replace(/^\./, '').toLowerCase()
    const path = String(cookie.path || '/')
    const host = target.hostname.toLowerCase()
    if (!domain || (cookie.hostOnly ? host !== domain : host !== domain && !host.endsWith('.' + domain))) continue
    if (!(target.pathname === path || target.pathname.startsWith(path.endsWith('/') ? path : path + '/'))) continue
    if (cookie.secure && target.protocol !== 'https:' || cookie.partitionKey || cookie.firstPartyDomain || cookie.expirationDate && cookie.expirationDate <= Date.now()/1000) continue
    if (!/^[!#$%&'*+\-.^_|~0-9A-Za-z]+$/.test(cookie.name) || !/^[\x21\x23-\x2b\x2d-\x3a\x3c-\x5b\x5d-\x7e]*$/.test(cookie.value)) continue
    if (cookie.name.startsWith('__Host-') && (!cookie.secure || !cookie.hostOnly || path !== '/')) continue
    if (cookie.name.startsWith('__Secure-') && !cookie.secure) continue
    valid.push({name:cookie.name,value:cookie.value,path})
  }
  return valid.sort((a,b) => b.path.length - a.path.length).map(c => c.name + '=' + c.value).join('; ')
}
async function collectSession(value) {
  const target = new URL(value)
  if (target.protocol !== 'https:' || target.username || target.password) throw new Error('Choose an HTTPS link without embedded credentials.')
  target.hash = ''
  const [tab] = await api.tabs.query({active:true,currentWindow:true})
  if (!tab?.id || tab.incognito || !tab.url || new URL(tab.url).origin !== target.origin) throw new Error('Open the same HTTPS site in a normal browser tab first.')
  const permission = {permissions:['cookies'],origins:[target.origin+'/*'],...(globalThis.browser?{data_collection:['authenticationInfo']}: {})}
  if (!await api.permissions.contains(permission)) throw new Error('Session permission was not granted.')
  const stores = await api.cookies.getAllCookieStores()
  const store = stores.find(s => s.tabIds.includes(tab.id))
  if (!store) throw new Error('The active tab cookie store could not be identified.')
  const cookies = await api.cookies.getAll({url:target.href,storeId:store.id})
  if (cookies.length > 500) throw new Error('This site has too many cookies for one-link transfer.')
  const header = cookieHeader(cookies,target)
  if (!header || header.length > 8192) throw new Error('No supported session cookies, or cookie header exceeds its limit.')
  const result = await api.runtime.sendNativeMessage(HOST,{action:'sessionImport',url:target.href,cookie:header,expiresAt:Date.now()+10*60*1000})
  if (!result?.ok) throw new Error(result?.error || 'Desktop does not support session review.')
  return result
}
async function transfer(urls, intent = 'collect') {
  const valid = [...new Set(urls)].filter(value => {
    try { const url = new URL(value); return ['http:', 'https:'].includes(url.protocol) && !url.username && !url.password && value.length <= 8192 }
    catch { return false }
  })
  if (valid.length > 2000) throw new Error('Select fewer than 2000 links.')
  if (!valid.length) throw new Error('No HTTP or HTTPS links were found.')
  if (new TextEncoder().encode(JSON.stringify({ action: 'import', urls: valid })).length > 256 * 1024) throw new Error('Too many links for one transfer. Select fewer links.')
  const request = { action: 'import', urls: valid }
  if (intent === 'download') request.intent = 'download'
  const result = await api.runtime.sendNativeMessage(HOST, request)
  if (!result?.ok) throw new Error(result?.error || 'Open Baran and try again.')
  if (intent === 'download' && !result.downloadPrompt) throw new Error('Update Baran desktop to a version that supports browser download prompts.')
  return result
}
async function send(urls) { return (await transfer(urls)).count }
async function captureStatus(ok, message) {
  await api.storage.local.set({ lastCapture: { ok, message, at: Date.now() } }).catch(() => {})
  await api.action.setBadgeText({ text: ok ? 'OK' : '!' }).catch(() => {})
  await api.action.setTitle({ title: message }).catch(() => {})
}

// This function is serialized into the selected tab. It uses no page scripts,
// performance request history, authentication data or hidden media elements.
function pageLinks(mediaOnly) {
  const selection = window.getSelection()
  const range = selection?.rangeCount && !selection.isCollapsed ? selection.getRangeAt(0) : null
  const urls = new Set()
  const add = value => {
    if (typeof value !== 'string' || !value) return
    try { const u = new URL(value, document.baseURI); if (['http:', 'https:'].includes(u.protocol) && !u.username && !u.password && u.href.length <= 8192) urls.add(u.href) } catch { /* Unsupported page URL. */ }
  }
  let inspected = 0
  for (const node of document.querySelectorAll(mediaOnly ? 'img,video,audio' : 'a[href],area[href],video,audio')) {
    if (++inspected > 4000 || urls.size > 2000) break
    if (range && !range.intersectsNode(node)) continue
    if (mediaOnly && (!node.getClientRects().length || getComputedStyle(node).visibility === 'hidden')) continue
    if (node.tagName === 'VIDEO' || node.tagName === 'AUDIO') {
      if (node.mediaKeys || node.dataset.baranEncrypted === 'true') continue
      if (node.currentSrc && !/^https?:/i.test(node.currentSrc)) continue
      add(node.currentSrc || node.src)
      for (const source of node.querySelectorAll('source[src]')) add(source.src)
    } else add(node.currentSrc || node.href || node.src)
  }
  return [...urls]
}
async function collect(tabId, mediaOnly = false, preview = false) {
  const results = await api.scripting.executeScript({ target: { tabId }, world: 'ISOLATED', args: [mediaOnly], func: pageLinks })
  const urls = results[0]?.result || []
  if (preview) return [...new Set(urls)].filter(value => { try { const u=new URL(value);return ['http:','https:'].includes(u.protocol)&&!u.username&&!u.password&&value.length<=8192 } catch { return false } }).slice(0,200)
  return send(urls)
}

// Enabled only by an explicit popup action for the current normal tab. This
// isolated-world observer follows SPA video changes; navigation removes it.
function mediaOverlay(enabled) {
  const stateKey = '__baranMediaOverlay'
  if (globalThis[stateKey]) globalThis[stateKey].stop()
  if (!enabled) return { enabled: false, count: 0 }
  const extension = globalThis.browser || globalThis.chrome
  const root = document.createElement('div')
  root.setAttribute('data-baran-overlay', '')
  const shadow = root.attachShadow({ mode: 'closed' })
  const style = document.createElement('style')
  style.textContent = ':host{all:initial;position:fixed;inset:0;pointer-events:none;z-index:2147483647}button{position:fixed;pointer-events:auto;font:13px system-ui;color:#fff;background:#086bb4;border:1px solid #b5dfff;border-radius:6px;padding:7px 10px;max-width:220px;cursor:pointer}button:focus-visible{outline:3px solid #fff;outline-offset:2px}button:disabled{opacity:.7}'
  shadow.append(style)
  const controls = new Map()
  let timer = 0, closed = false
  const eligible = node => {
    if (!node.isConnected || node.mediaKeys || node.dataset.baranEncrypted === 'true' || !node.getClientRects().length) return ''
    const css = getComputedStyle(node)
    if (css.visibility === 'hidden' || css.display === 'none') return ''
    const value = node.currentSrc || node.src || node.querySelector('source[src]')?.src
    if (!value) return ''
    try { const u = new URL(value, document.baseURI); return ['http:', 'https:'].includes(u.protocol) && !u.username && !u.password && u.href.length <= 8192 ? u.href : '' } catch { return '' }
  }
  const update = () => {
    timer = 0
    if (closed) return
    const visible = new Set()
    let inspected = 0
    for (const node of document.querySelectorAll('video,audio')) {
      if (++inspected > 200 || visible.size >= 30) break
      const url = eligible(node), rect = node.getBoundingClientRect()
      if (!url || rect.width < 40 || rect.height < 20 || rect.bottom < 0 || rect.top >= innerHeight || rect.right < 0 || rect.left >= innerWidth) continue
      visible.add(node)
      let button = controls.get(node)
      if (!button) {
        button = document.createElement('button'); button.type = 'button'
        button.textContent = 'Baran · دریافت با باران'; button.title = 'Send this media URL to Baran for review · ارسال رسانه برای بررسی'
        button.addEventListener('click', async event => {
          if (!event.isTrusted) return
          event.stopPropagation(); event.preventDefault()
          const current = eligible(node); if (!current) { schedule(); return }
          button.disabled = true
          try {
            const result = await extension.runtime.sendMessage({ action: 'overlayCollect', url: current })
            if (!result?.ok) throw new Error(result?.error || 'Open Baran and try again.')
            button.textContent = 'Added · اضافه شد'
          } catch { button.textContent = 'Try again · تلاش دوباره' }
          finally { button.disabled = false }
        })
        controls.set(node, button); shadow.append(button)
      }
      button.style.top = Math.max(4, Math.min(innerHeight - 38, rect.top + 6)) + 'px'
      button.style.left = Math.max(4, Math.min(innerWidth - 210, rect.right - 210)) + 'px'
    }
    for (const [node, button] of controls) if (!visible.has(node)) { button.remove(); controls.delete(node) }
  }
  const schedule = () => { if (!timer && !closed) timer = setTimeout(update, 100) }
  const encrypted = event => { if (event.isTrusted && event.target instanceof HTMLMediaElement) { event.target.dataset.baranEncrypted = 'true'; schedule() } }
  const observer = new MutationObserver(schedule)
  observer.observe(document.documentElement, { subtree: true, childList: true, attributes: true, attributeFilter: ['src', 'class', 'style', 'hidden'] })
  window.addEventListener('scroll', schedule, true); window.addEventListener('resize', schedule)
  document.addEventListener('loadedmetadata', schedule, true); document.addEventListener('encrypted', encrypted, true)
  const stop = () => {
    closed = true; clearTimeout(timer); observer.disconnect()
    window.removeEventListener('scroll', schedule, true); window.removeEventListener('resize', schedule)
    document.removeEventListener('loadedmetadata', schedule, true); document.removeEventListener('encrypted', encrypted, true)
    window.removeEventListener('pagehide', stop); root.remove(); delete globalThis[stateKey]
  }
  globalThis[stateKey] = { stop }; window.addEventListener('pagehide', stop, { once: true })
  document.documentElement.append(root); update()
  return { enabled: true, count: controls.size }
}
async function reviewDownloads() {
  const result = await api.runtime.sendNativeMessage(HOST, { action: 'recentDownloads' })
  if (!result?.ok) throw new Error(result?.error || 'Update Baran desktop to view downloads.')
  return result
}
async function armedRecapture(value) {
  if (!api.storage.session) return null
  const { browserRecapture: item } = await api.storage.session.get('browserRecapture')
  if (!item) return null
  if (!Number.isFinite(item.expiresAt) || item.expiresAt <= Date.now()) { await api.storage.session.remove('browserRecapture'); return null }
  return new URL(value).origin === item.origin ? item : null
}
async function handoff(value) {
  const pending = await armedRecapture(value)
  if (!pending) return transfer([value], 'download')
  const result = await api.runtime.sendNativeMessage(HOST, { action: 'recapture', ticket: pending.ticket, url: value })
  if (!result?.ok || !result.replaced) throw new Error(result?.error || 'The replacement was not verified. Browser download kept.')
  await api.storage.session.remove('browserRecapture')
  return { ...result, recaptured: true }
}

api.contextMenus.onClicked.addListener((info, tab) => {
  if(!tab||tab.incognito)return
  const action = info.menuItemId === 'pulse-link' ? send([info.linkUrl]) : collect(tab.id, info.menuItemId === 'pulse-media')
  action.then(async () => {
    await api.action.setBadgeBackgroundColor({ color: '#16834c' })
    await api.action.setBadgeText({ text: 'OK' })
    await api.action.setTitle({ title: 'Links added to Baran. Review them before downloading.' })
  }).catch(async error => {
    await api.action.setBadgeBackgroundColor({ color: '#b42318' })
    await api.action.setBadgeText({ text: '!' })
    await api.action.setTitle({ title: error.message })
  })
})

api.runtime.onMessage.addListener((message, sender, respond) => {
  const popup = sender?.id === api.runtime.id && sender.url === api.runtime.getURL('popup.html')
  if (message?.action === 'overlayCollect') {
    if (sender?.id !== api.runtime.id || !sender.tab?.id || sender.tab.incognito) return false
    collect(sender.tab.id, true, true).then(urls => {
      if (!urls.includes(message.url)) throw new Error('Media changed or is no longer available on this page.')
      return send([message.url])
    }).then(count => respond({ok:true,count})).catch(error => respond({ok:false,error:error.message}))
    return true
  }
  if (!popup) return false
  ;(async () => {
    switch (message?.action) {
      case 'connection': return api.runtime.sendNativeMessage(HOST, { action: 'ping' })
      case 'recentDownloads': return reviewDownloads()
      case 'recaptureDisarm': await api.storage.session?.remove('browserRecapture'); return {ok:true}
      case 'recaptureArm': {
        if (!api.storage.session) throw new Error('This browser does not support session-only capture tickets.')
        const review = await reviewDownloads()
        const pending = (review.recaptures || []).find(item => item.ticket === message.ticket && item.expiresAt > Date.now())
        const [tab] = await api.tabs.query({active:true,currentWindow:true})
        if (!pending || !tab?.url || tab.incognito || new URL(tab.url).origin !== pending.origin) throw new Error('Open the original site in a normal tab, then choose its pending task.')
        const settings = await api.storage.local.get('captureDownloads')
        if (!settings.captureDownloads || !await api.permissions.contains({permissions:['downloads']})) throw new Error('Enable browser download capture first.')
        await api.storage.session.set({browserRecapture:pending}); return {ok:true,expiresAt:pending.expiresAt}
      }
      case 'sessionCollect': return collectSession(message.url)
      case 'overlayToggle': {
        const [tab] = await api.tabs.query({active:true,currentWindow:true})
        if (!tab?.id || tab.incognito || !/^https?:/i.test(tab.url || '')) throw new Error('Open a normal web page first.')
        const results = await api.scripting.executeScript({target:{tabId:tab.id},world:'ISOLATED',args:[message.enabled===true],func:mediaOverlay})
        return {ok:true,...results[0]?.result}
      }
      case 'collect': case 'media': case 'mediaPreview': case 'mediaSelection': {
        const [tab] = await api.tabs.query({active:true,currentWindow:true})
        if (!tab?.id || tab.incognito) throw new Error('Open a normal web page first.')
        if (message.action === 'mediaSelection') {
          if (!Array.isArray(message.urls) || message.urls.length > 200) throw new Error('Select at most 200 media links.')
          const urls = await collect(tab.id,true,true)
          return {ok:true,count:await send(urls.filter(url=>message.urls.includes(url)))}
        }
        const value = await collect(tab.id,message.action!=='collect',message.action==='mediaPreview')
        return message.action==='mediaPreview'?{ok:true,urls:value}:{ok:true,count:value}
      }
      default: throw new Error('Unsupported browser action.')
    }
  })().then(respond).catch(error=>respond({ok:false,error:error.message}))
  return true
})

// Handoff is opt-in for each browser. Never cancel until the app acknowledges
// that it has staged the URL; restore the browser download when Baran is offline.
async function captureDownload(item) {
  if (item.state !== 'in_progress' || item.paused || item.incognito || item.byExtensionId) return
  let url
  try {
    url = new URL(item.finalUrl || item.url)
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) return
  } catch { return }
  const settings = await api.storage.local.get(['captureDownloads','excludedHosts','excludedExtensions','minimumBytes'])
  if (!settings.captureDownloads || !captureAllowed(settings,url.href,item.totalBytes,item.filename) || !await api.permissions.contains({ permissions: ['downloads'] })) return
  // A panel click is handled at the response stage. Never start a second GET
  // via downloads.onCreated when a site cannot reproduce its export.
  if (globalThis.browser && panelLink(url.href)) return
  let paused = false
  try {
    await api.downloads.pause(item.id)
    paused = true
    const [current] = await api.downloads.search({ id: item.id })
    if (!current || current.state !== 'in_progress' || !current.paused || current.incognito || current.byExtensionId) return
    if(!captureAllowed(settings,current.finalUrl||current.url||url.href,current.totalBytes??item.totalBytes,current.filename||item.filename))return
    const result = await handoff(current.finalUrl||current.url||url.href)
    await api.downloads.cancel(item.id)
    paused = false
    await captureStatus(true, result.recaptured ? 'Existing task link verified. Resume it in Baran.' : 'Download received by Baran. Confirm its New download window.')
  } catch (error) {
    await captureStatus(false, `Browser download kept: ${error.message}. If another download manager is active, disable its Firefox integration.`)
  } finally {
    if (paused) await api.downloads.resume(item.id).catch(() => {})
  }
}

const onDownload = item => { void captureDownload(item).catch(() => {}) }
function registerCaptureListener() {
  try { api.downloads?.onCreated.addListener(onDownload) } catch { /* Permission is optional until enabled. */ }
}
registerCaptureListener()
api.permissions.onAdded.addListener(registerCaptureListener)

// Firefox can offer binary downloads before the downloads event. CDN archives
// frequently omit Content-Disposition and retain signed query strings.
// Other extensions can still cancel the same request; this is not a priority lock.
function isDownloadResponse(details) {
  const header = name => (details.responseHeaders || []).find(value => value.name.toLowerCase() === name)?.value || ''
  if (/^attachment(?:\s*;|\s*$)/i.test(header('content-disposition'))) return true
  const type = header('content-type').split(';', 1)[0].trim().toLowerCase()
  if (/^application\/(?:zip|x-zip-compressed|x-rar-compressed|vnd\.rar|x-7z-compressed|gzip|x-gzip|x-tar|x-bzip2|x-msdownload|x-msdos-program|vnd\.microsoft\.portable-executable|x-iso9660-image|x-bittorrent)$/.test(type)) return true
  if (type && type !== 'application/octet-stream' && type !== 'binary/octet-stream') return false
  try { return /\.(?:zip|rar|7z|gz|tgz|bz2|xz|tar|exe|msi|msix|iso|img|dmg|deb|rpm|torrent)$/i.test(new URL(details.url).pathname) } catch { return false }
}
function attachmentFileName(headers) {
  const value = (headers || []).find(h=>h.name.toLowerCase()==='content-disposition')?.value || ''
  if (value.length > 4096) return ''
  const encoded = /(?:^|;)\s*filename\*\s*=\s*UTF-8''([^;\s]+)/i.exec(value)
  if (encoded) { try { return decodeURIComponent(encoded[1]) } catch { return '' } }
  const plain = /(?:^|;)\s*filename\s*=\s*(?:"([^"\r\n]*)"|([^;\s]+))/i.exec(value)
  return plain ? plain[1] || plain[2] || '' : ''
}
// Session-bound downloads are live responses, not replayable URLs.
// Keep aligned with native/BrowserSessionPolicy.cs.
function panelLink(value) {
  try {
    const url = new URL(value)
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) return false
    if (['2082','2083','2086','2087','2095','2096'].includes(url.port)) return true
    let path = url.pathname
    try { path = decodeURIComponent(path) } catch { /* Keep literal markers. */ }
    if (/\/cpsess\d+(?:\/|$)|\/wp-admin(?:\/?$|\/.*\.php(?:\/|$))/i.test(path)) return true
    for (const [name, v] of url.searchParams) {
      if (/^_(?:wpnonce|ajax_nonce)$/i.test(name)) return true
      if (/^_wp_http_referer$/i.test(name) && /\/wp-admin(?:\/|$|\?)/i.test(v)) return true
    }
  } catch { /* Invalid input is never a stream. */ }
  return false
}

function panelPort() {
  const port = api.runtime.connectNative(HOST)
  let pending, closed = false
  const fail = () => {
    closed = true
    if (pending) { clearTimeout(pending.timer); pending.reject(new Error('Baran disconnected')); pending = null }
  }
  port.onDisconnect.addListener(fail)
  port.onMessage.addListener(reply => {
    if (!pending) return
    const current = pending
    pending = null
    clearTimeout(current.timer)
    if (reply?.ok === true) current.resolve(reply)
    else current.reject(new Error('Baran rejected this transfer'))
  })
  return {
    request(message) {
      return new Promise((resolve, reject) => {
        if (pending || closed) return reject(new Error('Baran is unavailable'))
        pending = { resolve, reject, timer: setTimeout(fail, 30000) }
        try { port.postMessage(message) } catch { fail() }
      })
    },
    close() { fail(); try { port.disconnect() } catch { /* Already closed. */ } }
  }
}

// Firefox invalidates the channel ID by the time an attachment has waited
// for a native acknowledgement. Bind synchronously before the request starts.
// Pass through untouched unless the blocking headers listener selects the file.
const panelFilters = new Map()
function releasePanel(details) {
  const filter = panelFilters.get(details.requestId)
  if (!filter) return
  panelFilters.delete(details.requestId)
  try { filter.disconnect() } catch { /* Channel already closed. */ }
}
function bindPanel(details) {
  if (details.incognito || details.tabId < 0 || details.method !== 'GET' ||
      /^(moz|chrome)-extension:/i.test(details.originUrl || details.initiator || '') ||
      !panelLink(details.url) || !api.webRequest?.filterResponseData) return
  releasePanel(details)
  try {
    const filter = api.webRequest.filterResponseData(details.requestId)
    panelFilters.set(details.requestId, filter)
    const forget = () => { if (panelFilters.get(details.requestId) === filter) panelFilters.delete(details.requestId) }
    filter.onerror = forget
    filter.ondata = event => { forget(); filter.write(event.data); filter.disconnect() }
    filter.onstop = () => { forget(); filter.close() }
  } catch { /* Original channel stays intact. */ }
}

async function streamPanel(details) {
  const header = key => (details.responseHeaders || []).find(h => h.name.toLowerCase() === key)?.value || ''
  const contentType = header('content-type').split(';')[0].trim().toLowerCase() || 'application/octet-stream'
  if (['text/html','application/xhtml+xml'].includes(contentType) || header('content-range')) return {}
  if (!panelFilters.has(details.requestId) || !api.runtime.connectNative) return {}
  const rawSize = header('content-length')
  const size = (!header('content-encoding') || /^identity$/i.test(header('content-encoding'))) &&
    /^\d+$/.test(rawSize) ? Number(rawSize) : -1
  const ext = ({'text/csv':'csv','application/zip':'zip','application/json':'json','text/plain':'txt','application/pdf':'pdf'})[contentType] || 'bin'
  const fileName = attachmentFileName(details.responseHeaders) || 'export.' + ext
  let bridge, token, filter
  let offset = 0, queued = 0, stopped = false, finished = false, tail = Promise.resolve()
  const abort = async () => {
    if (token) await bridge.request({ action:'panelAbort', token }).catch(() => {})
    bridge?.close()
  }
  const finish = ok => {
    if (finished) return
    finished = true
    const result = ok ? 'Saved in Baran Download Manager. / فایل در باران ذخیره شد.' :
      'Transfer interrupted. Click the download again. / انتقال قطع شد. دوباره روی دانلود کلیک کنید.'
    try { filter.write(new TextEncoder().encode(result)) } catch { /* Tab closed. */ }
    try { filter.close() } catch { /* Request already closed. */ }
    if (ok) bridge.close()
    else void abort()
    void captureStatus(ok, result).catch(() => {})
  }
  try {
    bridge = panelPort()
    const start = await bridge.request({ action:'panelStart', url:details.url, fileName, size, contentType })
    if (!/^[a-f0-9]{32}$/i.test(start.token) || start.offset !== 0) throw new Error('Stream not acknowledged')
    token = start.token
    filter = panelFilters.get(details.requestId)
    if (!filter || filter.status === 'failed') throw new Error('Firefox channel unavailable')
    panelFilters.delete(details.requestId)
    filter.onerror = () => finish(false)
    // The host accepts 256 KiB frames. Wait for each acknowledged offset.
    filter.ondata = event => {
      if (finished || stopped) return
      const bytes = new Uint8Array(event.data)
      queued += bytes.length
      if (queued > 8 * 1024 * 1024) { finish(false); return }
      try { if (filter.status === 'transferringdata') filter.suspend() } catch { finish(false); return }
      tail = tail.then(async () => {
        for (let at = 0; at < bytes.length && !finished; at += 96 * 1024) {
          const chunk = bytes.subarray(at, at + 96 * 1024)
          let binary = ''
          for (let i = 0; i < chunk.length; i += 8192) binary += String.fromCharCode(...chunk.subarray(i, i + 8192))
          const ack = await bridge.request({ action:'panelChunk', token, offset, data:btoa(binary) })
          if (ack.offset !== offset + chunk.length) throw new Error('Unexpected stream position')
          offset = ack.offset
        }
        queued -= bytes.length
        if (!finished && !stopped && queued === 0 && filter.status === 'suspended') filter.resume()
      }).catch(() => finish(false))
    }
    filter.onstop = () => {
      stopped = true
      tail.then(async () => {
        if (finished) return
        if (size >= 0 && offset !== size) throw new Error('Short response')
        const end = await bridge.request({ action:'panelEnd', token, offset })
        finish(end.complete === true && end.offset === offset)
      }).catch(() => finish(false))
    }
    // Replace only this attachment with an inert receipt to avoid a duplicate file.
    const responseHeaders = details.responseHeaders.filter(h => !/^(content-(disposition|length|type|range|security-policy)|cache-control|etag|last-modified|refresh|x-content-type-options)$/i.test(h.name))
    responseHeaders.push({name:'Content-Type',value:'text/plain; charset=utf-8'},
      {name:'Content-Disposition',value:'inline'}, {name:'Cache-Control',value:'no-store'},
      {name:'X-Content-Type-Options',value:'nosniff'}, {name:'Content-Security-Policy',value:"default-src 'none'; sandbox"})
    return { responseHeaders }
  } catch {
    try { filter?.disconnect() } catch { /* No response consumed. */ }
    void abort()
    return {}
  }
}

async function captureAttachment(details) {
  try { return await selectAttachment(details) }
  finally { releasePanel(details) }
}
async function selectAttachment(details) {
  if (details.incognito || details.tabId < 0 || details.method !== 'GET' || details.statusCode !== 200 || !['main_frame', 'sub_frame'].includes(details.type)) return {}
  if (/^(moz|chrome)-extension:/i.test(details.originUrl || details.initiator || '')) return {}
  if (!isDownloadResponse(details)) return {}
  const setting = await api.storage.local.get(['captureDownloads','excludedHosts','excludedExtensions','minimumBytes'])
  const length=(details.responseHeaders||[]).find(h=>h.name.toLowerCase()==='content-length')?.value
  if(!captureAllowed(setting,details.url,length&&/^\d+$/.test(length)?Number(length):-1,attachmentFileName(details.responseHeaders)))return {}
  if (!setting.captureDownloads || !await api.permissions.contains({permissions: ['webRequest', 'webRequestBlocking'], origins: ['http://*/*', 'https://*/*']})) return {}
  try {
    if (panelLink(details.url)) return await streamPanel(details)
    const result = await handoff(details.url)
    await captureStatus(true, result.recaptured ? 'Existing task link verified. Resume it in Baran.' : 'Attachment received by Baran. Confirm its New download window.')
    return { cancel: true }
  } catch (error) {
    await captureStatus(false, `Browser download kept: ${error.message}`)
    return {}
  }
}
function registerAttachmentListener() {
  if (!globalThis.browser || !api.webRequest?.onHeadersReceived) return
  const frames = {urls: ['http://*/*', 'https://*/*'], types: ['main_frame', 'sub_frame']}
  try {
    if (!api.webRequest.onBeforeRequest.hasListener(bindPanel)) {
      api.webRequest.onBeforeRequest.addListener(bindPanel, frames, ['blocking'])
      api.webRequest.onErrorOccurred.addListener(releasePanel, frames)
      api.webRequest.onBeforeRedirect.addListener(releasePanel, frames)
    }
  } catch { /* Optional permissions may not have been granted yet. */ }
  try { if (!api.webRequest.onHeadersReceived.hasListener(captureAttachment)) api.webRequest.onHeadersReceived.addListener(captureAttachment, {urls: ['http://*/*', 'https://*/*'], types: ['main_frame', 'sub_frame']}, ['blocking', 'responseHeaders']) } catch { /* Optional permissions are granted during setup. */ }
}
registerAttachmentListener()
api.permissions.onAdded.addListener(registerAttachmentListener)
