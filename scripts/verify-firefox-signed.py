#!/usr/bin/env python3
"""Verify a returned Mozilla XPI against prepared source; never sign or install it.

Usage: python3 scripts/verify-firefox-signed.py returned.xpi \
  --source-dir dist/firefox-submission --version 1.0.4 --report verification.json

Trust anchor: Firefox's production add-on root, not the operating-system CA set.
Source: https://github.com/mozilla-firefox/firefox/blob/main/security/manager/ssl/addons-public.pem
Immutable upstream blob: bbd33e78008ac1a98f37be1b87be73d75b93e92f
This verifies the JAR/PKCS7 signature and authenticated COSE bytes. It does not
claim independent COSE verification or installed-Firefox acceptance.
"""

import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
import ssl
import stat
import subprocess
import tempfile
import zipfile


EXTENSION_ID = "baran-download-manager@mehdiporbaba"
ROOT_SHA256 = "c8a80e9afaef4e219b6fb5d7a71d0f101223bac5001ac28f9b0d43dc59a106db"
SOURCE_FILES = {"manifest.json", "background.js", "popup.html", "popup.js", "icon128.png", "PRIVACY.md", "LICENSE"}
SIGNATURE_FILES = {"META-INF/manifest.mf", "META-INF/mozilla.sf", "META-INF/mozilla.rsa", "META-INF/cose.manifest", "META-INF/cose.sig"}


def require(value, message):
    if not value:
        raise ValueError(message)


def digest(value):
    return hashlib.sha256(value).hexdigest()


def openssl(*arguments):
    result = subprocess.run(["openssl", *map(str, arguments)], capture_output=True, timeout=30)
    require(result.returncode == 0, "OpenSSL verification failed: " + result.stderr.decode("utf-8", "replace").strip())
    return result.stdout


def sections(value):
    """Parse bounded JAR sections, including their specified folded lines."""
    require(len(value) <= 128 * 1024, "JAR metadata is too large")
    text = value.decode("utf-8", "strict").replace("\r\n", "\n")
    require("\r" not in text and "\0" not in text, "Invalid JAR metadata encoding")
    result = []
    for block in text.split("\n\n"):
        if not block.strip():
            continue
        unfolded = []
        for line in block.split("\n"):
            if line.startswith(" "):
                require(bool(unfolded), "JAR continuation has no preceding header")
                unfolded[-1] += line[1:]
            else:
                unfolded.append(line)
        fields = {}
        for line in unfolded:
            require(": " in line, "Invalid JAR header")
            name, content = line.split(": ", 1)
            require(name not in fields, "Duplicate JAR header")
            fields[name] = content
        result.append(fields)
    require(bool(result), "Missing JAR metadata")
    return result


def sha256_field(fields, primary, alternative, payload):
    values = [fields[key] for key in (primary, alternative) if key in fields]
    require(len(values) == 1, "Exactly one SHA-256 JAR digest is required")
    claimed = base64.b64decode(values[0], validate=True)
    require(len(claimed) == 32 and claimed == hashlib.sha256(payload).digest(), "JAR SHA-256 digest mismatch")


def verify_manifest(value, expected, contents):
    rows = sections(value)
    require(rows[0] == {"Manifest-Version": "1.0"}, "Unexpected JAR manifest header")
    found = set()
    for row in rows[1:]:
        name = row.get("Name")
        require(name in expected and name not in found, "Unlisted or duplicate signed JAR entry")
        sha256_field(row, "SHA256-Digest", "SHA-256-Digest", contents[name])
        found.add(name)
    require(found == expected, "JAR manifest does not cover every required file")


