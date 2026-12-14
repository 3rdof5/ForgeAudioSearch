#!/usr/bin/env python3
"""Updates manifest.json for a release.

Usage: build/update-manifest.py <plugin-version> <tag> <asset-name> <zip-file>

Creates one manifest entry per supported 12.x targetAbi, all pointing at
the same universal release zip (verified: the loader range-binds shared
libraries, so a 12.0.0-built plugin loads on every 12.x server).

Checksum: Jellyfin validates the manifest checksum as MD5 of the zip.
"""
import datetime
import hashlib
import json
import pathlib
import sys

REPO = "3rdof5/ForgeAudioSearch"
SUPPORTED_ABIS = ["12.0.0", "12.1.0", "12.2.0", "12.3.0", "12.4.0"]
GUID = "6bc6f03a-8073-4d60-94e5-80a5b92d282d"


def main() -> int:
    if len(sys.argv) < 5:
        print(
            "usage: update-manifest.py <plugin-version> <tag> <asset-name> <zip-file>",
            file=sys.stderr,
        )
        return 1

    version = sys.argv[1].lstrip("v")
    tag = sys.argv[2].lstrip("v")
    asset_name = sys.argv[3]
    zip_file = pathlib.Path(sys.argv[4])
    checksum = hashlib.md5(zip_file.read_bytes()).hexdigest()

    manifest_path = pathlib.Path(__file__).resolve().parent.parent / "manifest.json"
    manifest_list = json.loads(manifest_path.read_text(encoding="utf-8"))

    # The repository manifest is an array of plugin entries; ours is found
    # by GUID (Jellyfin's expected format).
    manifest = next(
        (p for p in manifest_list if p.get("guid", "").lower() == GUID),
        {"guid": GUID, "name": "Forge Audio Search", "versions": []},
    )
    if manifest not in manifest_list:
        manifest_list.append(manifest)

    manifest["versions"] = [
        v for v in manifest.get("versions", []) if v["version"] != version
    ]

    source_url = f"https://github.com/{REPO}/releases/download/v{tag}/{asset_name}"
    timestamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")

    for abi in SUPPORTED_ABIS:
        manifest["versions"].append(
            {
                "version": version,
                "changelog": "See the release notes for details.",
                "targetAbi": f"{abi}.0",
                "sourceUrl": source_url,
                "checksum": checksum,
                "timestamp": timestamp,
            }
        )

    manifest_path.write_text(json.dumps(manifest_list, indent=2) + "\n", encoding="utf-8")
    print(f"manifest.json updated: {version} for tag v{tag} across {len(SUPPORTED_ABIS)} ABIs")
    return 0


if __name__ == "__main__":
    sys.exit(main())
