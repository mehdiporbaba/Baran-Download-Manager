// Real DOM keyboard checks in a fresh headless browser profile. This exercises
// the shared React Modal and production CSS, never the owner's browser or app.
import assert from 'node:assert/strict'
import { createServer } from 'node:http'
import { readFile, readdir } from 'node:fs/promises'
import { resolve, join } from 'node:path'
import { build } from 'esbuild'
import { chromium } from 'playwright-core'
import { rendererBaseline } from './fixtures/render-baseline.mjs'

const assetDir = resolve('out/renderer/assets')
const styles = (await readdir(assetDir)).filter(name => name.endsWith('.css'))
assert.ok(styles.length, 'Build the renderer once before running accessibility checks')
const css = (await Promise.all(styles.map(name => readFile(join(assetDir,name),'utf8')))).join('\n')
const result = await build({entryPoints:['tests/fixtures/modal-accessibility.tsx'],bundle:true,write:false,format:'iife',platform:'browser',target:'es2022',jsx:'automatic',define:{'process.env.NODE_ENV':'"production"'}})
const js = result.outputFiles[0].text
const server=createServer((req,res)=>{
  const url = new URL(req.url,'http://127.0.0.1')
  res.setHeader('Cache-Control','no-store')
  res.setHeader('Content-Security-Policy',"default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self'; connect-src 'none'")
  if(url.pathname==='/fixture.js'){res.writeHead(200,{'Content-Type':'text/javascript; charset=utf-8'});res.end(js);return}
  if(url.pathname==='/fixture.css'){res.writeHead(200,{'Content-Type':'text/css; charset=utf-8'});res.end(css);return}
  if(url.pathname!=='/'){res.writeHead(404);res.end();return}
  const fa=url.searchParams.get('lang')==='fa'
  res.writeHead(200,{'Content-Type':'text/html; charset=utf-8'})
  res.end(`<!doctype html><html lang="${fa?'fa':'en'}" dir="${fa?'rtl':'ltr'}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Baran isolated accessibility fixture</title><link rel="stylesheet" href="/fixture.css"></head><body><div id="root"></div><script src="/fixture.js"></script></body></html>`)
})
await new Promise((ok,fail)=>{server.once('error',fail);server.listen(0,'127.0.0.1',ok)})
const origin=`http://127.0.0.1:${server.address().port}`
let browser
try {
  browser=await chromium.launch({channel:process.env.BARAN_TEST_BROWSER_CHANNEL||(process.platform==='win32'?'msedge':'chromium'),headless:true})
  for(const lang of ['en','fa']){
    const context=await browser.newContext({viewport:{width:800,height:640},deviceScaleFactor:2,reducedMotion:'reduce'})
    await context.route('**/*',route=>new URL(route.request().url()).origin===origin?route.continue():route.abort())
    const page=await context.newPage(),errors=[]
    page.setDefaultTimeout(10000);page.on('pageerror',error=>errors.push(error.message))
    await page.goto(`${origin}/?lang=${lang}`)
    const opener=page.locator('#open-modal')
    await opener.focus();await page.keyboard.press('Enter')
    const title=lang==='fa'?'تنظیمات دانلود':'Download settings'
    const modal=page.getByRole('dialog',{name:title,exact:true})
    await modal.waitFor({state:'visible'})
    assert.equal(await modal.evaluate(node=>node.matches(':modal')),true,'dialog must use browser modal/top-layer semantics')
    assert.equal(await modal.evaluate(node=>getComputedStyle(node).direction),lang==='fa'?'rtl':'ltr')
    assert.equal(await page.locator('#inside-code').evaluate(node=>getComputedStyle(node).direction),'ltr','technical field keeps LTR in Persian')
    await page.locator('#outside-secondary').evaluate(node=>node.focus())
    assert.equal(await page.evaluate(()=>document.activeElement?.id==='outside-secondary'),false,'background must remain inert')
    await page.locator('#inside-name').focus()
    for(let i=0;i<9;i++){
      const key=i<6?'Tab':'Shift+Tab'
      await page.keyboard.press(key)
      // Edge may visit browser chrome at the native document boundary. It
      // reports body as activeElement; no page-background control may gain
      // focus, and the next step must return to the same modal.
      if(await page.evaluate(()=>document.activeElement===document.body))await page.keyboard.press(key)
      assert.equal(await modal.evaluate(node=>node.contains(document.activeElement)),true,'Tab and Shift+Tab never enter page-background controls and return to the topmost modal')
    }
    await page.locator('#open-nested').focus();await page.keyboard.press('Enter')
    const nested=page.getByRole('dialog',{name:lang==='fa'?'تأیید نهایی':'Final confirmation',exact:true})
    await nested.waitFor({state:'visible'})
    await page.locator('#inside-name').evaluate(node=>node.focus())
    assert.equal(await nested.evaluate(node=>node.contains(document.activeElement)),true,'parent dialog is inert while child is open')
    await page.keyboard.press('Escape')
    await nested.waitFor({state:'detached'})
    assert.equal(await page.evaluate(()=>document.activeElement?.id),'open-nested','nested close restores its trigger')
    assert.equal(await modal.evaluate(node=>node.open),true,'Escape closes only the topmost dialog')
    const animation=await modal.evaluate(node=>parseFloat(getComputedStyle(node).animationDuration))
    assert.ok(animation<=0.01,'reduced-motion preference limits modal animation')
    await page.keyboard.press('Escape')
    await modal.waitFor({state:'detached'})
    assert.equal(await page.evaluate(()=>document.activeElement?.id),'open-modal','closing restores the original trigger')
    assert.deepEqual(errors,[],'no React or runtime errors during keyboard interaction')
    if(lang==='en') console.log(JSON.stringify(await rendererBaseline(page)))
    await context.close()
  }
  console.log('PASS accessibility: real modal focus, background inertness, nested Escape/focus restore, Persian RTL/LTR and reduced motion at 2x scale')
} finally {
  if(browser)await browser.close()
  server.closeAllConnections()
  await new Promise(resolve=>server.close(resolve))
}
