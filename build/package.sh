#!/usr/bin/env bash
# Builds the universal release zip for Forge Audio Search.
#
# The plugin is built against the LOWEST supported Jellyfin 12.x SDK and
# verified to load forward on newer 12.x servers (tested: 12.0.0-built
# plugin Active on 12.4.0 — the loader range-binds shared libraries).
# manifest.json lists the same zip under every supported 12.x targetAbi.
#
# Usage: build/package.sh <version>
#   version e.g. 1.0.0.0 (used for the zip name and assembly version)
#
# Output: build/artifacts/ForgeAudioSearch-<version>.zip (+ .sha256)
#
# Packaging rules (learned live on 12.4.0):
# - Never ship assemblies the server provides (Jellyfin.*, Newtonsoft.Json,
#   Microsoft.Data.Sqlite + SQLitePCLRaw.*) — duplicates break type identity.
# - Microsoft.Data.Sqlite is compiled against 10.0.11 (Jellyfin 12.0's pin,
#   the lowest in the supported range) and resolved from the server at
#   runtime — every 12.x server ships >= 10.0.11.
# - Never ship native runtimes — Jellyfin's plugin loader scans *.dll
#   recursively and a native .dll kills plugin loading outright.
set -euo pipefail

VERSION="${1:?usage: build/package.sh <version>}"

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="$ROOT/build/artifacts"
PUBLISH="$ROOT/build/publish-universal"

mkdir -p "$OUT"
rm -rf "$PUBLISH"

VERSION_ARGS=()
if [ -n "$VERSION" ]; then
  VERSION_ARGS=(-p:Version="$VERSION")
fi

cd "$ROOT/Jellyfin.Plugin.ForgeAudioSearch"
dotnet publish -c Release \
  -p:JellyfinNugetVersion=12.0.0 -p:SqliteNugetVersion=10.0.11 \
  "${VERSION_ARGS[@]}" -o "$PUBLISH" --nologo

cd "$PUBLISH"

# Defensive pruning:
# - Anything the server provides as a shared library must not ship
#   (Jellyfin.* / Newtonsoft.Json / Microsoft.Data.Sqlite + SQLitePCLRaw —
#   resolved from the server at runtime; reference versions must match
#   Jellyfin's pins exactly).
# - No native runtimes ship at all (SQLite resolves from the server).
rm -rf runtimes
rm -f Jellyfin.Controller.dll Jellyfin.Model.dll Jellyfin.Common.dll \
      Jellyfin.Data.dll Jellyfin.Database.Implementations.dll \
      Jellyfin.Extensions.dll Newtonsoft.Json.dll \
      Microsoft.Data.Sqlite.dll SQLitePCLRaw.*.dll

# Prune the same entries from deps.json so the loader never expects them
# inside the plugin folder.
python3 - << 'EOF'
import json

path = "Jellyfin.Plugin.ForgeAudioSearch.deps.json"
data = json.load(open(path))
prune = ("Microsoft.Data.Sqlite", "SQLitePCLRaw.bundle_e_sqlite3",
         "SQLitePCLRaw.lib.e_sqlite3", "SQLitePCLRaw.core",
         "SQLitePCLRaw.provider.e_sqlite3", "Newtonsoft.Json")

for target in data.get("targets", {}).values():
    for name in [n for n in target if n.split("/")[0] in prune]:
        del target[name]
    for entry in target.values():
        deps = entry.get("dependencies", {})
        for name in [n for n in deps if n.split("/")[0] in prune]:
            del deps[name]

for lib in [n for n in list(data.get("libraries", {})) if n.split("/")[0] in prune]:
    del data["libraries"][lib]

json.dump(data, open(path, "w"), indent=2)
EOF

# Keep pdb for debugging? Release zips ship without it.
rm -f *.pdb

# meta.json is install-specific (imagePath is an absolute path written by
# Jellyfin during catalogue installs). Manual installs get a regenerated
# meta.json without imagePath on first boot.
rm -f meta.json

ZIP_NAME="ForgeAudioSearch-$VERSION.zip"
ZIP="$OUT/$ZIP_NAME"
rm -f "$ZIP" "$ZIP.sha256"
zip -qr "$ZIP" .
(cd "$OUT" && shasum -a 256 "$ZIP_NAME" > "$ZIP_NAME.sha256")

echo "Built $ZIP"
unzip -l "$ZIP" | tail -n +4
