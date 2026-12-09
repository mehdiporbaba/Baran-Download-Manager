param(
  [Parameter(Mandatory=$true)][string]$CandidateDirectory,
  [Parameter(Mandatory=$true)][string]$ExpectedManifestSha256,
  [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$repository=Split-Path -Parent $PSScriptRoot
function Hash([string]$path) { return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Ordinary([string]$path) {
  $full=[IO.Path]::GetFullPath($path)
  if($full.StartsWith('\\')) {throw 'Transport packaging requires ordinary local files'}
  $current=$full
  while($current) {
    if(([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {throw 'Reparse points are not valid transport package inputs'}
    $current=[IO.Path]::GetDirectoryName($current)
  }
  return $full
}
if($ExpectedManifestSha256 -cnotmatch '^[a-f0-9]{64}$') {throw 'Pass the successful route workflow manifest digest'}
$candidate=Ordinary $CandidateDirectory
$bundle=Join-Path $candidate 'aria2-baran'
$manifestFile=Ordinary (Join-Path $bundle 'manifest.json')
$executable=Ordinary (Join-Path $bundle 'aria2c.exe')
$sourceArchive=Ordinary (Join-Path $candidate 'aria2-baran-source.tar.xz')
if((Get-Item -LiteralPath $manifestFile).Length -gt 16384 -or (Hash $manifestFile) -cne $ExpectedManifestSha256) {throw 'Route candidate manifest differs from the successful workflow output'}
$manifest=Get-Content -LiteralPath $manifestFile -Raw -Encoding UTF8 | ConvertFrom-Json
$source=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'aria2/source.json') -Raw -Encoding UTF8 | ConvertFrom-Json
$patch=Join-Path $PSScriptRoot 'aria2/0001-baran-bound-routes.patch'
$patchHash=Hash $patch
if($source.upstreamCommit -cne '02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a' -or $source.protocol -cne 'BARAN-ARIA2-IPV4-V1' -or $patchHash -cne $source.patches[0].sha256) {throw 'The source transport pins are inconsistent'}
$capabilities=@('ipv4-peer-tcp-multiroute','ipv4-bound-dns','ipv4-primary-udp-listen','no-ipv6-fallback','loopback-rpc')
if($manifest.format -cne 'baran-aria2-route' -or $manifest.schema -ne 1 -or $manifest.protocol -cne $source.protocol -or $manifest.upstreamVersion -cne '1.37.0' -or $manifest.upstreamCommit -cne $source.upstreamCommit -or $manifest.patchSha256 -cne $patchHash -or $manifest.fileName -cne 'aria2c.exe' -or $manifest.sha256 -cnotmatch '^[a-f0-9]{64}$' -or @(Compare-Object @($manifest.capabilities | Sort-Object) @($capabilities | Sort-Object)).Count) {throw 'Unexpected transport source, protocol or capabilities'}
$length=(Get-Item -LiteralPath $executable).Length
if($length -lt 1 -or $length -gt 12MB -or $length -ne $manifest.size -or (Hash $executable) -cne $manifest.sha256) {throw 'Transport binary does not match the reviewed manifest'}
$provenanceFile=Ordinary (Join-Path $bundle 'build-provenance.json')
$proofFile=Ordinary (Join-Path $bundle 'socket-proof.json')
$provenance=Get-Content -LiteralPath $provenanceFile -Raw -Encoding UTF8 | ConvertFrom-Json
$proof=Get-Content -LiteralPath $proofFile -Raw -Encoding UTF8 | ConvertFrom-Json
$head=(& git -C $repository rev-parse HEAD | Out-String).Trim()
if($LASTEXITCODE -ne 0 -or $provenance.repositoryCommit -cne $head -or $provenance.upstreamCommit -cne $source.upstreamCommit -or $provenance.patchSha256 -cne $patchHash -or $provenance.manifestSha256 -cne $ExpectedManifestSha256 -or $provenance.buildScriptSha256 -cne (Hash (Join-Path $PSScriptRoot 'aria2-build.ps1')) -or $provenance.sourceArchiveSha256 -cne (Hash $sourceArchive)) {throw 'Transport provenance is not from this validated source and build recipe'}
if($proof.schema -ne 1 -or $proof.passed -ne $true -or $proof.protocol -cne $source.protocol -or $proof.binarySha256 -cne $manifest.sha256 -or $proof.fixture -cne 'aria2-route-windows-sockets' -or $proof.listenerAddressesVerified -ne $true -or $proof.nxDomainRejected -ne $true -or $proof.socketInspection.socketInspection -ne $true -or $proof.socketInspection.rpcIsolation -ne $true -or $proof.socketInspection.failClosed -ne $true -or $proof.invalidPoliciesRejected -lt 6 -or $proof.tcpPeerConnections -lt 1 -or $proof.udpAnnounces -lt 1 -or $proof.dhtPackets -lt 1) {throw 'The required real Windows socket gate has not accepted this binary'}
if($proof.tls.passed -ne $true -or $proof.tls.fixture -cne 'bound-windows-tls-no-certificate-fetch' -or $proof.tls.sourceIPv4 -cne $proof.sourceIPv4 -or $proof.tls.tlsConnections -lt 1 -or $proof.tls.untrustedIssuerRejected -ne $true -or $proof.tls.insecureOptionIgnored -ne $true -or $proof.tls.applicationRequests -ne 0 -or $proof.tls.aiaCdpRequests -ne 0 -or $proof.tls.aiaCdpConnections -ne 0 -or $proof.tls.certificateStoresChanged -ne $false) {throw 'The bound Windows TLS certificate gate has not accepted this binary'}
foreach($name in @('source.json','0001-baran-bound-routes.patch','route-config-test.cc','route-socket-probe.cc')) {
  $candidateSource=Ordinary (Join-Path $bundle $name)
  if((Hash $candidateSource) -cne (Hash (Join-Path $PSScriptRoot ('aria2/'+$name)))) {throw ('Packaged corresponding source differs from this commit: '+$name)}
}
if((Get-Item -LiteralPath $sourceArchive).Length -gt 20MB) {throw 'Corresponding transport source archive exceeds its package bound'}
$destinationRoot=Ordinary $Destination
$runtime=Join-Path $destinationRoot 'bin/aria2-baran'
$notices=Join-Path $destinationRoot 'licenses/aria2-baran'
New-Item -ItemType Directory -Force -Path $runtime,$notices | Out-Null
Copy-Item -LiteralPath $manifestFile,$executable -Destination $runtime
foreach($name in @('source.json','0001-baran-bound-routes.patch','route-config-test.cc','route-socket-probe.cc','build-provenance.json','socket-proof.json','msys2-packages.txt','dependency-versions.txt','build-flags.txt','version.txt')) {
  $inputFile=Ordinary (Join-Path $bundle $name)
  Copy-Item -LiteralPath $inputFile -Destination $notices
}
Copy-Item -LiteralPath (Ordinary (Join-Path $bundle 'licenses')) -Destination (Join-Path $notices 'dependencies') -Recurse
Copy-Item -LiteralPath $sourceArchive,(Join-Path $PSScriptRoot 'aria2-build.ps1') -Destination $notices
$generated=Join-Path $repository '.tools/native-deps/AriaRouteBuildPin.cs'
$code='namespace Baran { internal static class AriaRouteBuildPin { public const string ManifestSha256="'+$ExpectedManifestSha256+'"; public const string SourceCommit="'+$source.upstreamCommit+'"; public const string PatchSha256="'+$patchHash+'"; } }'
[IO.File]::WriteAllText($generated,$code+"`n",[Text.UTF8Encoding]::new($false))
[pscustomobject]@{PinSource=$generated;ManifestSha256=$ExpectedManifestSha256;SourceCommit=$source.upstreamCommit;PatchSha256=$patchHash;BinaryBytes=$length}