def verify(package, source, version):
    require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version) is not None, "Supply the exact expected extension version")
    require(package.is_file() and 0 < package.stat().st_size <= 1024 * 1024, "XPI exceeds the desktop installer's one-MiB limit")
    require(source.is_dir(), "Run prepare-firefox.cjs and provide its submission directory")
    actual_source_files = {str(path.relative_to(source)).replace("\\", "/") for path in source.rglob("*") if path.is_file()}
    require(actual_source_files == SOURCE_FILES, "Prepared source contains missing or unexpected files")
    raw_package = package.read_bytes()
    with zipfile.ZipFile(package) as archive:
        entries = archive.infolist()
        names = [entry.filename for entry in entries]
        require(len(names) == len(set(names)) == len({name.casefold() for name in names}), "Duplicate or case-colliding ZIP entries")
        require(set(names) == SOURCE_FILES | SIGNATURE_FILES, "XPI contains missing or unexpected payload/signature entries")
        require(sum(entry.file_size for entry in entries) <= 4 * 1024 * 1024, "Uncompressed XPI exceeds its bound")
        for entry in entries:
            require(not entry.is_dir() and not entry.flag_bits & 1 and not stat.S_ISLNK(entry.external_attr >> 16), "Unsupported ZIP entry type")
        contents = {name: archive.read(name) for name in names}
    manifest = json.loads(contents["manifest.json"])
    expected_manifest = json.loads((source / "manifest.json").read_bytes())
    require(manifest == expected_manifest, "Returned manifest differs semantically from prepared source")
    require(manifest.get("version") == version, "Returned extension version mismatch")
    require(manifest.get("browser_specific_settings", {}).get("gecko", {}).get("id") == EXTENSION_ID, "Returned extension ID mismatch")
    for name in SOURCE_FILES - {"manifest.json"}:
        require(contents[name] == (source / name).read_bytes(), "Returned source asset changed: " + name)
    jar = contents["META-INF/manifest.mf"]
    verify_manifest(jar, SOURCE_FILES | {"META-INF/cose.manifest", "META-INF/cose.sig"}, contents)
    verify_manifest(contents["META-INF/cose.manifest"], SOURCE_FILES, contents)
    signature = sections(contents["META-INF/mozilla.sf"])
    require(len(signature) == 1 and signature[0].get("Signature-Version") == "1.0", "Unexpected Mozilla signature-file header")
    sha256_field(signature[0], "SHA256-Digest-Manifest", "SHA-256-Digest-Manifest", jar)
    root = Path(__file__).resolve().parent / "trust" / "mozilla-addons-production.pem"
    root_der = ssl.PEM_cert_to_DER_cert(root.read_text(encoding="ascii"))
    require(digest(root_der) == ROOT_SHA256, "Mozilla production root differs from its fixed pin")
    with tempfile.TemporaryDirectory(prefix="baran-firefox-verification-") as temporary:
        work = Path(temporary)
        (work / "mozilla.rsa").write_bytes(contents["META-INF/mozilla.rsa"])
        (work / "mozilla.sf").write_bytes(contents["META-INF/mozilla.sf"])
        # A caller's system roots cannot make a self-signed or foreign package
        # appear to be a Mozilla-signed add-on. OpenSSL never retrieves issuers.
        openssl("cms", "-verify", "-binary", "-inform", "DER", "-in", work / "mozilla.rsa", "-content", work / "mozilla.sf",
                "-CAfile", root, "-no-CApath", "-no-CAstore", "-purpose", "any", "-signer", work / "signer.pem", "-out", work / "verified.sf")
        require((work / "verified.sf").read_bytes() == contents["META-INF/mozilla.sf"], "Verified signed content changed")
        signer_pem = (work / "signer.pem").read_text(encoding="ascii")
        require(signer_pem.count("-----BEGIN CERTIFICATE-----") == 1, "Exactly one actual CMS signer is required")
        subject = openssl("x509", "-in", work / "signer.pem", "-noout", "-subject", "-nameopt", "RFC2253").decode("utf-8").strip()
        require(subject.removeprefix("subject=").strip().split(",").count("CN=" + EXTENSION_ID) == 1, "Mozilla signer is not the fixed Baran extension ID")
        usages = openssl("x509", "-in", work / "signer.pem", "-noout", "-ext", "extendedKeyUsage,keyUsage").decode("ascii")
        require("Code Signing" in usages and "Digital Signature" in usages, "Signer lacks code-signing or digital-signature usage")
        signer_hash = digest(ssl.PEM_cert_to_DER_cert(signer_pem))
    return {"schema": 1, "status": "signed-package-verified", "version": version, "extensionId": EXTENSION_ID,
            "file": package.name, "bytes": len(raw_package), "sha256": digest(raw_package), "sourceAssetsMatched": len(SOURCE_FILES),
            "manifestSemanticMatch": True, "jarSha256Coverage": True, "pkcs7SignatureVerified": True,
            "mozillaProductionRootSha256": ROOT_SHA256, "signerCertificateSha256": signer_hash,
            "coseBytesAuthenticatedByJar": True, "coseSignatureIndependentlyVerified": False, "installedFirefoxAcceptance": False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("package", type=Path)
    parser.add_argument("--source-dir", required=True, type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--report", type=Path)
    args = parser.parse_args()
    report = json.dumps(verify(args.package.resolve(), args.source_dir.resolve(), args.version), ensure_ascii=False, indent=2) + "\n"
    if args.report:
        # Refuse to overwrite any existing evidence or the input package.
        with args.report.open("x", encoding="utf-8") as output:
            output.write(report)
    print(report, end="")


if __name__ == "__main__":
    main()
