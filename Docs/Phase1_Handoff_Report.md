# Phase 1 Hand-off Report — Index Core

**Date:** 2026-12-14
**Status:** Complete — verified against the production Jellyfin 12.4.0 instance

---

## 1. Files added/changed

- `Services/CodecNormaliser.cs` — alias table per spec §5.3, DTS profile
  disambiguation (MA/HRA/core), unknown retention.
- `Storage/ICodecIndexStore.cs` — store contract (+ `IndexedItemRecord`,
  `CodecCount`, `IndexMetadata` models).
- `Storage/SqliteCodecIndexStore.cs` — Microsoft.Data.Sqlite 10.0.16,
  parameterized SQL, WAL, per-item transactions, PRAGMA `user_version`
  migrations, chunked temp-table purge.
- `Services/AudioStreamExtractor.cs` — extraction via
  `IMediaSourceManager.GetStaticMediaSources` (no FFmpeg/probing).
- `Services/IndexingCoordinator.cs` — paged full scan
  (`InternalItemsQuery` + `GetItemsResult`, page size 500), non-overlapping
  runs, per-item failure recording, stale-row purge on completion.
- `IndexInitializationHostedService.cs` — kicks the scan off at startup
  without blocking boot.
- `Controllers/IndexController.cs` — `GET /ForgeAudioSearch/IndexStatus`,
  admin-only `POST /ForgeAudioSearch/Reindex` (RequiresElevation).
- `Controllers/DiagnosticsController.cs` — **temporary** bring-up
  diagnostics (row counts, sample tracks, per-item media-source API probes);
  to be removed before release.
- `tests/Jellyfin.Plugin.ForgeAudioSearch.Tests/` — 36 tests: 26 normalizer
  alias cases + 10 store integration tests (temp-file SQLite).

## 2. Architectural decisions

1. **SQLite via `Microsoft.Data.Sqlite` 10.0.16** shipped in the plugin
   folder, with the SQLitePCLRaw `libe_sqlite3` native for linux-x64 only.
   Jellyfin's plugin loader scans `*.dll` files — the full
   `runtimes/win-x64/native/e_sqlite3.dll` from the default publish output
   caused `BadImageFormatException` and **disabled the plugin**. Only
   `.so` natives are shipped.
2. **DB location:** `applicationPaths.DataPath/ForgeAudioSearch/audio-codec-index.db`
   (12.4's `IApplicationPaths` has no `PluginDataPath`).
3. **IDs stored as TEXT (hex "N" format)**; GUIDs round-trip exactly.
4. **ANY-match query** (`GetMatchingItemIdsAsync`) implemented now so Phase 3
   builds on a tested contract.
5. **IndexedItems.ParentId added** (series id for episodes) to avoid N+1
   lookups in Phase 3 series aggregation. Divergence from spec §5.4
   (documented, additive only).
6. **Full-scan purge at completion** removes rows for deleted items; an
   interrupted scan leaves stale rows (known limitation → Phase 2).

## 3. Bugs found and fixed during bring-up

- **Purge chunking bug:** per-chunk `NOT IN` deletes removed rows belonging
  to items in other chunks, wiping nearly the whole index at scan end.
  Fixed by staging retained ids in a `TEMP TABLE` and deleting against the
  full set. Regression test added (950 retained + 5 stale across chunks).
- **Plugin loader vs native .dll:** `runtimes/win-x64/native/e_sqlite3.dll`
  in the plugin folder is picked up by Jellyfin's `*.dll` scan and crashes
  loading. Deploy packages now prune all non-Linux natives.
- **Deploy zip should be built from `dotnet publish`**, not `bin` output
  (package runtime assets only land in publish output).

## 4. Verified API facts (12.4.0)

- `MediaStream`: `Type`, `Codec`, `Profile`, `CodecTag`, `Language`,
  `Channels`, `ChannelLayout`, `IsDefault`, `IsExternal`, `Index`,
  `AudioSpatialFormat`. **No `MediaSourceId` on `MediaStream`.**
- `MediaSourceInfo` lives in **`MediaBrowser.Model.Dto`** (moved from
  `MediaBrowser.Model.Entities`).
- `ILibraryManager.GetItemsResult(InternalItemsQuery)` with
  `IncludeItemTypes: BaseItemKind[]` (`Jellyfin.Data.Enums`); `Episode.SeriesId`
  for parent resolution.
- `IMediaSourceManager.GetStaticMediaSources(item, enablePathSubstitution, user)`
  returns fully-populated sources post-startup (verified identical to
  `GetMediaStreams(itemId)` on live items).

## 5. Commands run

```
dotnet test tests/Jellyfin.Plugin.ForgeAudioSearch.Tests/...   # 36/36 passing
dotnet publish Jellyfin.Plugin.ForgeAudioSearch/... -c Release  # deploy zip
```

Deploy: zip contents copied to
`/mnt/user/appdata/jellyfin/data/plugins/ForgeAudioSearch_1.0.0.0/`,
container restarted, startup scan ran to completion.

## 6. Live results (production library, 2026-12-14)

- 37,996 items (movies + episodes), 0 failures, ~8.5 min scan.
- Codec counts (distinct items): eac3 17,162 / ac3 7,720 / aac 5,940 /
  dts-hd-ma 5,119 / dts 1,842 / truehd 1,121 / **mp3 604** / flac 321 /
  dts-hd-hra 36 / opus 32 / pcm 13 / wmapro 4 / mp2 3 / **unknown 0**.
- Real-library fixtures (`mp3`, `wmapro`, `mp2`) folded into the alias
  table; `wmav1`/`wmav2` → "WMA" added defensively.

## 7. Known limitations / remaining work

- Initial scan starts immediately at boot; observed one boot where
  extraction returned no streams (self-recovered on the next scan). Phase 2
  should gate the startup scan on server-ready and/or add a sanity check
  (0 tracks + >0 items ⇒ re-run or warn).
- No incremental indexing yet (Phase 2): add/update/delete event handling,
  interrupted-scan resume, stale-row cleanup on partial scans.
- `DiagnosticsController` is temporary and must be removed before release.
- No `MetadataFingerprint` change detection (spec §5.4) — incremental
  reindexing in Phase 2 will replace per-item on every change instead.

## 8. Divergences from specification

| Spec | Reality | Action |
|---|---|---|
| §5.4 `IndexedItems` has `MetadataFingerprint` | Not available/needed for v1; per-item replace on every change | Documented; revisit if perf requires |
| §5.4 no parent id on `IndexedItems` | `ParentId` (series id) added | Additive, enables series aggregation |
| §6.3 proposed `/AudioCodecFilters/...` routes | `/ForgeAudioSearch/...` | Project rename decision (Phase 0) |
