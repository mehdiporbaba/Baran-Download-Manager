"""Build an unsigned ZIP for Mozilla from the same source the signer verifies."""

import hashlib
import json
from pathlib import Path
import re
import subprocess
from zipfile import ZipFile, ZipInfo


def main():
    root = Path(__file__).resolve().parents[1]
    subprocess.run(["node", "scripts/prepare-firefox.cjs"], cwd=root, check=True)
    source = root / "dist" / "firefox-submission"
    expected = {"manifest.json", "background.js", "popup.html", "popup.js", "icon128.png", "PRIVACY.md", "LICENSE"}
    if {path.name for path in source.iterdir()} != expected:
        raise ValueError("Unexpected Firefox submission layout")
    payload = {name: (source / name).read_bytes() for name in sorted(expected)}
    manifest = json.loads(payload["manifest.json"])
    version = manifest["version"]
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", version):
        raise ValueError("Unexpected Firefox extension version")
    if manifest["browser_specific_settings"]["gecko"]["id"] != "baran-download-manager@mehdiporbaba":
        raise ValueError("Unexpected Firefox extension ID")
    output = source.parent / f"Baran-Firefox-Extension-{version}-for-Mozilla.zip"
    # Fixed metadata, ordering and stored bytes give identical archives across OSes.
    with ZipFile(output, "w") as package:
        for name, content in payload.items():
            info = ZipInfo(name)
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            package.writestr(info, content)
    with ZipFile(output) as package:
        if package.namelist() != list(payload) or any(package.read(k) != v for k, v in payload.items()):
            raise ValueError("Submission ZIP differs from prepared source")
    print(f"Unsigned Mozilla submission: {output.name} SHA-256 {hashlib.sha256(output.read_bytes()).hexdigest()}")


if __name__ == "__main__":
    main()
