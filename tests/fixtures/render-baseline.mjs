// An isolated, bounded browser-process baseline. Software renderers are
// identified explicitly; these timings are never presented as owner GPU data.
export async function rendererBaseline(page) {
  return page.evaluate(() => {
    const canvas = document.createElement('canvas'); canvas.width = 512; canvas.height = 512
    const gl = canvas.getContext('webgl2', { antialias: false, preserveDrawingBuffer: true })
    const memory = performance.memory
    const result = { fixture: 'isolated-renderer-webgl-baseline', width: 512, height: 512, iterations: 160, webgl2: Boolean(gl), heapUsedBytes: memory?.usedJSHeapSize ?? null, heapLimitBytes: memory?.jsHeapSizeLimit ?? null, networkRequests: 0 }
    if (!gl) return { ...result, status: 'unavailable', limitation: 'WebGL2 is disabled or unavailable in this headless browser; no GPU measurement is claimed' }
    const debug = gl.getExtension('WEBGL_debug_renderer_info')
    const renderer = String(debug ? gl.getParameter(debug.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER))
    const vendor = String(debug ? gl.getParameter(debug.UNMASKED_VENDOR_WEBGL) : gl.getParameter(gl.VENDOR))
    const samples = [], pixel = new Uint8Array(4)
    gl.viewport(0, 0, 512, 512)
    try {
      for (let n = 0; n < 176; n++) {
        const started = performance.now()
        gl.clearColor((n % 251) / 255, ((n * 3) % 251) / 255, ((n * 7) % 251) / 255, 1)
        gl.clear(gl.COLOR_BUFFER_BIT); gl.finish()
        if (n >= 16) samples.push(performance.now() - started)
      }
      gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, pixel)
      const expected = [175, (175 * 3) % 251, (175 * 7) % 251, 255]
      const verified = expected.every((value, index) => Math.abs(pixel[index] - value) <= 1) && gl.getError() === gl.NO_ERROR && !gl.isContextLost()
      if (!verified) throw new Error('WebGL baseline did not complete its actual render/readback work')
      samples.sort((a, b) => a - b)
      return { ...result, status: 'measured', renderer, vendor, softwareRenderer: /swiftshader|llvmpipe|softpipe|software|microsoft basic render/i.test(renderer), elapsedMs: samples.reduce((a, b) => a + b, 0), medianMs: samples[80], p95Ms: samples[152], maxMs: samples[159], readback: Array.from(pixel), verified, limitation: 'Wall-clock synchronized WebGL clears in an isolated headless renderer; includes driver and scheduling overhead, not an app FPS or physical GPU benchmark' }
    } finally { gl.getExtension('WEBGL_lose_context')?.loseContext(); canvas.remove() }
  })
}
