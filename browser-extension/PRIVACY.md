# Baran browser extension privacy

The extension sends links and visible media URLs to Baran Download Manager on your own computer through Windows Native Messaging. The required Firefox data categories describe this transfer outside the browser; Baran does not operate an upload or analytics server.

- Clicking a collection action sends the links or media URLs on the active page or selected region.
- Optional **Handle new downloads in Baran** access observes new HTTP(S) download URLs after you enable it and grant the downloads permission. It starts disabled for each browser.
- Private-window downloads, downloads created by another extension, `blob:`/`data:` URLs, passwords, authorization headers and POST request bodies are not transferred. Ordinary collection and automatic capture do not transfer cookies.
- Baran stores the review inbox locally. You can remove inbox items; queued downloads and settings are also kept locally. Downloading a selected file contacts its source server.
- Media tools can use your authorized cookies only when you explicitly choose a browser profile or cookies file in desktop settings. This is separate from the extension's URL collection.
- There is no advertising, telemetry or sale of browsing data in this extension.

This extension is open source under GPL-3.0-or-later. Source and issue tracker: https://github.com/mehdiporbaba/Baran-Download-Manager

Source candidate 1.0.4 introduces a separate, explicitly confirmed one-link HTTPS session collection with optional cookies and exact-site host permission. It reads matching nonpartitioned cookies only from the active normal tab's store, checks domain/path/secure/expiry, and sends the bounded header to the local review inbox. Baran protects request state using current-user DPAPI; session use is restricted to that exact URL and expires after ten minutes. No automatic handoff, cookie transfer or download cancellation occurs in this mode. Expired credentials are not used; remove the link/task to remove its live stored record (older backups can remain). Browser permissions may be revoked in the browser's extension settings. No new signed Firefox package or store release is claimed.
