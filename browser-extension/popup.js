const api = globalThis.browser || globalThis.chrome
const button = document.getElementById('collect')
const status = document.getElementById('status')
async function connection() {
  const result = await api.runtime.sendMessage({ action: 'connection' })
  if (!result?.ok) throw new Error(result?.error || 'Baran is not connected. Use Baran Settings → Browser integration → Firefox → Repair connection.')
  if (!result.downloadPrompt) throw new Error('Update Baran desktop: this version cannot open browser download prompts.')
  return result
}
document.getElementById('connection').addEventListener('click', async () => {
  status.textContent = 'Checking… / در حال بررسی…'
  try { const result = await connection(); status.textContent = `Connected to Baran ${result.version}. / اتصال برقرار است.` }
  catch (error) { status.textContent = error.message }
})
document.getElementById('addons').addEventListener('click', () => {
  api.tabs.create({url: globalThis.browser ? 'about:addons' : 'chrome://extensions/'}).catch(() => { status.textContent = 'Open about:addons in Firefox and disable the other download-manager extension. / افزونهٔ دانلودمنیجر قبلی را در مدیریت افزونه‌ها خاموش کن.' })
})
async function collect(action) {
  button.disabled = true
  status.textContent = 'Collecting…'
  try {
    const result = await api.runtime.sendMessage({ action })
    if (!result?.ok) throw new Error(result?.error || 'Could not connect.')
    status.textContent = `${result.count} new links added. Review them in Baran.`
  } catch (error) { status.textContent = `${error.message} Check that the native host is registered and Baran is running.` }
  finally { button.disabled = false }
}
button.addEventListener('click', () => collect('collect'))
document.getElementById('media').addEventListener('click', () => collect('media'))

const capture = document.getElementById('capture')
Promise.all([
  api.storage.local.get('captureDownloads'),
  api.permissions.contains({ permissions: ['downloads'] })
]).then(([settings, allowed]) => { capture.checked = Boolean(settings.captureDownloads && allowed) })
capture.addEventListener('change', async () => {
  try {
    // Request directly inside the click gesture, before another awaited call.
    const permissions = globalThis.browser ? { permissions: ['downloads', 'webRequest', 'webRequestBlocking'], origins: ['http://*/*', 'https://*/*'] } : { permissions: ['downloads'] }
    const allowed = !capture.checked || await api.permissions.request(permissions)
    capture.checked = capture.checked && allowed
    if (capture.checked) await connection()
    await api.storage.local.set({ captureDownloads: capture.checked })
    status.textContent = capture.checked
      ? 'Capture enabled. Disable the old download-manager extension. Baran will show New download. / گرفتن دانلود فعال شد؛ افزونهٔ قبلی را خاموش کن.'
      : 'Browser download handoff is off. / گرفتن دانلود خاموش است.'
  } catch (error) { capture.checked = false; await api.storage.local.set({ captureDownloads: false }).catch(() => {}); status.textContent = error.message }
})
api.storage.local.get('lastCapture').then(value => { if (value.lastCapture) document.getElementById('last').textContent = `${value.lastCapture.ok ? '✓' : '!'} ${value.lastCapture.message}` })

