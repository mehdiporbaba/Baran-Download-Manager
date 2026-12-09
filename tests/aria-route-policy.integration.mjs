import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdir, copyFile } from 'node:fs/promises'
import { resolve, join } from 'node:path'

assert.equal(process.platform, 'win32', 'Selected-interface runtime checks require Windows adapter identities and file locks')
const root = resolve('.tools/aria-route-policy', `${Date.now()}-${process.pid}`)
await mkdir(root, { recursive: true })
const appRoot = resolve('dist/native'), app = join(appRoot, 'Baran Download Manager.exe'), executable = join(root, 'AriaRouteFixture.exe')
const compile = spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`, ['/nologo', '/langversion:5', '/r:System.Core.dll', `/r:${app}`, `/out:${executable}`, resolve('tests/AriaRouteFixture.cs')], { encoding: 'utf8', windowsHide: true, timeout: 30000 })
assert.equal(compile.error, undefined, compile.error?.message)
assert.equal(compile.status, 0, compile.stdout + compile.stderr)
await copyFile(app, join(root, 'Baran Download Manager.exe'))
const run = spawnSync(executable, [join(root, 'files'), appRoot], { encoding: 'utf8', windowsHide: true, timeout: 45000 })
process.stdout.write(run.stdout ?? '')
assert.equal(run.error, undefined, run.error?.message)
assert.equal(run.status, 0, (run.stdout ?? '') + (run.stderr ?? ''))
