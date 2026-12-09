# Building the route-bound aria2 candidate

The optional transport is built from aria2 1.37.0, dereferenced release commit `02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a`, plus the exact SHA-256-pinned patch listed in `native/aria2/source.json`. It implements the `BARAN-ARIA2-IPV4-V1` contract. The normal runtime keeps its stock engine unless a validated route policy selects the separately verified candidate.

## Build and artifact contract

`.github/workflows/aria2-transport.yml` is a reusable `workflow_call` invoked by the native build, with a manual dispatch entry point for diagnosis. It has no separate PR or push trigger, so the native pipeline compiles the transport once. It uses Windows with MSYS2 UCRT64, pins the action implementations to full commit IDs, and invokes:

```powershell
./native/aria2-build.ps1 -MsysRoot $env:MSYS2_LOCATION -Jobs 4
```

The compiler uses static c-ares, Expat, zlib, GMP and C++ runtime libraries. TLS uses aria2's native Windows SChannel provider and the Windows certificate store. This avoids shipping a separate OpenSSL runtime. SQLite browser-cookie import, SFTP and shared libaria2 are disabled in this torrent transport build. The native app's other download engines are unchanged.

The script verifies the exact upstream Git commit and patch hash before applying the patch. It performs one explicit autotools compatibility change from `AM_GNU_GETTEXT_VERSION` to `AM_GNU_GETTEXT_REQUIRE_VERSION`; the build flags explicitly include the standard iterator header required by newer compilers. Both changes are recorded with the source/build recipe. `_WIN32_WINNT=0x0601` permits the Windows interface identity APIs used by the overlay.

Outputs under `dist/aria2-transport/` are:

- `aria2-baran/aria2c.exe`: stripped Windows x64 executable, capped at 12 MiB.
- `aria2-baran/manifest.json`: schema 1, exact protocol/version/source/patch pins, binary size and SHA-256, and the five route capabilities agreed with the native runtime.
- `manifest.sha256`: lowercase SHA-256 of the exact manifest bytes for compile-time runtime pin generation.
- `aria2-baran/build-provenance.json`: source/build-script hashes, original compilation and current validation repository commits, exact package inventory hash, flags, DLL imports and the actual RPC handshake result.
- `aria2-baran/baran-route-config-test.exe` and `baran-route-socket-probe.exe`: test-only programs compiled against the same applied production parser/backend. Their source and binary hashes are recorded in provenance. The parser runs on every fresh or cached build; the socket probe runs inside the selected-route regression. They are excluded from the installed runtime.
- Compiler/package inventories, version output, configuration/build logs, license notices and the applied source diff.
- `aria2-baran-source.tar.xz`: the complete patched upstream source tree, including generated autotools inputs. Dependency versions and notices are recorded separately.

The script rejects unexpected non-system DLL imports, wrong architecture, a missing version marker, missing required features or an inconsistent real loopback RPC handshake. This keeps the candidate executable independent of a developer's MSYS2 DLL directory.

## Cache and reproducibility

The exact cache key includes the source manifest, overlay, test program sources, build script and installed MSYS2 package inventory. There is no broad restore key. Cached engine and test binaries are rechecked against their manifest/provenance, script/source hashes, source archive and current package inventory before execution. Parser, PE imports, version and RPC checks run again. Every route regression runs again even when compilation is cached.

For a fresh build with an already recorded toolchain, pass `-ExpectedPackageInventory <msys2-packages.txt>`. A version mismatch stops the build. The source date epoch is taken from the pinned upstream commit, PE insertion timestamps are disabled and compilation paths are mapped to a fixed prefix. These controls and the recorded toolchain support repeatable builds; a byte-identical independent rebuild must be demonstrated separately before claiming that stronger result. MSYS2's bootstrap repository is rolling, so the first package inventory is captured rather than represented as a pre-existing toolchain lock.

## Acceptance before runtime integration

After the build and inactive RPC smoke check, the workflow runs:

```powershell
node tests/aria2-route.integration.mjs (Resolve-Path dist/aria2-transport/aria2-baran/aria2c.exe).Path
```

The route gate is responsible for actual DNS/peer/tracker/listener source observations, private-swarm transfer and policy rejection. The workflow exports its artifact name and manifest digest only after that gate succeeds. Failed runs may retain diagnostic candidate artifacts, but provide no successful reusable output contract. No public release asset is created or replaced by this workflow.

The native packaging job may consume the successful artifact from the same workflow commit, validate its source correspondence and generate `AriaRouteBuildPin` constants for the manifest, upstream commit and patch. The application must validate those compiled pins and the live RPC protocol before submitting a route-bound torrent. An editable manifest by itself does not enable the transport.

## Verified integrated candidate

Source `3594151229bdbafba513c70f58f6fecefb070fdb` passed [the combined Windows pipeline](https://github.com/mehdiporbaba/Baran-Download-Manager/actions/runs/48392939024): transport job `148621453612` and application job `148623150650`. Exact compilation-cache reuse was verified, followed by 44 parser checks, actual socket/DNS/peer/tracker/DHT/listener tests, two byte-exact private swarm transfers and strict TLS refusal with zero AIA/CDP retrieval. The packaged app then passed 46 route-policy assertions using the real pinned engine. The complete application, integration, checksum and artifact gates passed.

The accepted manifest digest is `cfac8840a5ec487e30b90d9bc511235b94bbb74284e9fde84fb0829171a512d3`; the engine digest is `9772401b8fd4d086e13df323d7419a62316a35679895dc4d43c3f90c044da7df`. The same-run artifact and its proof are validated by `native/aria2-package.ps1` before it generates compile-time pins. This is one-adapter CI evidence; physical dual-uplink/public-swarm/interface-loss acceptance and release publication remain separate.

## Primary build references

- [aria2 1.37.0 build instructions](https://github.com/aria2/aria2/blob/02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a/README.rst): static builds, c-ares, Expat and Windows TLS.
- [aria2 configure options at the pinned commit](https://github.com/aria2/aria2/blob/02f2d0d8472b3c38c29b4dba8c75ebd5fdd2899a/configure.ac).
- [MSYS2 aria2 recipe](https://github.com/msys2/MINGW-packages/blob/master/mingw-w64-aria2/PKGBUILD): current autotools/header compatibility changes.
- [MSYS2 action documentation](https://github.com/msys2/setup-msys2): UCRT64 environment, package setup and the MSYS2 location output.

Actual build and acceptance results belong in the candidate ledger. The presence of this workflow alone is not evidence that the route regression passed.
