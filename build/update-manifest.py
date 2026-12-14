#!/usr/bin/env python3
"""Updates manifest.json with the built release zips.

Usage: build/update-manifest.py <version> <changelog-file> <Release-abi.zip>...
Reads each zip's sha256 (<zip>.sha256) and adds/updates one entry per zip
under the release version. Commits are left to the caller.
"""
import datetime
import json
import pathlib
import sys

REPO = "3rdof5/ForgeAudioSearch"
BRANCH = "main"


def main() -> int:
    if len(sys.argv) < 3:
        print("usage: update-manifest.py <version> <changelog-file> <zip>...", file=sys.stderr)
        return 1

    version = sys.argv[1].lstrip("v")
    changelog = pathlib.Path(sys.argv[2]).read_text(encoding="utf-8").strip()
    zips = sys.argv[3:]

    manifest_path = pathlib.Path(__file__).resolve().parent.parent / "manifest.json"
    manifest = json.loads(manifest_path.read_text(encoding="utf-8"))

    # Drop any previous entries for this version (re-runs are idempotent).
    manifest["versions"] = [
        v for v in manifest["versions"] if v["version"] != version
    ]

    timestamp = datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%S")

    for zip_path in zips:
        abi = zip_path.split("Release-")[-1].removesuffix(".zip")
        checksum = pathlib.Path(zip_path + ".sha256").read_text().split()[0]
        manifest["versions"].append(
            {
                "version": version,
                "changelog": changelog,
                "targetAbi": f"{abi}.0",
                "sourceUrl": f"https://github.com/{REPO}/releases/download/v{version}/Release-{abi}.zip",
                "checksum": checksum.upper(),
                "timestamp": timestamp,
            }
        )

    # Newest ABI last so 12.4 sorts to the end like Paradox's manifest.
    manifest["versions"].sort(key=lambda v: (v["version"], v["targetAbi"]))
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"manifest.json updated with {len(zips)} entries for {version}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
