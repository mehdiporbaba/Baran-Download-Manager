# Media, galleries, helper installation and connected providers

This describes the source changes for M01/M04/M05/M06 in the next native candidate. Windows acceptance and external-provider acceptance must be recorded separately in the main closure ledger. A mock helper is not evidence that an actual codec merge or a paid provider account worked.

## Implemented behavior

### M01 — subtitles, chapters and media output

`Media.Download` passes literal, validated subtitle language codes to yt-dlp and supports chapter embedding with an available FFmpeg executable. Postprocessing keeps the task in its verifying phase until the child finishes successfully and reports a nonempty output file. Progress fields reject non-finite, negative and out-of-range numbers, and repeated progress messages do not accumulate in the captured JSON/output buffer.

`MediaOutput` gives each task a marked staging directory under its destination. Pausing retains that task's partial files. Completion verifies that the output is a supported media file inside that staging directory, publishes associated subtitle/thumbnail files together under an unused basename, and moves the main file last. Existing user files are preserved. Cleanup removes only an otherwise empty staging directory with its ownership marker. Unexpected helper files remain available for inspection.

### M04 — public galleries and recurring discovery

The public preview runs gallery-dl without saved account cookies or its normal config files. Up to 100 supported files are accepted from the original host or the existing explicit CDN policy. The user selects links for the inbox.

The new `GalleryMonitor` supports an explicit recurring subscription from an unexpired preview. Current media becomes the baseline; later new media is collected in the review inbox. It does not start downloads. Identity keys exclude temporary media query strings, and both a single result batch and later checks are deduplicated. The stored source URLs and identity history use Windows DPAPI for the current user.

Limits are 16 subscriptions, 5,000 known identities per subscription and intervals of 15–1,440 minutes. Manual checks share a one-minute backoff. Baran must be running. Saved watches support pause, resume, check now and removal. The monitor observes the existing subscription network policy; unsupported route configurations pause requests. Shutdown cancels active inspection and awaits it before network disposal. A damaged or foreign-user subscription file is preserved and reported without preventing application startup.

### M05 — helper provenance, trust and recovery

Automatic downloads still require an asset from the fixed upstream GitHub release repository, the exact asset name, a bounded declared/actual size and a matching release-provided SHA-256 digest. ZIP entries are extracted to fixed executable filenames and may not overwrite existing staging files. Generations have per-executable hashes; managed execution verifies them again. Status collection checks metadata without hashing every executable on each stats poll.

`ToolTrust.Inspect(path, required)` invokes Windows Authenticode verification without UI or network certificate retrieval. An unverifiable signature fails the operation. An unsigned upstream helper is recorded as `unsigned-sha256`; requiring a publisher signature rejects it. A trusted signature returns the publisher and certificate SHA-256 for provenance. This does not claim that SHA-256 alone proves a publisher signature, and does not implement the upstream yt-dlp OpenPGP checksum-signature flow.

Publication uses an atomic active/previous pointer. Explicit rollback verifies the previous generation before activating it, including when the current executable is damaged. Old generation cleanup retains active and previous generations and deletes only an exact, intact, owned generation. Modified, unknown, reparse-point or locked entries are preserved. No existing public release executable or legacy user-selected helper is overwritten by this change.

### M06 — Mega-Debrid and Real-Debrid authorization

Mega-Debrid uses its documented v1 token contract: `getLink` accepts the link as a form field and returns `debridLink`. Token validation uses `getUserHistory` with `limit=1`; history is neither returned to the UI nor stored. The API token remains in its independent DPAPI vault. Provider messages are reduced to bounded stable error codes so arbitrary response text cannot echo a submitted token.

Real-Debrid device sign-in uses the client ID expressly provided in the official documentation for open-source applications. Baran displays the user code and opens only the official verification destination on request. The private device code stays in memory. Server-provided polling intervals and expiry are enforced; approval is checked explicitly from the UI. The returned per-user client credentials, refresh token and expiry are DPAPI-protected. Refresh occurs before an authenticated operation when needed, survives restart and has a retry backoff. Replacing/removing the API token removes local refresh credentials. No provider password is requested or stored.

Existing Real-Debrid cloud selection, AllDebrid delayed jobs, Premiumize multi-file results and TorBox pending work remain integrated. This implementation performs no purchase and does not submit test data to a real paid account.

## Verification scope

`tests/AdvancedFixture.cs` and `tests/NativeMediaFixture.cs` now exercise the following on Windows:

