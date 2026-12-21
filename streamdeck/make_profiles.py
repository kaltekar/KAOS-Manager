"""Builds the Stream Deck profiles the plugin ships, one per device type, from a profile exported from the Stream
Deck app (profile-source/KAOS Manager (exported).streamDeckProfile).

A bundled profile installs only on its own device type, so the export is copied for each 5 x 3 device with only
the device model and the profile's name changed (and nothing of the exporting machine kept: no device id,
no Windows build). Usage, from the repository root:
    python streamdeck/make_profiles.py
"""
import json
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent
SOURCE = ROOT / "profile-source" / "KAOS Manager (exported).streamDeckProfile"
OUT = ROOT / "net.kaltekar.kaosmanager.sdPlugin" / "profiles"
NAME = "KAOS Manager"

# File suffix -> (manifest DeviceType, device model as Stream Deck writes it); all 15 keys, 5 x 3
DEVICES = {
    "Stream Deck": (0, "20GBA9901"),
    "Mobile": (3, "VSD2/WiFi"),
    "Virtual": (11, "UI Stream Deck"),
}


def main():
    src = zipfile.ZipFile(SOURCE)
    OUT.mkdir(parents=True, exist_ok=True)
    entries = []
    for suffix, (device_type, model) in DEVICES.items():
        target = OUT / f"{NAME} ({suffix}).streamDeckProfile"
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as out:
            for info in src.infolist():
                data = src.read(info.filename)
                if info.filename == "package.json":
                    package = json.loads(data.decode("utf-8-sig"))
                    package["DeviceModel"] = model
                    package["OSVersion"] = "10.0"
                    data = json.dumps(package, separators=(",", ":")).encode()
                elif info.filename.count("/") == 2 and info.filename.endswith(".sdProfile/manifest.json"):
                    manifest = json.loads(data.decode("utf-8-sig"))
                    manifest["Name"] = NAME
                    manifest["Device"] = {"Model": model, "UUID": ""}
                    data = json.dumps(manifest, separators=(",", ":")).encode()
                # A fresh entry: writing updates its sizes and checksum, which must not touch the source's
                entry = zipfile.ZipInfo(info.filename, info.date_time)
                entry.compress_type = zipfile.ZIP_DEFLATED if not info.is_dir() else zipfile.ZIP_STORED
                entry.external_attr = info.external_attr
                out.writestr(entry, data)
        entries.append({"Name": f"profiles/{target.stem}", "DeviceType": device_type, "Readonly": False, "DontAutoSwitchWhenInstalled": True})
        print(target.name)
    print(json.dumps(entries, indent=2))


if __name__ == "__main__":
    main()
