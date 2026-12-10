"""Exercise Firefox's real StreamFilter against a loopback-only, one-use export.

Run in the disposable Linux CI account. Uses a temporary development extension
with the capture switch and its optional permissions enabled in the test copy.
No real profile, website, session, Mozilla submission or signing keys are used.
"""
import base64
import gzip
import http.server
import json
import os
from pathlib import Path
import socket
import struct
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
import zipfile

HOST = "com.baran.downloadmanager"
TOKEN = "a" * 32
DATA = bytes(range(256)) * 8193


def host(folder):
    # Stand in for the Windows pipe, with the same offset acknowledgements.
    target = folder / "received"
    while prefix := sys.stdin.buffer.read(4):
        raw = sys.stdin.buffer.read(struct.unpack("<I", prefix)[0])
        message = json.loads(raw)
        print("Frame", len(raw), file=sys.stderr, flush=True)
        assert b"only-in-firefox" not in raw
        action = message["action"]
        if action == "panelStart":
            assert message["fileName"] == "fixture.bin"
            target.touch(exist_ok=False)
        else:
            assert message["token"] == TOKEN
            assert message["offset"] == target.stat().st_size
            if action == "panelChunk":
                with target.open("ab") as output:
                    output.write(base64.b64decode(message["data"], validate=True))
            else:
                assert action == "panelEnd"
                assert target.read_bytes() == DATA
                (folder / "done").touch()
        reply = json.dumps(dict(ok=True, token=TOKEN, offset=target.stat().st_size,
                                complete=action == "panelEnd")).encode()
        sys.stdout.buffer.write(struct.pack("<I", len(reply)) + reply)
        sys.stdout.buffer.flush()


class Site(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        print("TEST EVENT", self.rfile.read(int(self.headers["Content-Length"]))[:1000], flush=True)
        self.send_response(200)
        self.end_headers()

    def do_GET(self):
        if self.path == "/":
            self.send_response(200)
            self.send_header("Content-Type", "text/html")
            self.send_header("Set-Cookie", "auth=only-in-firefox; HttpOnly; SameSite=Strict; Path=/")
            self.end_headers()
            self.wfile.write(b'<a id="export" href="/wp-admin/admin-post.php?action=export">Export</a>')
        elif self.path.startswith(("/wp-admin/", "/cpsess")):
            self.server.attempts += 1
            if self.server.attempts != 1 or self.headers.get("Cookie") != "auth=only-in-firefox" or self.headers.get("Range"):
                return self.send_error(400)
            self.send_response(200)
            self.send_header("Content-Disposition", 'attachment; filename="fixture.bin"')
            self.send_header("Content-Type", "application/octet-stream")
            data = DATA
            if self.path.startswith("/cpsess"):
                data = gzip.compress(data)
                self.send_header("Content-Encoding", "gzip")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)
        else:
            self.send_error(404)


def webdriver(url, method="GET", data=None):
    body = None if data is None else json.dumps(data).encode()
    req = urllib.request.Request(url, data=body, method=method, headers={"Content-Type": "application/json"})
    try:
        with urllib.request.urlopen(req, timeout=40) as response:
            return json.load(response)["value"]
    except urllib.error.HTTPError as error:
        raise RuntimeError(error.read().decode()[:1200]) from error


