# Forge Audio Search

[![Release](https://img.shields.io/github/v/release/3rdof5/ForgeAudioSearch)](https://github.com/3rdof5/ForgeAudioSearch/releases)
[![License: GPLv3](https://img.shields.io/github/license/3rdof5/ForgeAudioSearch)](LICENSE)
[![Tests](https://img.shields.io/badge/tests-56%20passing-brightgreen)]()

![Forge Audio Search logo](art/logo.png)

A [Jellyfin](https://jellyfin.org) server plugin that indexes audio-stream
metadata for movies and TV episodes and provides a dedicated **Audio Codec
Search** page — find titles by the audio codecs in their tracks (TrueHD,
DTS-HD MA, E-AC-3, FLAC and more), including **Dolby Atmos** detection.

- **Target platform:** Jellyfin Server **12.x** (.NET 10) — one universal
  build, verified from 12.0 through 12.4
- **UI integration:** navigation entry via the
  [Plugin Pages](https://github.com/IAmParadox27/jellyfin-plugin-pages)
  plugin (and its
  [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation)
  prerequisite)
- **Storage:** SQLite index of every discovered audio stream (not just
  default tracks), with incremental updates
- **Matching semantics:** ANY/OR — an item matches if at least one track
  matches at least one selected codec; series results are aggregated from
  matching episodes ("N episodes match", never the whole series)

## Features

- **Full-library codec index** — every audio stream of every movie and
  episode, normalized into stable codec categories
- **Audio Codec Search page** — codec chips with live counts, content-type
  toggle, punctuation-insensitive title search ("spiderman" finds
  "Spider-Man"), language/channel filters, sorting, poster grid with
  matching-track badges, Load-more pagination
- **Series aware** — search TV shows by codec and see how many episodes
  match, with matching episode counts on each card
- **Atmos badges** — Dolby Atmos is detected from Jellyfin's spatial-audio
  metadata and shown on matching tracks
- **Per-user authorization** — search results and codec counts are scoped
  to the requesting user's library access, enforced server-side
- **Incremental indexing** — library changes update the index without a
  full scan; interrupted scans recover; admin-triggered full rebuild
- **Index visibility** — live scan progress on the page; index status and
  rebuild in an admin panel

## Requirements

| | |
|---|---|
| Jellyfin Server | 12.x (any 12.0–12.4 build) |
| .NET runtime | ships with Jellyfin 12 (10.x) |
| Plugin Pages | optional — provides the navigation entry for the search page; without it, indexing and the API still work |
| File Transformation | required by Plugin Pages |

## Installation

### Recommended: plugin repository

1. Dashboard → **Plugins → Repositories** → add:
   ```
   https://raw.githubusercontent.com/3rdof5/ForgeAudioSearch/main/manifest.json
   ```
2. Open the **Catalogue**, find **Forge Audio Search**, and install it.
3. Restart Jellyfin.

If you also use **Plugin Pages** (3.0.3.0+), the search page appears as
**Forge Audio Search** under the user menu (top-right in the Modern
layout).

### Manual

1. Download `ForgeAudioSearch-<version>.zip` from the
   [releases page](https://github.com/3rdof5/ForgeAudioSearch/releases).
2. Extract its contents into
   `<jellyfin-data>/plugins/ForgeAudioSearch_<version>/`
   (create the folder; on Docker, `<jellyfin-data>` is your mapped config
   folder, typically `…/appdata/jellyfin/data`).
3. Restart Jellyfin.

Note: manually installed plugins don't get a Dashboard logo (Jellyfin
writes that during repository installs) — everything else works the same.

## Platform support

| Platform | Status |
|---|---|
| Linux x64 / musl / arm64 (Docker, Unraid, native) | ✅ Verified |
| Windows | ⚠️ Expected to work (SQLite resolves from the server process); unverified — reports welcome |
| macOS | ⚠️ Expected to work; unverified — reports welcome |

## Usage

1. Wait for the initial index scan to complete (page shows live progress;
   ~8.5 min for a 38k-item library on a typical server).
2. Open **Forge Audio Search** from the user menu.
3. Select one or more codecs (ANY semantics — a title matches if any of its
   tracks has any selected codec), optionally filter by title, language,
   channel count, content type; sort and page results.
4. Click a result to open the normal Jellyfin details page.

Administrators additionally get the index status panel with a **Rebuild
index** action.

## Development

Build (requires the .NET 10 SDK; pinned per-repo by `global.json`):

```sh
dotnet build Jellyfin.Plugin.ForgeAudioSearch/Jellyfin.Plugin.ForgeAudioSearch.csproj
dotnet test  tests/Jellyfin.Plugin.ForgeAudioSearch.Tests/Jellyfin.Plugin.ForgeAudioSearch.Tests.csproj
```

Release packaging (universal zip, used by CI):

```sh
build/package.sh 1.1.0.0
```

Releases are cut by pushing a `v<version>` tag: CI builds the universal
zip, publishes a GitHub release, and updates the repository manifest.

Design documents and phase hand-off reports live in [`Docs/`](Docs/):
the original
[design specification](Docs/Jellyfin_Media_Format_Explorer_Design_Specification.md)
and the Phase 0–4 reports.

## License

[GPLv3](LICENSE) — as a compiled Jellyfin plugin, the binary links against
GPLv3-licensed Jellyfin assemblies and is therefore distributed under the
GPLv3, consistent with the official Jellyfin plugin template.
