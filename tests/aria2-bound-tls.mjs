import assert from 'node:assert/strict'
import { spawnSync } from 'node:child_process'
import { randomBytes, X509Certificate } from 'node:crypto'
import { createServer as createHttpServer } from 'node:http'
import { createServer as createHttpsServer } from 'node:https'
import { mkdtemp, readFile, rm } from 'node:fs/promises'
import { isIP } from 'node:net'
import { join, resolve } from 'node:path'

// RFC 5280 section 4.2.1: extensions contain DER values, without an extra
// OCTET STRING. DistributionPointName is a CHOICE, so its outer [0] is explicit.
function der(tag, ...parts) {
  const body = Buffer.concat(parts)
  assert.ok(body.length < 65536, 'Fixture DER value stays bounded')
  const length = body.length < 128 ? [body.length] : body.length < 256 ? [0x81, body.length] : [0x82, body.length >>> 8, body.length & 255]
  return Buffer.concat([Buffer.from([tag, ...length]), body])
}
function delay(ms) { return new Promise(done => setTimeout(done, ms)) }
function ipv4(value) { return String(value).replace(/^::ffff:/, '') }
async function listen(server, ip) {
  await new Promise((done, reject) => {
    server.once('error', reject)
    server.listen(0, ip, () => { server.removeListener('error', reject); done() })
  })
  return server.address().port
}

// All keys are generated in memory by .NET and exported only to fixture-owned
// files. No X509Store, Cert: provider, New-SelfSignedCertificate or trust import.
const certificateScript = String.raw`
$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion.Major -lt 7){throw 'This fixture requires PowerShell 7 and .NET CertificateRequest'}
$issuerKey=$null; $leafKey=$null; $issuer=$null; $leaf=$null; $withKey=$null
try {
  $issuerKey=[Security.Cryptography.RSA]::Create(2048)
  $leafKey=[Security.Cryptography.RSA]::Create(2048)
  $padding=[Security.Cryptography.RSASignaturePadding]::Pkcs1
  $hash=[Security.Cryptography.HashAlgorithmName]::SHA256
  $issuerRequest=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=Baran isolated TLS issuer '+$env:BARAN_TLS_NONCE,$issuerKey,$hash,$padding)
  $issuerRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($true,$false,0,$true))
  $issuerUsage=[Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyCertSign -bor [Security.Cryptography.X509Certificates.X509KeyUsageFlags]::CrlSign
  $issuerRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new($issuerUsage,$true))
  $issuerRequest.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509SubjectKeyIdentifierExtension]::new($issuerRequest.PublicKey,$false))
  $now=[DateTimeOffset]::UtcNow
  $issuer=$issuerRequest.CreateSelfSigned($now.AddMinutes(-5),$now.AddHours(4))
  $request=[Security.Cryptography.X509Certificates.CertificateRequest]::new('CN='+$env:BARAN_TLS_IP,$leafKey,$hash,$padding)
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509BasicConstraintsExtension]::new($false,$false,0,$true))
  $leafUsage=[Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature -bor [Security.Cryptography.X509Certificates.X509KeyUsageFlags]::KeyEncipherment
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509KeyUsageExtension]::new($leafUsage,$true))
  $eku=[Security.Cryptography.OidCollection]::new(); [void]$eku.Add([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.3.1'))
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]::new($eku,$false))
  $san=[Security.Cryptography.X509Certificates.SubjectAlternativeNameBuilder]::new()
  $san.AddIpAddress([Net.IPAddress]::Parse($env:BARAN_TLS_IP)); $san.AddDnsName('baran-route.invalid')
  $request.CertificateExtensions.Add($san.Build())
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509Extension]::new([Security.Cryptography.Oid]::new('1.3.6.1.5.5.7.1.1'),[Convert]::FromBase64String($env:BARAN_TLS_AIA),$false))
  $request.CertificateExtensions.Add([Security.Cryptography.X509Certificates.X509Extension]::new([Security.Cryptography.Oid]::new('2.5.29.31'),[Convert]::FromBase64String($env:BARAN_TLS_CDP),$false))
  $leaf=$request.Create($issuer,$now.AddMinutes(-2),$now.AddHours(1),[Convert]::FromBase64String($env:BARAN_TLS_SERIAL))
  $withKey=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::CopyWithPrivateKey($leaf,$leafKey)
  [IO.File]::WriteAllBytes((Join-Path $env:BARAN_TLS_DIR 'leaf.pfx'),$withKey.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx,$env:BARAN_TLS_PASSWORD))
  [IO.File]::WriteAllBytes((Join-Path $env:BARAN_TLS_DIR 'leaf.cer'),$leaf.RawData)
  [IO.File]::WriteAllBytes((Join-Path $env:BARAN_TLS_DIR 'issuer.cer'),$issuer.RawData)
} finally {
  foreach($item in @($withKey,$leaf,$issuer,$leafKey,$issuerKey)){if($null -ne $item){$item.Dispose()}}
}
`