const hostList=document.getElementById('excludedHosts'), extensionList=document.getElementById('excludedExtensions'), minimum=document.getElementById('minimumKiB')
api.storage.local.get(['excludedHosts','excludedExtensions','minimumBytes']).then(s=>{
  hostList.value=(s.excludedHosts||[]).join(', ')
  extensionList.value=(s.excludedExtensions||[]).join(', ')
  minimum.value=String(Math.floor((s.minimumBytes||0)/1024))
})
document.getElementById('saveRules').addEventListener('click',async()=>{
  try{
    const hosts=[...new Set(hostList.value.split(/[,\s]+/).filter(Boolean).map(s=>s.toLowerCase()))]
    const extensions=[...new Set(extensionList.value.split(/[,\s]+/).filter(Boolean).map(s=>s.toLowerCase()))]
    const size=Number(minimum.value)
    if(hosts.length>100||extensions.length>100||hosts.some(h=>!/^([a-z0-9-]+\.)*[a-z0-9-]+$/.test(h))||extensions.some(e=>!/^\.[a-z0-9]{1,16}$/.test(e))||!Number.isInteger(size)||size<0||size>1048576)throw new Error('Invalid capture exclusions or size.')
    await api.storage.local.set({excludedHosts:hosts,excludedExtensions:extensions,minimumBytes:size*1024})
    status.textContent='Capture rules saved. / قواعد ذخیره شد.'
  }catch(error){status.textContent=error.message}
})
document.getElementById('sessionSend').addEventListener('click',async()=>{
  const input=document.getElementById('sessionUrl')
  try{
    const u=new URL(input.value.trim())
    if(u.protocol!=='https:'||u.username||u.password)throw new Error('Choose an HTTPS link.')
    if(!document.getElementById('sessionConsent').checked)throw new Error('Confirm the one-link cookie transfer first.')
    const allowed=await api.permissions.request({permissions:['cookies'],origins:[u.origin+'/*'],...(globalThis.browser?{data_collection:['authenticationInfo']}: {})})
    if(!allowed)throw new Error('Session permission denied.')
    const result=await api.runtime.sendMessage({action:'sessionCollect',url:u.href})
    if(!result?.ok)throw new Error(result?.error||'Session import failed.')
    input.value='';document.getElementById('sessionConsent').checked=false
    status.textContent='One link staged for review; session expires in 10 minutes. / لینک برای بررسی اضافه شد.'
  }catch(error){status.textContent=error.message}
})
let mediaRows=[]
document.getElementById('mediaPreview').addEventListener('click',async()=>{
  try{
    const result=await api.runtime.sendMessage({action:'mediaPreview'})
    if(!result?.ok)throw new Error(result?.error||'Media preview failed.')
    const list=document.getElementById('mediaList');list.replaceChildren();mediaRows=[]
    for(const url of result.urls||[]){
      const label=document.createElement('label'),check=document.createElement('input'),text=document.createElement('span')
      check.type='checkbox';check.checked=false;text.textContent=url;label.append(check,text);list.append(label)
      mediaRows.push({check,url})
    }
    status.textContent=mediaRows.length+' visible media URLs. / رسانه‌های قابل بررسی'
  }catch(error){status.textContent=error.message}
})
document.getElementById('mediaSelected').addEventListener('click',async()=>{
  try{
    const urls=mediaRows.filter(row=>row.check.checked).map(row=>row.url)
    if(!urls.length)throw new Error('Select media first.')
    const result=await api.runtime.sendMessage({action:'mediaSelection',urls})
    if(!result?.ok)throw new Error(result?.error||'Media collection failed.')
    status.textContent=result.count+' links staged for review.'
  }catch(error){status.textContent=error.message}
})

let overlaysEnabled = false
document.getElementById('overlayToggle').addEventListener('click', async () => {
  try {
    const result = await api.runtime.sendMessage({action:'overlayToggle',enabled:!overlaysEnabled})
    if (!result?.ok) throw new Error(result?.error || 'Could not change media buttons.')
    overlaysEnabled = result.enabled
    document.getElementById('overlayToggle').setAttribute('aria-pressed',String(overlaysEnabled))
    status.textContent = overlaysEnabled ? 'Media buttons enabled on this tab. / دکمهٔ باران روی رسانه‌های این تب فعال شد.' : 'Media buttons removed. / دکمه‌های رسانه برداشته شد.'
  } catch (error) { status.textContent = error.message }
})
document.getElementById('recentRefresh').addEventListener('click', async () => {
  try {
    const result = await api.runtime.sendMessage({action:'recentDownloads'})
    if (!result?.ok) throw new Error(result?.error || 'Could not read recent downloads.')
    const list = document.getElementById('recentList'); list.replaceChildren()
    for (const task of (result.tasks || []).slice(0,20)) {
      const row = document.createElement('li'), name = document.createElement('bdi'), state = document.createElement('span')
      name.textContent = task.name || 'Download'
      const percent = task.size > 0 ? Math.min(100,Math.floor(task.downloaded/task.size*100))+'%' : ''
      state.textContent = ' — '+(task.status || '')+' '+percent
      row.append(name,state); list.append(row)
    }
    if (!result.tasks?.length) { const row=document.createElement('li');row.textContent='No recent downloads · دانلودی وجود ندارد';list.append(row) }
    const select=document.getElementById('recaptureTicket');select.replaceChildren()
    const empty=document.createElement('option');empty.value='';empty.textContent='Choose a task · انتخاب دانلود';select.append(empty)
    for (const pending of result.recaptures || []) {
      const option=document.createElement('option');option.value=pending.ticket
      option.textContent=pending.name+' — '+pending.origin;select.append(option)
    }
    status.textContent='Recent downloads refreshed. / فهرست دانلودها به‌روز شد.'
  } catch (error) { status.textContent=error.message }
})
document.getElementById('recaptureArm').addEventListener('click', async () => {
  try {
    const ticket=document.getElementById('recaptureTicket').value
    if (!ticket) throw new Error('First request browser recapture for a paused task in Baran, then refresh this list.')
    const result=await api.runtime.sendMessage({action:'recaptureArm',ticket})
    if (!result?.ok) throw new Error(result?.error || 'Could not arm recapture.')
    status.textContent='Click the file download on its original site. Baran will verify and replace the existing task link. / لینک فایل را در سایت اصلی بزنید؛ پس از بررسی، لینک همان دانلود جایگزین می‌شود.'
  } catch (error) { status.textContent=error.message }
})
document.getElementById('recaptureDisarm').addEventListener('click', async () => {
  const result=await api.runtime.sendMessage({action:'recaptureDisarm'})
  status.textContent=result?.ok?'Recapture disarmed. / دریافت لینک جایگزین متوقف شد.':result?.error || 'Could not disarm recapture.'
})
