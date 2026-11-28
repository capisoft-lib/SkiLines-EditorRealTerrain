#!/usr/bin/env python3
"""Package an explicitly selected, validated plugin DLL for Windows and macOS."""

import argparse
import hashlib
from pathlib import Path
import re
import shutil
import xml.etree.ElementTree as ET
import zipfile


ROOT = Path(__file__).resolve().parents[1]
PLUGIN_PATH = "BepInEx/plugins/EditorRelief/SkiLines.EditorRelief.dll"
PRODUCT = "SkiLines-EditorRelief"


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def project_version():
    project = ET.parse(ROOT / "modding/SkiLines.EditorRelief.csproj")
    version = project.findtext("./PropertyGroup/Version")
    source = (ROOT / "modding/EditorReliefPlugin.cs").read_text(encoding="utf-8")
    match = re.search(r'internal const string Version = "([^"]+)";', source)
    if not version or not match or match.group(1) != version:
        raise ValueError("Project and plugin versions must match")
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError("Expected a stable three-part release version")
    return version


def write_zip(path, payload):
    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for name, data in sorted(payload.items()):
            info = zipfile.ZipInfo(name, date_time=(2000, 1, 1, 0, 0, 0))
            info.create_system = 3
            info.external_attr = 0o100644 << 16
            info.compress_type = zipfile.ZIP_DEFLATED
            archive.writestr(info, data)
    with zipfile.ZipFile(path) as archive:
        if archive.testzip() is not None:
            raise ValueError("Corrupt ZIP: " + str(path))
        if set(archive.namelist()) != set(payload):
            raise ValueError("Unexpected ZIP contents: " + str(path))
        for name, data in payload.items():
            if archive.read(name) != data:
                raise ValueError("ZIP payload mismatch: " + name)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dll", type=Path, required=True,
                        help="Exact plugin DLL validated in the game")
    parser.add_argument("--output", type=Path, default=ROOT / "dist")
    args = parser.parse_args()
    version = project_version()
    dll = args.dll.read_bytes()
    if not dll.startswith(b"MZ") or len(dll) < 4096:
        raise ValueError("Input is not a plugin PE assembly")

    # Read all inputs before writing any archives. Only these four files ship.
    payloads = {}
    for platform in ("Windows", "macOS"):
        payload = {PLUGIN_PATH: dll}
        for name in ("README", "LISEZ-MOI"):
            template = ROOT / "packaging" / (name + "-" + platform + ".txt")
            payload[name + ".txt"] = template.read_text(encoding="utf-8").replace(
                "{version}", version).encode("utf-8")
        payload["SHA256SUMS.txt"] = (sha256(dll) + "  " + PLUGIN_PATH + "\n").encode("ascii")
        payloads[platform] = payload

    args.output.mkdir(parents=True, exist_ok=True)
    outputs = []
    for platform, payload in payloads.items():
        versioned = args.output / (PRODUCT + "-" + version + "-" + platform + ".zip")
        stable = args.output / (PRODUCT + "-" + platform + ".zip")
        write_zip(versioned, payload)
        shutil.copyfile(versioned, stable)
        if stable.read_bytes() != versioned.read_bytes():
            raise ValueError("Stable and versioned ZIPs differ")
        outputs.extend((versioned, stable))
    checksums = "".join(sha256(path.read_bytes()) + "  " + path.name + "\n"
                        for path in sorted(outputs))
    (args.output / "SHA256SUMS.txt").write_text(checksums, encoding="ascii")
    print("Packaged and verified " + version + "; plugin SHA-256: " + sha256(dll))
    for path in outputs:
        print(path.name)


if __name__ == "__main__":
    main()
