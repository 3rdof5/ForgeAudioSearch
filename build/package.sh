#!/usr/bin/env bash
# Builds the release zip for one Jellyfin ABI.
# Usage: build/package.sh <abi> [version]
#   abi     e.g. 12.4.0 (passed as JellyfinNugetVersion)
#   version e.g. 1.0.0.0 (defaults to the csproj Version)
#
# Output: build/artifacts/Release-<abi>.zip (+ .sha256)
#
# Packaging rules (learned on 12.4.0 live):
# - Never ship assemblies the server provides (Jellyfin.*, Newtonsoft.Json,
#   Microsoft.Data.Sqlite, SQLitePCLRaw.*) — duplicates break type identity.
# - Never ship native SQLite runtimes — Jellyfin's plugin loader scans
#   *.dll recursively and a native .dll kills plugin loading outright.
set -euo pipefail

ABI="${1:?usage: build/package.sh <abi> [version]}"
VERSION="${2:-}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/build/artifacts"
PUBLISH="$ROOT/build/publish-$ABI"

mkdir -p "$OUT"
rm -rf "$PUBLISH"

VERSION_ARGS=()
if [ -n "$VERSION" ]; then
  VERSION_ARGS=(-p:Version="$VERSION")
fi

cd "$ROOT/Jellyfin.Plugin.ForgeAudioSearch"
dotnet publish -c Release -p:JellyfinNugetVersion="$ABI" "${VERSION_ARGS[@]}" -o "$PUBLISH" --nologo

cd "$PUBLISH"

# Defensive pruning: anything the server provides must not ship.
rm -rf runtimes
rm -f Jellyfin.Controller.dll Jellyfin.Model.dll Jellyfin.Common.dll \
      Jellyfin.Data.dll Jellyfin.Database.Implementations.dll \
      Jellyfin.Extensions.dll Newtonsoft.Json.dll \
      Microsoft.Data.Sqlite.dll SQLitePCLRaw.*.dll

# Keep pdb for debugging? Release zips ship without it.
rm -f *.pdb

# meta.json is install-specific (imagePath is an absolute path written by
# Jellyfin during catalogue installs). Manual installs get a regenerated
# meta.json without imagePath on first boot.
rm -f meta.json

ZIP="$OUT/Release-$ABI.zip"
rm -f "$ZIP" "$ZIP.sha256"
zip -qr "$ZIP" .
(cd "$OUT" && shasum -a 256 "Release-$ABI.zip" > "Release-$ABI.zip.sha256")

echo "Built $ZIP"
unzip -l "$ZIP" | tail -n +4