export async function proveBoundTls({ client, ip, work }) {
  assert.equal(process.platform, 'win32', 'Bound TLS proof exercises the actual Windows Schannel overlay')
  assert.equal(isIP(ip), 4, 'Bound TLS fixture needs the selected IPv4')
  const handshake = await client.rpc('getVersion')
  assert.equal(handshake.baranRouteProtocol, 'BARAN-ARIA2-IPV4-V1')
  assert.equal(handshake.baranRoutePolicyActive, true)
  // aria2 1.37.0 accepts this option at process startup only. Its handler is
  // neither an addUri initial option nor a mutable global RPC option.
  const options = await client.rpc('getGlobalOption')
  assert.equal(options['check-certificate'], 'false', 'The engine must actually start with --check-certificate=false for this regression')
  const folder = await mkdtemp(join(resolve(work), 'bound-tls-'))
  const sockets = new Set(), retrievals = [], retrievalSources = [], tlsSources = [], applicationRequests = []
  let https, issuerBytes, gid, terminal = false
  const http = createHttpServer((request, response) => {
    retrievals.push({ path: request.url, address: ipv4(request.socket.remoteAddress) })
    if (request.url.endsWith('/issuer.cer') && issuerBytes) {
      response.writeHead(200, { 'Content-Type': 'application/pkix-cert', 'Content-Length': issuerBytes.length }); response.end(issuerBytes)
    } else { response.writeHead(404, { 'Content-Length': '0' }); response.end() }
  })
  function track(server, addresses) {
    server.on('connection', socket => {
      addresses.push(ipv4(socket.remoteAddress)); sockets.add(socket)
      socket.on('error', () => {}); socket.on('close', () => sockets.delete(socket))
    })
  }
  track(http, retrievalSources)
  try {
    const retrievalPort = await listen(http, ip), nonce = randomBytes(16).toString('hex')
    const aiaUrl = `http://${ip}:${retrievalPort}/${nonce}/issuer.cer`, cdpUrl = `http://${ip}:${retrievalPort}/${nonce}/issuer.crl`
    const aia = der(0x30, der(0x30, Buffer.from('06082b06010505073002', 'hex'), der(0x86, Buffer.from(aiaUrl, 'ascii'))))
    const cdp = der(0x30, der(0x30, der(0xa0, der(0xa0, der(0x86, Buffer.from(cdpUrl, 'ascii'))))))
    const password = randomBytes(24).toString('hex'), serial = randomBytes(16); serial[0] = (serial[0] & 0x7f) | 1
    const env = Object.fromEntries(Object.entries(process.env).filter(([name]) => !/^(?:PSModulePath|WinPSModulePath|BARAN_TLS_.*)$/i.test(name)))
    Object.assign(env, { BARAN_TLS_DIR: folder, BARAN_TLS_IP: ip, BARAN_TLS_NONCE: nonce, BARAN_TLS_PASSWORD: password, BARAN_TLS_SERIAL: serial.toString('base64'), BARAN_TLS_AIA: aia.toString('base64'), BARAN_TLS_CDP: cdp.toString('base64') })
    const generated = spawnSync('pwsh.exe', ['-NoLogo', '-NoProfile', '-NonInteractive', '-EncodedCommand', Buffer.from(certificateScript, 'utf16le').toString('base64')], { encoding: 'utf8', env, windowsHide: true, timeout: 30000 })
    assert.equal(generated.error, undefined, generated.error?.message)
    assert.equal(generated.status, 0, generated.stdout + generated.stderr)
    const [pfx, leafBytes, issuer] = await Promise.all([readFile(join(folder, 'leaf.pfx')), readFile(join(folder, 'leaf.cer')), readFile(join(folder, 'issuer.cer'))])
    issuerBytes = issuer
    const certificate = new X509Certificate(leafBytes), authority = new X509Certificate(issuer)
    assert.equal(certificate.checkIP(ip), ip, 'TLS leaf name matches the selected IPv4')
    assert.equal(certificate.checkHost('baran-route.invalid'), 'baran-route.invalid', 'TLS leaf also contains the fixture DNS name')
    assert.equal(certificate.verify(authority.publicKey), true, 'Leaf has a real valid issuer signature')
    assert.equal(authority.ca, true)
    assert.notEqual(certificate.subject, certificate.issuer, 'The missing untrusted issuer is distinct from the leaf')
    assert.ok(certificate.infoAccess.includes(aiaUrl), 'AIA URI is encoded as a real certificate extension')
    assert.ok(leafBytes.includes(cdp), 'CRL distribution URI is present in the signed certificate')
    https = createHttpsServer({ pfx, passphrase: password, minVersion: 'TLSv1.2', maxVersion: 'TLSv1.2', handshakeTimeout: 5000 }, (request, response) => {
      applicationRequests.push({ path: request.url, address: ipv4(request.socket.remoteAddress) })
      response.writeHead(200, { 'Content-Length': '16' }); response.end('must-not-publish')
    })
    https.on('tlsClientError', () => {})
    track(https, tlsSources)
    const port = await listen(https, ip), started = Date.now()
    gid = await client.rpc('addUri', [`https://${ip}:${port}/certificate-must-be-rejected`], { out: `untrusted-${nonce}.bin`, 'max-tries': '1', 'connect-timeout': '5', timeout: '5' })
    let status
    while (Date.now() - started < 15000) {
      status = await client.rpc('tellStatus', gid)
      if (['error', 'complete', 'removed'].includes(status.status)) { terminal = true; break }
      await delay(100)
    }
    assert.equal(status?.status, 'error', 'An untrusted certificate must be rejected even when check-certificate=false')
    assert.equal(String(status.errorCode), '1', `Expected the native TLS handshake error: ${status.errorMessage}`)
    assert.match(status.errorMessage, /Baran: cached TLS chain, revocation or server-name verification failed/, 'Failure must reach the overlay certificate validator')
    await delay(500)
    assert.ok(tlsSources.length > 0, 'The engine really connects to the TLS fixture')
    assert.ok(tlsSources.every(address => address === ip), 'Every raw TLS socket originates on the selected IPv4')
    assert.equal(applicationRequests.length, 0, 'Rejected TLS must not send an application HTTP request')
    assert.equal(retrievals.length, 0, 'Certificate validation must not retrieve AIA or CDP URLs')
    assert.equal(retrievalSources.length, 0, 'Certificate validation must not even open a retrieval socket')
    await client.rpc('removeDownloadResult', gid); gid = undefined
    return { passed: true, fixture: 'bound-windows-tls-no-certificate-fetch', sourceIPv4: ip, tlsConnections: tlsSources.length, untrustedIssuerRejected: true, insecureOptionIgnored: true, applicationRequests: applicationRequests.length, aiaCdpRequests: retrievals.length, aiaCdpConnections: retrievalSources.length, certificateStoresChanged: false, elapsedMs: Date.now() - started }
  } finally {
    if (gid && !terminal) { try { await client.rpc('forceRemove', gid) } catch {} }
    for (const socket of sockets) socket.destroy()
    for (const server of [https, http]) if (server?.listening) await new Promise(done => server.close(done))
    await rm(folder, { recursive: true, force: true })
  }
}
