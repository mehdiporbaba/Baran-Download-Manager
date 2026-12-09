import assert from 'node:assert/strict'
import {spawnSync} from 'node:child_process'
import {mkdir,copyFile} from 'node:fs/promises'
import {resolve,join} from 'node:path'
const directory=resolve('.tools/native-transport',`${Date.now()}-${process.pid}`)
await mkdir(directory,{recursive:true})
const app=resolve('dist/native/Baran Download Manager.exe'),fixture=join(directory,'NativeTransportFixture.exe')
const build=spawnSync(`${process.env.WINDIR}/Microsoft.NET/Framework64/v4.0.30319/csc.exe`,['/nologo','/r:System.Core.dll',`/r:${app}`,`/out:${fixture}`,resolve('tests/NativeTransportFixture.cs')],{encoding:'utf8'})
assert.equal(build.status,0,build.stdout+build.stderr)
await copyFile(app,join(directory,'Baran Download Manager.exe'))
await copyFile(resolve('dist/native/HtmlAgilityPack.dll'),join(directory,'HtmlAgilityPack.dll'))
const result=spawnSync(fixture,[join(directory,'files')],{encoding:'utf8',timeout:15000,windowsHide:true})
process.stdout.write(result.stdout);assert.equal(result.status,0,result.stderr)
