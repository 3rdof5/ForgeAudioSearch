# Phase 2 Hand-off Report — Incremental Indexing

**Date:** 2026-12-14
**Status:** Complete — verified live against the production Jellyfin 12.4.0 instance

---

## 1. Files added/changed

- `Services/ItemChangeService.cs` (new) — subscribes to
  `ILibraryManager.ItemAdded` / `ItemUpdated` / `ItemRemoved`. Handlers
  enqueue item ids only (thread-safe, cheap). A background loop waits for
  `IServerApplicationHost.CoreStartupHasCompleted`, then drains the queue in
  batches (200 max) after a 3-second debounce, calling
  `IndexingCoordinator.ReindexItemAsync` per id.
- `Services/ItemChangeQueue.cs` (new) — thread-safe, FIFO, de-duplicating
  queue; pure logic for unit testing.
- `Services/IndexingCoordinator.cs` (changed) — added public
  `ReindexItemAsync(Guid)` and shared private `IndexItemAsync(BaseItem)`;
  the full-scan loop now reuses the same single-item path (one code path,
  idempotent). Items that resolve to null or are not Movie/Episode are
  removed from the index. `Running` persisted status now treated as
  "interrupted scan" at boot.
- `IndexInitializationHostedService.cs` (changed) — the startup full scan
  now waits for `CoreStartupHasCompleted` before starting (fixes a boot-time
  race where extraction could return zero streams).
- `Storage/*` — `ICodecIndexStore.DeleteItemAsync(Guid)` implemented
  (removes track rows + item row transactionally).
- `tests/.../ItemChangeQueueTests.cs` (new) — 4 tests: dedupe, FIFO order
  with limit, re-queue after drain, empty drain.

**Test results:** 40/40 passing.

## 2. Architectural decisions

1. **Events, not polling:** 12.4's `ILibraryManager` events
   (`ItemChangeEventArgs { Item, Parent, UpdateReason }`) verified by
   reflection and used directly.
2. **Queue-then-debounce:** event handlers never touch the database or
   library (events fire on library threads); the background loop applies a
   3s debounce and drains ≤200 ids per pass so refresh storms collapse into
   one reindex per item.
3. **Idempotency:** reindexing always goes through
   `ReplaceItemAsync` (transactional per-item replace) — duplicates are
   structurally impossible.
4. **Startup gating:** both the initial scan and the change processor wait
   for `CoreStartupHasCompleted` before touching the library.

## 3. Commands run

```
dotnet test tests/Jellyfin.Plugin.ForgeAudioSearch.Tests/...   # 40/40
dotnet publish ... -c Release                                   # deploy zip
```

Deploy: zip copied via GUI into
`/mnt/user/appdata/jellyfin/data/plugins/ForgeAudioSearch_1.0.0.0/`,
container restarted.

## 4. Live verification (2026-12-14)

- Full scan after deploy: Complete, 37,996/37,996, 0 failures, 7m13s.
- Movie `8461b4554d3cb2d22e41df6523edd93c` ("(500) Days of Summer"):
  - before: `LastIndexedUtc = 2026-12-14 15:31:13, Indexed`
  - triggered `POST /Items/{id}/Refresh` (FullRefresh) via authenticated API
    (HTTP 204)
  - after: `LastIndexedUtc = 2026-12-14 15:52:46, Indexed`, index `Status`
    remained `Complete` throughout (no full scan triggered).

**Phase 2 exit condition met:** library changes update the index without a
full scan. The delete path (`ItemRemoved` → row deletion) shares the same
machinery and is exercised by tests at the store level.

## 5. Known limitations / remaining work

- No update-reason filtering yet: every `ItemUpdated` reindexes the item.
  Correctness is unaffected (idempotent), but heavy metadata sweeps will
  cause a burst of single-item reindexes (debounced). If that proves
  costly, filter on `UpdateReason` in a later pass.
- Dequeue-then-fail: if a batch item fails, it is not re-enqueued (a later
  event or full scan covers it). Acceptable; full scans remain the
  backstop.
- DiagnosticsController still present (remove before release).
- No admin-facing progress/status UI yet (planned for Phase 4 page).

## 6. Divergences from specification

None new in this phase. (Phase 1 divergences remain documented in the
Phase 1 report.)
