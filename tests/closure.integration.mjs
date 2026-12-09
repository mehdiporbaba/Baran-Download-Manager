import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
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
const subject = `CN=Baran Closure Fixture ${randomUUID()}`
const anchor = join(directory, 'SelfSignedFixture.exe')
const windowsPowerShell = join(process.env.WINDIR, 'System32', 'WindowsPowerShell', 'v1.0')
// GitHub's pwsh host can leave a PowerShell 7 module path in child processes.
// Load the Windows certificate provider and PKI module from Windows PowerShell.
const fixtureEnvironment = { ...process.env, BARAN_FIXTURE_CERT_SUBJECT: subject, BARAN_FIXTURE_EXE: executable, BARAN_FIXTURE_ANCHOR: anchor }
for (const name of Object.keys(fixtureEnvironment)) if (/^(PSModulePath|WinPSModulePath)$/i.test(name)) delete fixtureEnvironment[name]
const certificateBootstrap = String.raw`$ErrorActionPreference = 'Stop'
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Security\Microsoft.PowerShell.Security.psd1') -ErrorAction Stop
Import-Module (Join-Path $PSHOME 'Modules\Microsoft.PowerShell.Utility\Microsoft.PowerShell.Utility.psd1') -ErrorAction Stop
Import-Module (Join-Path $PSHOME 'Modules\PKI\PKI.psd1') -ErrorAction Stop -WarningAction SilentlyContinue
if (-not (Get-PSDrive -Name Cert -ErrorAction SilentlyContinue)) { throw 'Windows certificate provider did not initialize' }
`
const powershell = script => spawnSync(join(windowsPowerShell, 'powershell.exe'), ['-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(certificateBootstrap + script, 'utf16le').toString('base64')], { encoding: 'utf8', timeout: 30000, windowsHide: true, env: fixtureEnvironment })
let result
try {
  // CurrentUser/My only: no TrustedRoot entry, exported private key, real app
  // binary or production signer. The unique fixture subject scopes cleanup.
  const certificate = powershell(`
$ErrorActionPreference = 'Stop'
$fixtureCert = $null
try {
  $fixtureCert = New-SelfSignedCertificate -Subject $env:BARAN_FIXTURE_CERT_SUBJECT -CertStoreLocation 'Cert:\\CurrentUser\\My' -Type CodeSigningCert -KeyAlgorithm RSA -KeyLength 2048 -HashAlgorithm SHA256 -KeyExportPolicy NonExportable -Provider 'Microsoft Enhanced RSA and AES Cryptographic Provider' -KeySpec Signature -NotBefore (Get-Date).AddMinutes(-5) -NotAfter (Get-Date).AddDays(1)
  Copy-Item -LiteralPath $env:BARAN_FIXTURE_EXE -Destination $env:BARAN_FIXTURE_ANCHOR
  $signature = Set-AuthenticodeSignature -FilePath $env:BARAN_FIXTURE_ANCHOR -Certificate $fixtureCert -HashAlgorithm SHA256
  if (!$signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ne $fixtureCert.Thumbprint) { throw 'Fixture Authenticode signature was not created' }
  [Console]::WriteLine($fixtureCert.Thumbprint)
} catch {
  if ($fixtureCert) { Remove-Item -LiteralPath ('Cert:\\CurrentUser\\My\\' + $fixtureCert.Thumbprint) -DeleteKey -Force }
  throw
}`)
  assert.equal(certificate.error, undefined, certificate.error?.message)
  assert.equal(certificate.status, 0, certificate.stdout + certificate.stderr)
  const thumbprint = certificate.stdout.trim()
  assert.match(thumbprint, /^[a-fA-F0-9]{40}$/)
  result = spawnSync(executable, [join(directory, 'profile'), thumbprint, anchor], { encoding: 'utf8', timeout: 60000, windowsHide: true })
} finally {
  const cleanup = powershell(`
$ErrorActionPreference = 'Stop'
$created = @(Get-ChildItem 'Cert:\\CurrentUser\\My' | Where-Object { $_.Subject -ceq $env:BARAN_FIXTURE_CERT_SUBJECT })
foreach ($fixtureCert in $created) { Remove-Item -LiteralPath ('Cert:\\CurrentUser\\My\\' + $fixtureCert.Thumbprint) -DeleteKey -Force }
if (@(Get-ChildItem 'Cert:\\CurrentUser\\My' | Where-Object { $_.Subject -ceq $env:BARAN_FIXTURE_CERT_SUBJECT }).Count -ne 0) { throw 'Fixture signing certificate cleanup failed' }
`)
  assert.equal(cleanup.error, undefined, cleanup.error?.message)
  assert.equal(cleanup.status, 0, cleanup.stdout + cleanup.stderr)
}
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
