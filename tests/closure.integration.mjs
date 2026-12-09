import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdir } from 'node:fs/promises'
import { resolve, join } from 'node:path'

assert.equal(process.platform, 'win32', 'Closure integration requires Windows DPAPI and WinVerifyTrust')
const directory = resolve('.tools/closure-integration', `${Date.now()}-${process.pid}`)
await mkdir(directory, { recursive: true })
const executable = join(directory, 'ClosureFixture.exe')
const sources = [
  'tests/ClosureFixture.cs',
  'native/Json.cs',
  'native/BrowserSessionPolicy.cs',
  'native/ProtectedRequestState.cs',
  'native/BackgroundWork.cs',
  'native/ToolTrust.cs',
  'native/UpdatePackage.cs'
]
const compile = spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`, [
  '/nologo', '/langversion:5', '/r:System.Core.dll', '/r:System.Security.dll', '/r:System.Web.Extensions.dll',
  `/out:${executable}`, ...sources.map(source => resolve(source))
], { encoding: 'utf8', timeout: 30000, windowsHide: true })
assert.equal(compile.error, undefined, compile.error?.message)
assert.equal(compile.status, 0, compile.stdout + compile.stderr)
const result = spawnSync(executable, [join(directory, 'profile')], { encoding: 'utf8', timeout: 60000, windowsHide: true })
process.stdout.write(result.stdout ?? '')
assert.equal(result.error, undefined, result.error?.message)
assert.equal(result.status, 0, (result.stderr ?? '') + (result.stdout ?? ''))
const metrics = result.stdout.split(/\r?\n/).filter(line => line.startsWith('{')).map(line => JSON.parse(line))
assert.equal(metrics.length, 2, 'Expected parser and isolated file measurements')
const parser = metrics.find(metric => metric.fixture === 'bounded-update-parser-mutations')
const disk = metrics.find(metric => metric.fixture === 'isolated-file-stream-baseline')
assert.ok(parser && disk, 'Missing a required closure measurement')
assert.equal(parser.metadataCases, 1024)
assert.equal(parser.malformedCmsCases, 128)
assert.equal(parser.maxInputBytes, 8192)
assert.equal(parser.seed, 'deterministic-index-v1')
assert.ok(Number.isInteger(parser.elapsedMs) && parser.elapsedMs >= 0 && parser.elapsedMs < 30000)
assert.equal(disk.payloadBytes, 16 * 1024 * 1024)
assert.equal(disk.bufferBytes, 64 * 1024)
assert.equal(disk.flushed, true)
assert.equal(disk.verified, true)
assert.match(disk.sha256, /^[a-f0-9]{64}$/)
for (const field of ['elapsedMs', 'writeFlushMs', 'readHashMs']) assert.ok(Number.isInteger(disk[field]) && disk[field] >= 0, field)
for (const field of ['workingSetBeforeBytes', 'workingSetBytes', 'peakWorkingSetBytes']) assert.ok(Number.isSafeInteger(disk[field]) && disk[field] > 0, field)
