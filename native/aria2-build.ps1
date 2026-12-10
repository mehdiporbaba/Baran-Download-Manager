#requires -Version 7.0
param(
  [string]$MsysRoot = $env:MSYS2_LOCATION,
  [string]$OutputDirectory = '',
  [ValidateRange(1,16)][int]$Jobs = 4,
  [string]$ExpectedPackageInventory = '',
  [switch]$ValidateCached
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows) { throw 'The route transport build requires Windows and MSYS2 UCRT64.' }
$repoRoot = Split-Path $PSScriptRoot -Parent
$overlayRoot = Join-Path $PSScriptRoot 'aria2'
$sourceManifest = Join-Path $overlayRoot 'source.json'
$source = Get-Content -LiteralPath $sourceManifest -Raw | ConvertFrom-Json
if ($source.version -ne '1.37.0' -or $source.upstreamCommit -cne '02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a' -or $source.protocol -cne 'BARAN-ARIA2-IPV4-V1') { throw 'Unexpected aria2 source/protocol pin.' }
if (@($source.patches).Count -ne 1 -or $source.patches[0].file -cne '0001-baran-bound-routes.patch') { throw 'Expected the reviewed route overlay only.' }
$patchPath = Join-Path $overlayRoot $source.patches[0].file
$patchHash = (Get-FileHash -LiteralPath $patchPath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($patchHash -cne $source.patches[0].sha256) { throw 'The aria2 route patch does not match its source manifest.' }
if ([string]::IsNullOrWhiteSpace($MsysRoot)) { throw 'Pass -MsysRoot or set MSYS2_LOCATION to a prepared UCRT64 installation.' }
$bash = Join-Path $MsysRoot 'usr/bin/bash.exe'
$cygpath = Join-Path $MsysRoot 'usr/bin/cygpath.exe'
if (-not (Test-Path -LiteralPath $bash) -or -not (Test-Path -LiteralPath $cygpath)) { throw 'The configured MSYS2 tools are missing.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repoRoot 'dist/aria2-transport' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
if ((Test-Path -LiteralPath $OutputDirectory) -and -not $ValidateCached) { throw 'Use an empty output path; a previous candidate must not be overwritten.' }
$work = Join-Path $repoRoot ('.tools/aria2-build-' + [Guid]::NewGuid().ToString('N').Substring(0,12))
$bundle = Join-Path $OutputDirectory 'aria2-baran'
New-Item -ItemType Directory -Force -Path $work,$bundle | Out-Null
function PosixPath([string]$path) {
  $value = & $cygpath -u ([IO.Path]::GetFullPath($path))
  if ($LASTEXITCODE -ne 0) { throw 'Could not convert a build path for MSYS2.' }
  return ($value | Out-String).Trim()
}
function Sha256([string]$path) { return (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant() }
$testPrograms = @(
  [ordered]@{ source='route-config-test.cc'; sourceSha256=(Sha256 (Join-Path $overlayRoot 'route-config-test.cc')); executable='baran-route-config-test.exe' },
  [ordered]@{ source='route-socket-probe.cc'; sourceSha256=(Sha256 (Join-Path $overlayRoot 'route-socket-probe.cc')); executable='baran-route-socket-probe.exe' }
)
$cachedProvenance = $null
if ($ValidateCached) {
  $cachedProvenance = Get-Content (Join-Path $bundle 'build-provenance.json') -Raw | ConvertFrom-Json
  $cachedManifest = Get-Content (Join-Path $bundle 'manifest.json') -Raw | ConvertFrom-Json
  if ($cachedProvenance.upstreamCommit -cne $source.upstreamCommit -or $cachedProvenance.patchSha256 -cne $patchHash -or $cachedProvenance.buildScriptSha256 -cne (Sha256 $PSCommandPath)) { throw 'Cached build does not match the reviewed source and build recipe.' }
  if ($cachedProvenance.manifestSha256 -cne (Sha256 (Join-Path $bundle 'manifest.json')) -or $cachedManifest.sha256 -cne (Sha256 (Join-Path $bundle 'aria2c.exe'))) { throw 'Cached manifest or executable failed its integrity check.' }
  if ($cachedProvenance.sourceArchiveSha256 -cne (Sha256 (Join-Path $OutputDirectory 'aria2-baran-source.tar.xz'))) { throw 'Cached corresponding-source archive failed its integrity check.' }
  if (-not $ExpectedPackageInventory -or $cachedProvenance.packageInventorySha256 -cne (Sha256 $ExpectedPackageInventory)) { throw 'Cached build requires an exact match of the current package inventory.' }
  foreach ($program in $testPrograms) {
    $record = @($cachedProvenance.testPrograms | Where-Object { $_.source -ceq $program.source })
    if ($record.Count -ne 1 -or $record[0].sourceSha256 -cne $program.sourceSha256 -or $record[0].executable -cne $program.executable -or $record[0].executableSha256 -cne (Sha256 (Join-Path $bundle $program.executable))) { throw 'Cached transport test does not match the reviewed source and executable.' }
  }
}
$script = @'
set -euo pipefail
test "$MSYSTEM" = UCRT64
export LC_ALL=C TZ=UTC
export PKG_CONFIG_LIBDIR=/ucrt64/lib/pkgconfig:/ucrt64/share/pkgconfig
unset PKG_CONFIG_PATH
cd "$BARAN_ARIA_WORK"
pacman -Q | LC_ALL=C sort > "$BARAN_ARIA_BUNDLE/msys2-packages.txt"
if test -n "${BARAN_ARIA_PACKAGE_LOCK:-}"; then
  diff -u "$BARAN_ARIA_PACKAGE_LOCK" "$BARAN_ARIA_BUNDLE/msys2-packages.txt"
fi
for tool in git autoreconf autopoint automake make g++ pkg-config objdump strip; do command -v "$tool"; done
test "$(g++ -dumpmachine)" = x86_64-w64-mingw32
g++ --version > "$BARAN_ARIA_BUNDLE/compiler.txt"
ld --version >> "$BARAN_ARIA_BUNDLE/compiler.txt"
pkg-config --modversion libcares expat zlib gmp > "$BARAN_ARIA_BUNDLE/dependency-versions.txt"

git init source
git -C source remote add origin https://github.com/aria2/aria2.git
git -C source -c protocol.version=2 fetch --depth 1 origin "$BARAN_ARIA_COMMIT"
git -C source -c core.autocrlf=false checkout --detach FETCH_HEAD
test "$(git -C source rev-parse HEAD)" = "$BARAN_ARIA_COMMIT"
git -C source apply --check "$BARAN_ARIA_PATCH"
git -C source apply "$BARAN_ARIA_PATCH"
export SOURCE_DATE_EPOCH="$(git -C source show -s --format=%ct HEAD)"
printf '%s\n' "$SOURCE_DATE_EPOCH" > "$BARAN_ARIA_BUNDLE/source-date-epoch.txt"
cd source

# The reviewed MSYS2 recipe uses REQUIRE_VERSION to permit current gettext
# tooling. Exactly one known upstream line is transformed; no fuzzy patching.
test "$(grep -Fxc 'AM_GNU_GETTEXT_VERSION([0.18])' configure.ac)" = 1
sed -i 's/^AM_GNU_GETTEXT_VERSION(\[0\.18\])$/AM_GNU_GETTEXT_REQUIRE_VERSION([0.18])/' configure.ac
test "$(grep -Fxc 'AM_GNU_GETTEXT_REQUIRE_VERSION([0.18])' configure.ac)" = 1
sha256sum configure.ac > "$BARAN_ARIA_BUNDLE/configure-source.sha256"
autoreconf -fiv 2>&1 | tee "$BARAN_ARIA_BUNDLE/autoreconf.log"
cd ..
mkdir build
cd build
export ARIA2_STATIC=yes
export CFLAGS="-O2 -g0 -DNDEBUG -ffile-prefix-map=$BARAN_ARIA_WORK=/baran-aria2"
# Current GCC/libc++ no longer supplies <iterator> transitively. The explicit
# standard header matches the upstream/MSYS2 compatibility fix without
# modifying any transport source outside the hashed overlay.
export CXXFLAGS="$CFLAGS -include iterator"
# MSYS2 gmp.h defaults to DLL imports; its GMP_STATICLIB override selects
# static declarations (also advertised by gmp.pc in Cflags.private).
export CPPFLAGS='-DCARES_STATICLIB -DXML_STATIC -DGMP_STATICLIB -D_WIN32_WINNT=0x0601'
export LDFLAGS='-static -static-libgcc -static-libstdc++ -Wl,--no-insert-timestamp'
export LIBS='-liphlpapi -lws2_32'
# Exercise the installed header and archive before the full engine build.
# A configure symbol-only link check does not include gmp.h and can miss
# DLL import declarations that later fail when linking a2gmp.o.
cat > gmp-static-check.cc <<'BARAN_GMP_CHECK'
#include <gmp.h>
#if __GMP_LIBGMP_DLL
#error Static GMP declarations are required for the bundled transport
#endif
int main() {
  gmp_randstate_t random;
  mpz_t value;
  gmp_randinit_default(random);
  mpz_init(value);
  mpz_clear(value);
  gmp_randclear(random);
  return 0;
}
BARAN_GMP_CHECK
g++ $CXXFLAGS $CPPFLAGS gmp-static-check.cc $LDFLAGS -lgmp -o gmp-static-check.exe \
  2>&1 | tee "$BARAN_ARIA_BUNDLE/gmp-static-link.log"
./gmp-static-check.exe
printf '%s\n' 'PASS static GMP header/link/runtime check' | tee -a "$BARAN_ARIA_BUNDLE/gmp-static-link.log"
configure_args=(
  --build=x86_64-w64-mingw32 --host=x86_64-w64-mingw32
  --enable-static --disable-shared --disable-libaria2 --disable-nls
  --enable-bittorrent --enable-metalink --enable-websocket
  --without-openssl --without-gnutls --without-appletls --with-wintls
  --with-libcares --with-libexpat --without-libxml2 --with-libz --with-libgmp
  --without-libnettle --without-libgcrypt --without-sqlite3 --without-libssh2
  --without-libuv --without-tcmalloc --without-jemalloc
)
printf '%s\n' "ARIA2_STATIC=$ARIA2_STATIC" "CFLAGS=$CFLAGS" "CXXFLAGS=$CXXFLAGS" "CPPFLAGS=$CPPFLAGS" "LDFLAGS=$LDFLAGS" "LIBS=$LIBS" "${configure_args[@]}" > "$BARAN_ARIA_BUNDLE/build-flags.txt"
../source/configure "${configure_args[@]}" 2>&1 | tee "$BARAN_ARIA_BUNDLE/configure.log"
for feature in HAVE_LIBCARES HAVE_LIBEXPAT SECURITY_WIN32 ENABLE_SSL HAVE_LIBGMP ENABLE_BITTORRENT ENABLE_ASYNC_DNS; do
  grep -Eq "^#define $feature 1$" config.h || { echo "Missing required feature: $feature"; exit 1; }
done
grep -Eq '^WinTLS:[[:space:]]+yes([[:space:]]|$)' "$BARAN_ARIA_BUNDLE/configure.log" || { echo 'Windows TLS backend was not configured'; exit 1; }
# Both fixtures compile against the applied production source. The standalone
# define changes only the exception dependency; config.h and the c-ares static
# build flags remain the same as the engine. These executables are test-only.
g++ -std=c++11 $CXXFLAGS -I../source/src "$BARAN_ARIA_CONFIG_TEST" $LDFLAGS \
  -o "$BARAN_ARIA_BUNDLE/baran-route-config-test.exe" 2>&1 | tee "$BARAN_ARIA_BUNDLE/parser-build.log"
g++ -std=c++11 $CXXFLAGS $CPPFLAGS -DHAVE_LIBCARES=1 -DBARAN_ROUTE_STANDALONE \
  -include config.h -I. -I../source/src "$BARAN_ARIA_SOCKET_TEST" ../source/src/BaranRoute.cc \
  $LDFLAGS $(pkg-config --static --cflags --libs libcares) -liphlpapi -lws2_32 \
  -o "$BARAN_ARIA_BUNDLE/baran-route-socket-probe.exe" 2>&1 | tee "$BARAN_ARIA_BUNDLE/socket-probe-build.log"
make -j"$BARAN_ARIA_JOBS" 2>&1 | tee "$BARAN_ARIA_BUNDLE/build.log"
test -f src/aria2c.exe
cp src/aria2c.exe "$BARAN_ARIA_BUNDLE/aria2c.exe"
strip --strip-unneeded "$BARAN_ARIA_BUNDLE/aria2c.exe"
objdump -p "$BARAN_ARIA_BUNDLE/aria2c.exe" > "$BARAN_ARIA_BUNDLE/pe-imports.txt"
objdump -f "$BARAN_ARIA_BUNDLE/aria2c.exe" > "$BARAN_ARIA_BUNDLE/pe-machine.txt"
mkdir -p "$BARAN_ARIA_BUNDLE/licenses/aria2"
cp ../source/COPYING ../source/AUTHORS ../source/LICENSE.OpenSSL "$BARAN_ARIA_BUNDLE/licenses/aria2/"
for package in $(pacman -Qq | grep -E '^mingw-w64-ucrt-x86_64-(c-ares|expat|zlib|gmp|gcc|gcc-libs|libwinpthread|winpthreads)(-git)?$'); do
  while IFS= read -r license; do
    test -f "$license" || continue
    dest="$BARAN_ARIA_BUNDLE/licenses/$package/${license#/ucrt64/}"
    mkdir -p "$(dirname "$dest")"
    cp "$license" "$dest"
  done < <(pacman -Ql "$package" | awk '$2 ~ /\/share\/licenses\// { print $2 }')
done
cp config.h "$BARAN_ARIA_BUNDLE/config.h"
cd ../source
git add -N -- src/BaranRoute.cc src/BaranRoute.h src/BaranRouteConfig.h
git diff --binary HEAD > "$BARAN_ARIA_BUNDLE/applied-source.diff"
# The candidate source artifact contains the complete patched source tree,
# including generated autotools inputs, with deterministic archive metadata.
tar --sort=name --mtime="@$SOURCE_DATE_EPOCH" --owner=0 --group=0 --numeric-owner --exclude=.git --exclude=autom4te.cache -cJf "$BARAN_ARIA_OUTPUT/aria2-baran-source.tar.xz" .
'@
if ($ValidateCached) {
  $script = @'
set -euo pipefail
test "$MSYSTEM" = UCRT64
export LC_ALL=C TZ=UTC
pacman -Q | LC_ALL=C sort > "$BARAN_ARIA_WORK/current-packages.txt"
diff -u "$BARAN_ARIA_PACKAGE_LOCK" "$BARAN_ARIA_WORK/current-packages.txt"
objdump -p "$BARAN_ARIA_BUNDLE/aria2c.exe" > "$BARAN_ARIA_BUNDLE/pe-imports.txt"
objdump -f "$BARAN_ARIA_BUNDLE/aria2c.exe" > "$BARAN_ARIA_BUNDLE/pe-machine.txt"
'@
}
$shellPath = Join-Path $work 'build.sh'
[IO.File]::WriteAllText($shellPath, $script.Replace("`r`n","`n") + "`n", [Text.UTF8Encoding]::new($false))
$environment = @{
  MSYSTEM='UCRT64'; CHERE_INVOKING='1'; MSYS2_PATH_TYPE='minimal';
  BARAN_ARIA_WORK=(PosixPath $work); BARAN_ARIA_BUNDLE=(PosixPath $bundle);
  BARAN_ARIA_OUTPUT=(PosixPath $OutputDirectory); BARAN_ARIA_PATCH=(PosixPath $patchPath);
  BARAN_ARIA_CONFIG_TEST=(PosixPath (Join-Path $overlayRoot 'route-config-test.cc'));
  BARAN_ARIA_SOCKET_TEST=(PosixPath (Join-Path $overlayRoot 'route-socket-probe.cc'));
  BARAN_ARIA_COMMIT=$source.upstreamCommit; BARAN_ARIA_JOBS=[string]$Jobs;
  BARAN_ARIA_PACKAGE_LOCK=$(if ($ExpectedPackageInventory) { PosixPath $ExpectedPackageInventory } else { '' })
}
$previous = @{}
foreach ($key in $environment.Keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key,'Process'); [Environment]::SetEnvironmentVariable($key,$environment[$key],'Process') }
try {
  & $bash --login (PosixPath $shellPath)
  if ($LASTEXITCODE -ne 0) { throw "Pinned aria2 build failed with exit $LASTEXITCODE. Inspect $bundle." }
} finally {
  foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key,$previous[$key],'Process') }
}
$parserOutput = (& (Join-Path $bundle 'baran-route-config-test.exe') | Out-String)
if ($LASTEXITCODE -ne 0 -or $parserOutput -notmatch 'Baran route parser: [1-9][0-9]* checks passed') { throw 'The compiled route-policy parser fixture failed.' }
[IO.File]::WriteAllText((Join-Path $bundle 'parser-test.log'),$parserOutput,[Text.UTF8Encoding]::new($false))
Write-Host $parserOutput.Trim()
foreach ($program in $testPrograms) { $program['executableSha256'] = Sha256 (Join-Path $bundle $program.executable) }
$executable = Join-Path $bundle 'aria2c.exe'
if ((Get-Item -LiteralPath $executable).Length -gt 12MB) { throw 'Candidate transport exceeds the 12 MiB binary budget.' }
$imports = @(Select-String -Path (Join-Path $bundle 'pe-imports.txt') -Pattern 'DLL Name:\s*(\S+)' | ForEach-Object { $_.Matches[0].Groups[1].Value.ToLowerInvariant() } | Sort-Object -Unique)
if (-not $imports.Count) { throw 'No PE imports found; the expected Windows executable was not produced.' }
$systemImports = '^(?:advapi32|bcrypt|crypt32|cryptbase|dnsapi|gdi32|iphlpapi|kernel32|kernelbase|msvcrt|ncrypt|normaliz|ntdll|nsi|ole32|oleaut32|rpcrt4|secur32|shell32|shlwapi|sspicli|ucrtbase|user32|userenv|version|winmm|ws2_32|wsock32|api-ms-win-[a-z0-9-]+|ext-ms-win-[a-z0-9-]+)\.dll$'
foreach ($library in $imports) { if ($library -notmatch $systemImports) { throw "Unexpected runtime DLL dependency: $library" } }
if ((Get-Content (Join-Path $bundle 'pe-machine.txt') -Raw) -notmatch 'pei-x86-64') { throw 'Expected a Windows x64 PE executable.' }
$versionText = (& $executable --version | Out-String)
if ($LASTEXITCODE -ne 0 -or $versionText -notmatch 'aria2 version 1\.37\.0' -or $versionText -notmatch 'Baran route protocol: BARAN-ARIA2-IPV4-V1') { throw 'The candidate version/protocol marker is missing.' }
[IO.File]::WriteAllText((Join-Path $bundle 'version.txt'),$versionText,[Text.UTF8Encoding]::new($false))