def exercise(folder, server, base):
    source = Path("dist/firefox-submission")
    manifest = json.loads((source / "manifest.json").read_text())
    manifest["permissions"].extend(["webRequest", "webRequestBlocking", "downloads"])
    manifest["optional_permissions"] = ["cookies"]
    manifest["host_permissions"] = manifest.pop("optional_host_permissions")
    manifest["background"]["scripts"].insert(0, "enable.js")
    package = folder / "fixture.xpi"
    with zipfile.ZipFile(package, "w") as out:
        for entry in source.iterdir():
            if entry.name not in ("manifest.json","background.js"):
                out.write(entry, entry.name)
        out.writestr("manifest.json", json.dumps(manifest))
        harness = """
        function trace(...args) {
          fetch("http://127.0.0.1:PORT/trace", {method:"POST", body:JSON.stringify(args)}).catch(console.error)
        }
        browser.storage.local.set({captureDownloads:true}).then(async () => {
          trace("capture enabled", await browser.permissions.getAll(),
              browser.webRequest.onHeadersReceived.hasListener(captureAttachment))
        }).catch(e=>trace(e.message))
        browser.webRequest.onHeadersReceived.addListener(d=>{
          trace("navigation", d.type, d.tabId, d.method, d.statusCode, d.incognito)
        },{urls:["http://127.0.0.1/*"],types:["main_frame"]})
        """.replace("PORT",str(server.server_port))
        out.writestr("enable.js", harness)
        code = (source / "background.js").read_text()
        code = code.replace("async function captureAttachment(details) {",
          "async function captureAttachment(details) { trace('capture',details.requestId,isDownloadResponse(details));")
        code = code.replace("async function streamPanel(details) {",
          "async function streamPanel(details) { trace('stream', details.requestId);")
        code = code.replace("port.onDisconnect.addListener(fail)",
          "port.onDisconnect.addListener(() => {trace('port closed',port.error?.message);fail()})")
        code = code.replace("filter.onerror = () => finish(false)",
          "filter.onerror = () => {trace('filter error',filter.error);finish(false)}")
        code = code.replace("try { filter?.disconnect()", "trace('failed to connect'); try { filter?.disconnect()")
        out.writestr("background.js",code)
    native = folder / ".mozilla/native-messaging-hosts"
    native.mkdir(parents=True, exist_ok=True)
    script = folder / "bridge"
    script.write_text("#!/usr/bin/env python3\n" + Path(__file__).read_text())
    script.chmod(0o700)
    (native / (HOST + ".json")).write_text(json.dumps({
        "name": HOST, "path": str(script), "type": "stdio", "description": "CI fixture",
        "allowed_extensions": [manifest["browser_specific_settings"]["gecko"]["id"]]
    }))
    for _ in range(50):
        try:
            if webdriver(base + "/status")["ready"]:
                break
        except urllib.error.URLError:
            pass
        time.sleep(.1)
    session = webdriver(base + "/session", "POST", {"capabilities": {"alwaysMatch": {
        "browserName": "firefox", "moz:firefoxOptions": {"args": ["-headless"],
            "prefs": {"devtools.console.stdout.content": True, "browser.download.folderList": 2, "browser.download.dir": str(folder / "downloads")}}
    }}})
    print("Firefox", session["capabilities"]["browserVersion"], flush=True)
    endpoint = base + "/session/" + session["sessionId"]
    try:
        webdriver(endpoint + "/moz/addon/install", "POST", {"path": str(package), "temporary": True})
        time.sleep(1)
        for path in ["/wp-admin/admin-post.php?action=export", "/cpsess1234/backup"]:
            server.attempts = 0
            webdriver(endpoint + "/url", "POST", {"url": "http://127.0.0.1:%d/" % server.server_port})
            webdriver(endpoint + "/execute/sync", "POST", {
                "script": "let a=document.querySelector('a');a.href=arguments[0];a.click()", "args": [path]})
            for _ in range(150):
                if (folder / "done").exists():
                    break
                time.sleep(.1)
            assert server.attempts == 1, server.attempts
            print("Transfer markers", [p.name for p in folder.iterdir()], flush=True)
            assert (folder / "done").exists(), "Did not receive the complete original response"
            assert (folder / "received").read_bytes() == DATA
            for _ in range(40):
                text = webdriver(endpoint + "/execute/sync", "POST", {"script": "return document.body?.innerText", "args": []})
                if "Saved in Baran" in (text or ""):
                    break
                time.sleep(.1)
            assert "Saved in Baran" in (text or ""), repr(text)[:150]
            assert not list((folder / "downloads").glob("*")), "Unexpected browser download"
            (folder / "received").unlink()
            (folder / "done").unlink()
            print("PASS", path, len(DATA), "exact bytes from a single authenticated request", flush=True)
    finally:
        webdriver(endpoint, "DELETE")


def main():
    with tempfile.TemporaryDirectory() as work, http.server.ThreadingHTTPServer(("127.0.0.1", 0), Site) as server:
        threading.Thread(target=server.serve_forever, daemon=True).start()
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        driver = subprocess.Popen(["geckodriver", "--port", str(port)], env={**os.environ, "HOME": work})
        try:
            exercise(Path(work), server, "http://127.0.0.1:%d" % port)
        finally:
            server.shutdown()
            driver.terminate()
            driver.wait(timeout=10)


if __name__ == "__main__":
    if Path(__file__).name == "bridge":
        host(Path(__file__).parent)
    else:
        main()
