# Phase 3 Hand-off Report — Search API

**Date:** 2026-12-14
**Status:** Complete — verified live against the production Jellyfin 12.4.0 instance

---

## 1. Files added/changed

- `Services/SearchService.cs` (new) — codec search orchestration:
  index-side codec/language/channel matching combined with library-side
  authorization (`InternalItemsQuery.User`), title/year filters, sorting,
  and pagination; series aggregation from episode records; per-user scoped
  codec catalog.
- `Controllers/CodecSearchController.cs` (new) — `GET /ForgeAudioSearch/Codecs`
  and `GET /ForgeAudioSearch/Items` with query binding, validation, and
  400 on invalid requests.
- `Models/CodecSearchModels.cs`, `Models/CodecSearchRequest.cs` (new) —
  request/response contracts (`MatchingTrack`, `CodecSearchItem`,
  `CodecSearchResponse`, `CodecCatalogResponse`).
- `Storage/*` (changed) — `GetMatchingItemIdsAsync` gained language/channel
  filters; new `GetEpisodeCountsBySeriesAsync` (episode counts per series
  via `IndexedItems.ParentId` join), `GetTracksForItemsAsync`, and
  `GetCodecCountsAsync(itemIdsFilter)` (temp-table scoping for per-user
  counts).
- `.csproj` — added `Jellyfin.Database.Implementations` 12.4.0 (SortOrder
  enum; ExcludeAssets=runtime).
- Tests: +5 store tests (language/channel filters, series aggregation,
  tracks-for-items, scoped counts). **44/44 passing.**

## 2. Architectural decisions

1. **Authorization:** every request resolves `AuthorizationInfo` via
   `IAuthorizationContext`. Real users → `InternalItemsQuery.User` set on
   all library queries (Jellyfin enforces item visibility server-side, and
   `TotalRecordCount` reflects post-authorization totals). API keys
   (`User == null`) = administrator/full scope, matching Jellyfin's own
   semantics for API keys.
2. **Per-user codec counts:** the catalog restricts counts to the user's
   accessible movie+episode ids (temp table; same chunking approach as the
   purge). Empty scope ⇒ zero counts (no leakage).
3. **Single-type requests use query-level pagination** (efficient); the
   combined Movie+Series request merges both (query returns both sets
   unpaginated, global sort + page in memory). Perf follow-up noted.
4. **Series matching:** `matchingEpisodeCount` counts distinct episodes
   with ≥1 matching track (ANY semantics across episodes) — never claims
   the whole series (spec §5.6).
5. Empty codec selection → 400 (spec §6.2 prefers validation error).

## 3. Verified API facts (12.4.0)

- `InternalItemsQuery`: `User`, `ItemIds` (Guid[]), `SearchTerm`,
  `Years` (int[]), `Limit`/`StartIndex`, `OrderBy` as
  `(ItemSortBy, SortOrder)` tuples — `SortOrder` is
  `Jellyfin.Database.Implementations.Enums.SortOrder`.
- `ILibraryManager.GetItemsResult` / `GetItemIds` are **synchronous**.
- `IAuthorizationContext.GetAuthorizationInfo(HttpContext)` →
  `AuthorizationInfo { UserId, User, IsApiKey, ... }`.

## 4. Commands run

```
dotnet test ...   # 44/44
dotnet publish -c Release   # deploy zip
```

## 5. Live verification (2026-12-14, API key = admin scope)

- `GET /ForgeAudioSearch/Codecs` → 14 codecs with counts (full scope),
  `IndexStatus` present.
- `GET /ForgeAudioSearch/Items?codecs=truehd&limit=3` → 562 total TrueHD
  movies; correct matching tracks (language/channel) per item.
- `GET /ForgeAudioSearch/Items?codecs=dts-hd-ma&includeItemTypes=Series`
  → 133 series, e.g. "The Walking Dead: Daryl Dixon" with
  `MatchingEpisodeCount: 13`; sorted by year desc correctly (2026 first).
- `?codecs=truehd,dts-hd-ma&searchTerm=1917` → exactly 1 result (ANY
  semantics + title filter).
- Pagination: `startIndex=560&limit=3` → 2 items returned at the boundary
  ('Zombieland', 'Zootopia'), `TotalRecordCount` unchanged (562).

**Phase 3 exit condition met:** authenticated API requests return correct
results for movies and series.

## 6. Known limitations / remaining work

- Per-user authorization verified at unit level and by construction;
  live multi-user check deferred to the Phase 4 page test (needs a
  non-admin account).
- Combined Movie+Series search fetches both full sets (no query-level
  pagination). Acceptable for v1; optimize if profiled slow.
- `sortBy=datecreated` in the merged (Both) branch falls back to name
  ordering (item dates not loaded in merged flow).
- Artwork: the search response intentionally returns minimal fields
  (itemId/name/year) — the page will render artwork via Jellyfin's normal
  image endpoints (spec §6.2: avoid duplicating item metadata).

## 7. Divergences from specification

- Endpoint paths are `/ForgeAudioSearch/...` (project rename, Phase 0).
- `language` filter is a single exact value per request (spec listed
  "languages" plural; multi-language OR can be added if needed).
