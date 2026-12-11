"""Check normal Firefox acceptance of an unchanged Mozilla-signed XPI.

Run only in disposable CI. This creates a fresh browser profile, installs via
the permanent add-on endpoint with signature enforcement enabled, and verifies
that unsigned and tampered copies are rejected. No signature bypass, website,
existing browser profile or native host is involved.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import socket
import subprocess
import tempfile
import time
import urllib.error
import urllib.request
import zipfile


ADDON_ID = "baran-download-manager@mehdiporbaba"
OPENER = urllib.request.build_opener(urllib.request.ProxyHandler({}))


class WebDriverError(Exception):
    pass


def command(url, method="GET", data=None):
    payload = None if data is None else json.dumps(data).encode()
    request = urllib.request.Request(url, data=payload, method=method,
                                     headers={"Content-Type": "application/json"})
    try:
        with OPENER.open(request, timeout=90) as response:
            return json.load(response)["value"]
    except urllib.error.HTTPError as error:
        detail = json.load(error).get("value", {})
        raise WebDriverError(str(detail.get("message", detail))[:1500]) from error


def controls(package, folder):
    unsigned, tampered = folder / "unsigned.xpi", folder / "tampered.xpi"
    with zipfile.ZipFile(package) as source, zipfile.ZipFile(unsigned, "w") as clean, zipfile.ZipFile(tampered, "w") as altered:
        for info in source.infolist():
            value = source.read(info.filename)
            if not info.filename.startswith("META-INF/"):
                clean.writestr(info, value)
            if info.filename == "background.js":
                value += b"\n// Signature rejection fixture.\n"
            altered.writestr(info, value)
    return unsigned, tampered


def rejection(endpoint, package):
    try:
        command(endpoint + "/moz/addon/install", "POST", {"path": str(package), "temporary": False})
    except WebDriverError as error:
        reason = str(error)
        if not re.search(r"sign(?:ed|ature)|corrupt|ERROR_SIGNEDSTATE_REQUIRED|ERROR_CORRUPT_FILE|(?:^|\D)-(?:3|5)(?:\D|$)", reason, re.I):
            raise AssertionError("Unexpected install failure for " + package.name + " " + reason) from error
        return reason
    raise AssertionError("Firefox accepted " + package.name + " while signatures were required")


def installed(profile, version):
    # Firefox's own add-on database distinguishes signed permanent installs from
    # temporary development installs. Read it before geckodriver removes the profile.
    database = profile / "extensions.json"
    for _ in range(150):
        try:
            entries = json.loads(database.read_text())["addons"]
            row = next((entry for entry in entries if entry.get("id") == ADDON_ID), None)
            if row and row.get("active"):
                assert row.get("version") == version
                assert not row.get("userDisabled") and not row.get("appDisabled")
                assert not row.get("temporarilyInstalled", False)
                assert row.get("location") == "app-profile", row.get("location")
                assert isinstance(row.get("signedState"), int) and row["signedState"] > 0
                return row
        except (FileNotFoundError, json.JSONDecodeError):
            pass
        time.sleep(.1)
    raise AssertionError("Firefox did not record an active permanently installed signed Baran extension")


def run(package, folder):
    with zipfile.ZipFile(package) as source:
        assert source.testzip() is None
        manifest = json.loads(source.read("manifest.json"))
    assert manifest["browser_specific_settings"]["gecko"]["id"] == ADDON_ID
    original = package.read_bytes()
    unsigned, tampered = controls(package, folder)
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    base = "http://127.0.0.1:%d" % port
    endpoint = None
    driver = subprocess.Popen(["geckodriver", "--host", "127.0.0.1", "--port", str(port),
                               "--profile-root", str(folder)])
    try:
        for _ in range(200):
            if driver.poll() is not None:
                raise RuntimeError("geckodriver exited during startup")
            try:
                if command(base + "/status")["ready"]:
                    break
            except urllib.error.URLError:
                pass
            time.sleep(.1)
        else:
            raise RuntimeError("geckodriver did not become ready")
        session = command(base + "/session", "POST", {"capabilities": {"alwaysMatch": {
            "browserName": "firefox", "moz:firefoxOptions": {"args": ["-headless"], "prefs": {
                "xpinstall.signatures.required": True,
                "extensions.update.enabled": False,
                "datareporting.healthreport.uploadEnabled": False
            }}
        }}})
        endpoint = base + "/session/" + session["sessionId"]
        caps = session["capabilities"]
        profile = Path(caps["moz:profile"]).resolve()
        assert profile.is_relative_to(folder.resolve()), "Firefox did not use the disposable profile root"
        unsigned_reason = rejection(endpoint, unsigned)
        tampered_reason = rejection(endpoint, tampered)
        actual_id = command(endpoint + "/moz/addon/install", "POST", {"path": str(package), "temporary": False})
        assert actual_id == ADDON_ID, actual_id
        row = installed(profile, manifest["version"])
        assert package.read_bytes() == original
        evidence = {
            "browserVersion": caps["browserVersion"], "platform": caps["platformName"],
            "extensionId": actual_id, "version": row["version"],
            "sha256": hashlib.sha256(original).hexdigest(), "bytes": len(original),
            "signatureEnforcementRequested": True, "permanentInstallAccepted": True,
            "active": row["active"], "location": row["location"], "signedState": row["signedState"],
            "temporaryInstall": False, "unsignedRejected": True, "tamperedRejected": True,
            "unsignedRejection": unsigned_reason, "tamperedRejection": tampered_reason,
            "sourceBytesUnchanged": True
        }
        print("PASS Firefox", caps["browserVersion"], "accepted the signed permanent install and rejected unsigned and modified packages", flush=True)
        return evidence
    finally:
        if endpoint:
            try:
                command(endpoint, "DELETE")
            except (OSError, WebDriverError):
                pass
        driver.terminate()
        try:
            driver.wait(timeout=10)
        except subprocess.TimeoutExpired:
            driver.kill()
            driver.wait(timeout=10)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--report", type=Path, default=Path("dist/firefox-installed-verification.json"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="baran-firefox-signed-") as temporary:
        evidence = run(args.package.resolve(), Path(temporary))
    args.report.parent.mkdir(parents=True, exist_ok=True)
    args.report.write_text(json.dumps(evidence, indent=2) + "\n")


if __name__ == "__main__":
    main()