# Verify the protocol through the real loopback RPC server, with no route
# configuration and no downloads. Runtime activation is a separate pinned gate.
$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
$listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
$secret = [Guid]::NewGuid().ToString('N')
$start = [Diagnostics.ProcessStartInfo]::new($executable)
$start.UseShellExecute=$false; $start.CreateNoWindow=$true
$start.Environment.Remove('BARAN_ARIA2_ROUTES_FILE') | Out-Null
foreach ($arg in @('--no-conf','--enable-rpc=true','--rpc-listen-all=false',"--rpc-listen-port=$port","--rpc-secret=$secret",'--enable-dht=false','--enable-dht6=false','--bt-enable-lpd=false','--disable-ipv6=true','--console-log-level=error')) { $start.ArgumentList.Add($arg) }
$engine = [Diagnostics.Process]::Start($start)
$rpc = $null
try {
  for ($attempt=0; $attempt -lt 50; $attempt++) {
    if ($engine.HasExited) { throw 'Candidate RPC process exited before its handshake.' }
    try {
      $body = @{jsonrpc='2.0';id='build-proof';method='aria2.getVersion';params=@("token:$secret")} | ConvertTo-Json -Compress
      $reply = Invoke-RestMethod -Uri "http://127.0.0.1:$port/jsonrpc" -Method Post -Body $body -ContentType 'application/json' -TimeoutSec 2 -NoProxy
      if ($reply.PSObject.Properties['error']) { throw 'Candidate RPC getVersion returned an error.' }
      $rpc=$reply.result; break
    } catch { Start-Sleep -Milliseconds 100 }
  }
  if (-not $rpc -or $rpc.baranRouteProtocol -cne $source.protocol -or $rpc.baranRoutePolicyActive -ne $false -or $rpc.baranRouteCount -ne 0) { throw 'Candidate RPC route protocol/idle policy handshake failed.' }
  foreach ($feature in @('Async DNS','BitTorrent','HTTPS')) { if ($rpc.enabledFeatures -notcontains $feature) { throw "Candidate RPC lacks required feature: $feature" } }
} finally {
  if (-not $engine.HasExited) { $engine.Kill($true); $engine.WaitForExit() }
  $engine.Dispose()
}
$manifest = [ordered]@{
  format='baran-aria2-route'; schema=1; protocol=$source.protocol; upstreamVersion=$source.version;
  upstreamCommit=$source.upstreamCommit; patchSha256=$patchHash; fileName='aria2c.exe';
  size=(Get-Item -LiteralPath $executable).Length; sha256=(Sha256 $executable);
  capabilities=@('ipv4-peer-tcp-multiroute','ipv4-bound-dns','ipv4-primary-udp-listen','no-ipv6-fallback','loopback-rpc')
}
$manifestPath = Join-Path $bundle 'manifest.json'
[IO.File]::WriteAllText($manifestPath,($manifest | ConvertTo-Json -Depth 8 -Compress)+"`n",[Text.UTF8Encoding]::new($false))
$manifestHash = Sha256 $manifestPath
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'manifest.sha256'),$manifestHash+"`n",[Text.UTF8Encoding]::new($false))
Copy-Item -LiteralPath $sourceManifest,$patchPath,(Join-Path $overlayRoot 'route-config-test.cc'),(Join-Path $overlayRoot 'route-socket-probe.cc') -Destination $bundle
$gitRevision = (& git -C $repoRoot rev-parse HEAD | Out-String).Trim()
$provenance = [ordered]@{
  schema=1; candidateOnly=$true; repositoryCommit=$gitRevision; upstreamRepository='https://github.com/aria2/aria2'; upstreamCommit=$source.upstreamCommit;
  originalBuildRepositoryCommit=$(if ($cachedProvenance) { $cachedProvenance.originalBuildRepositoryCommit } else { $gitRevision }); cachedReuse=[bool]$ValidateCached;
  patchSha256=$patchHash; buildScriptSha256=(Sha256 $PSCommandPath); manifestSha256=$manifestHash;
  sourceArchiveSha256=(Sha256 (Join-Path $OutputDirectory 'aria2-baran-source.tar.xz'));
  testPrograms=$testPrograms; parserProof=$parserOutput.Trim();
  packageInventorySha256=(Sha256 (Join-Path $bundle 'msys2-packages.txt')); packageInventoryEnforced=[bool]$ExpectedPackageInventory;
  staticLinking=$true; tlsProvider='Windows SChannel'; architecture='x86_64'; dllImports=$imports;
  configureCompatibility='AM_GNU_GETTEXT_VERSION([0.18]) -> AM_GNU_GETTEXT_REQUIRE_VERSION([0.18]); explicit iterator header';
  rpcProof=$rpc; buildFlags=(Get-Content (Join-Path $bundle 'build-flags.txt'));
  reproducibility='Source/patch pins, source date epoch, fixed PE timestamp and exact package inventory recorded; use -ExpectedPackageInventory for a matching toolchain. Byte-identical rebuild is a separate gate.'
}
[IO.File]::WriteAllText((Join-Path $bundle 'build-provenance.json'),($provenance | ConvertTo-Json -Depth 12)+"`n",[Text.UTF8Encoding]::new($false))
Write-Host "Built candidate aria2 transport: $executable"
Write-Host "Manifest SHA256 for explicit reviewed pin activation: $manifestHash"
Write-Host 'PASS static x64 dependency/size checks and real loopback RPC protocol handshake. Route/socket acceptance remains a separate gate.'
