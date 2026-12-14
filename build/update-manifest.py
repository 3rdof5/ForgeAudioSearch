#!/usr/bin/env python3
"""Updates manifest.json for a release.

Usage: build/update-manifest.py <plugin-version> <tag> <asset-name> <sha256-file>

Creates one manifest entry per supported 12.x targetAbi, all pointing at
the same universal release zip (verified: the loader range-binds shared
libraries, so a 12.0.0-built plugin loads on every 12.x server).
"""
import datetime
import json
import pathlib
import sys

REPO = "3rdof5/ForgeAudioSearch"
SUPPORTED_ABIS = ["12.0.0", "12.1.0", "12.2.0", "12.3.0", "12.4.0"]


def main() -> int:
    if len(sys.argv) < 5:
        print(
            "usage: update-manifest.py <plugin-version> <tag> <asset-name> <sha256-file>",
            file=sys.stderr,
        )
        return 1

    version = sys.argv[1].lstrip("v")
    tag = sys.argv[2].lstrip("v")
    asset_name = sys.argv[3]
    checksum = pathlib.Path(sys.argv[4]).read_text().split()[0].upper()

    manifest_path = pathlib.Path(__file__).resolve().parent.parent / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    # Drop any previous entries for this version (re-runs are idempotent).
    manifest["versions"] = [
        v for v in manifest["versions"] if v["version"] != version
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

    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"manifest.json updated: {version} for tag v{tag} across {len(SUPPORTED_ABIS)} ABIs")
    return 0


if __name__ == "__main__":
    sys.exit(main())