- Literal subtitle/chapter arguments, postprocessing state and task-owned sidecar publication using a compiled local helper fixture.
- Occupied destination preservation, matching subtitle basename and rejection of output outside task staging.
- Gallery discovery once, restart deduplication, encrypted saved URLs, route denial before inspection and subscription removal.
- Fixed ZIP destinations, duplicate entries and SHA-256 rejection; managed generation publication, post-install tamper rejection, recovery from a damaged active executable and selective generation cleanup.
- Explicit unsigned Authenticode result and required-signature rejection with a locally compiled unsigned fixture.
- Mega-Debrid request method, token placement, direct-link shape and response-text redaction using loopback HTTP fixtures.
- Real-Debrid device-code privacy, early-poll suppression, pending/approved responses, access-token exchange, DPAPI refresh storage, token renewal, restart and credential removal using loopback HTTP fixtures.

`tests/media-real.integration.mjs` adds a separate Windows acceptance gate with actual yt-dlp, FFmpeg and ffprobe. It generates two seconds of synthetic video and audio locally and serves both files plus Persian/English VTT subtitles over loopback. A small adapter supplies a synthetic extraction JSON to actual yt-dlp; the production `Media.Probe` and `Media.Download` still supply the options, run the real processes, receive progress/postprocessing events and publish the outputs. ffprobe verifies audio/video streams and two embedded chapter titles. The gate also verifies literal-language sidecars, preservation of an occupied output filename, request scope and staging cleanup. It requires the real helpers, using installed copies or the production managed installer in an isolated profile, and fails if they cannot be obtained. It never silently substitutes the protocol mock.

The existing native integration runner still provides the media lifecycle coverage. TypeScript compilation and the new JavaScript runner syntax were checked in the Linux workspace. An additional local run with actual yt-dlp 2026.12.06 and FFmpeg confirmed the same extraction-JSON/options contract: two probe chapters, merged video/audio streams, Persian/English VTT files and two embedded chapter titles. This local run does not exercise the Windows native process adapter; that adapter explicitly forwards both child output pipes because a Windows process created without a console cannot rely on inherited redirected handles. The Windows build and real-helper/fixture results are recorded by the parent candidate workflow; this document does not predeclare that run successful.

External acceptance still needed: authorized public-gallery behavior against an actual provider; real helper trusted-signer certificate behavior on supported Windows; interrupted-install acceptance; and real authorized provider-account sign-in/refresh/quota behavior. The real-helper gate above supplies the codec merge/subtitle/chapter check without requiring external media or account credentials; its first successful Windows result remains a required gate.

## Primary contracts and upstream provenance

- [yt-dlp options, release files and licensing](https://github.com/yt-dlp/yt-dlp): subtitle language selection, chapter embedding and release checksum/signature files. Its source is Unlicense, but the upstream README identifies PyInstaller executables as a combined GPLv3+ work and links its third-party notices.
- [gallery-dl project](https://github.com/mikf/gallery-dl) and [nightly build repository](https://github.com/gdl-org/builds): the source project identifies GPL-2.0, now points active development to Codeberg and links the selected GitHub nightly build repository. The nightly executable includes additional dependencies; its full notices remain relevant for any future redistribution.
- [FFmpeg build repository](https://github.com/FFmpeg-Builds/FFmpeg-Builds) and [FFmpeg licensing](https://ffmpeg.org/legal.html): the selected asset is the GPL variant. The build scripts' MIT license does not describe the resulting FFmpeg executable's license. The runtime installer fetches the upstream asset; no new bundled binary or corresponding-source distribution is added here.
- [Deno source license](https://github.com/denoland/deno/blob/main/LICENSE.md): MIT; its upstream binary also includes third-party components.
- [Real-Debrid API documentation](https://api.real-debrid.com/): open-source client ID `X245A4XAIBGVM`; `/oauth/v2/device/code`, `/device/credentials` and `/token`; the documented device grant is also used for refresh.
- [Mega-Debrid API documentation](https://www.mega-debrid.eu/index.php?page=api): `api.php?action=getLink`, token placement, `debridLink`, and `getUserHistory`. No undocumented account endpoint or v2 schema was invented.
- [WinVerifyTrust](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust) and [WINTRUST_DATA](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/ns-wintrust-wintrust_data): verification result handling, cached-only retrieval, certificate-chain checking and state cleanup.

These links establish the implementation contracts and selected upstreams. They do not replace exact-version third-party notices and corresponding-source records if a future release starts redistributing helper binaries.
