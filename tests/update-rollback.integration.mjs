import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { mkdir } from 'node:fs/promises'
import { resolve, join } from 'node:path'

assert.equal(process.platform, 'win32', 'Update rollback integration requires Windows file replacement and junction semantics')
const directory = resolve('.tools/update-rollback', `${Date.now()}-${process.pid}`)
await mkdir(directory, { recursive: true })
const fixture = join(directory, 'UpdateRollbackFixture.exe')
const compile = spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`, [
  '/nologo', '/langversion:5', '/r:System.Core.dll', '/r:System.Web.Extensions.dll', `/out:${fixture}`,
  ...['tests/UpdateRollbackFixture.cs', 'native/UpdateRollback.cs', 'native/Json.cs'].map(path => resolve(path))
], { encoding: 'utf8', timeout: 30000, windowsHide: true })
assert.equal(compile.error, undefined, compile.error?.message)
assert.equal(compile.status, 0, compile.stdout + compile.stderr)
const result = spawnSync(fixture, [join(directory, 'files')], { encoding: 'utf8', timeout: 60000, windowsHide: true })
process.stdout.write(result.stdout ?? '')
assert.equal(result.error, undefined, result.error?.message)
assert.equal(result.status, 0, result.stdout + result.stderr)
