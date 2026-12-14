# Phase 4 Hand-off Report — Audio Codec Search Page

**Date:** 2026-12-14
**Status:** Complete — verified live on the production Jellyfin 12.4.0 instance

---

## 1. Files added/changed

- `Web/audio-codec-search.html`, `.css`, `.js` — the full search page
  (replacing the Phase 0 placeholder): codec chips with counts, content
  toggle (Movies / TV / Both), debounced title search, language + channel
  filters, sort/order, poster-grid results with matching-track badges and
  series episode-count badges, Load-more pagination, admin panel (index
  status, live progress, Rebuild), and all spec §3.4 UX states.
- `Controllers/ForgeAudioSearchController.cs` — page + assets served from
  the plugin (HTML authenticated; css/js/logo anonymous static assets);
  **file-first asset serving** (plugin-folder files override embedded
  resources → page tweaks need no restart); HTML shell cache-busts asset
  URLs with the assembly version.
- `Services/PluginPagesRegistrationService.cs` — DisplayText now
  "Forge Audio Search".
- `Services/AudioStreamExtractor.cs`, `Storage/*`, `Models/*` — spatial
  audio support: `AudioSpatialFormat` enum → `SpatialFormat` column
  (schema v2, migration from v1), surfaced in `MatchingTrack`.
- `Web` badge rendering for Atmos/DTS:X.
- `Tests` — +12 (normalization bridging, spatial roundtrip, v1→v2
  migration regression). **56/56 passing.**
- Logo: `art/logo.svg` (hand-built in the Forge family style: navy
  rounded-square, glass magnifier with amber equalizer bars, brand
  sparkle; re-rendered via librsvg after qlmanage artifacts).
- `meta.json` shipped **only for this dev install** (absolute `imagePath`
  so the Dashboard logo survives deploys). Not for public packaging.

## 2. Key fixes and decisions

1. **Newtonsoft duplicate-assembly bug (page registration vanished):**
   shipping `Newtonsoft.Json.dll` created a second `JObject` type identity;
   Plugin Pages binds `RegisterPage` to the server's instance →
   "JObject cannot be converted to JObject". Fixed with
   `ExcludeAssets=runtime`. **Rule: never ship assemblies the server
   provides.**
2. **Schema version bump forgotten** → `SpatialFormat` migration never ran
   on the live v1 database → every /Items search 500'd
   ("no such column"). Fixed; regression test creates a genuine v1 DB and
   verifies migration + roundtrip. Init failures are now logged and
   reflected in index status.
3. **Title search fast-path/fallback:** normalized in-memory matching
   ("spiderman" ↔ "Spider-Man") is capped (20k) and only runs when the
   library's literal contains-search finds nothing — the first attempt
   timed out loading ~29k items per keystroke.
4. **Cache-busting:** page assets carry `?v=<assembly version>`;
   previously stale browser-cached JS silently disabled new features.
5. **DTS:X deliberately not surfaced:** `AudioSpatialFormat` is reliably
   populated for DolbyAtmos (583 tracks in-library) but never for DTS:X
   (0/1,842). Spec §5.3 rule followed: no profile-string guessing.

## 3. Live verification (2026-12-14)

- Navigation: user menu (Modern layout) shows "Forge Audio Search" ✓
- Page: logo header, filter bar, chips with counts, admin panel ✓
- Live progress bar during scan ("Building index — X / Y (N%)"), polls
  every 3s, disappears on completion, chip counts auto-refresh ✓
- "spiderman" → 5 Spider-Man movies with **"Dolby TrueHD · Atmos · 7.1"**
  badges ✓
- Details navigation via parent hash routes (earlier verified) ✓
- Dashboard plugin logo via shipped meta.json `imagePath` ✓ (also proves
  the absolute-path meta.json boots cleanly — the earlier startup failure
  was the relative path)

## 4. Known limitations / remaining work

- **Multi-user permission test** pending (needs a non-admin login;
  unit-level + by-construction coverage exists).
- **Mobile-width check** pending (CSS is responsive; unverified visually).
- Badge text can overflow narrow cards (cosmetic; needs ellipsis polish).
- Merged (Movies & TV) search loads full sets per request — fine at
  current scale, noted as perf follow-up.
- `DiagnosticsController` still present (remove before release).
- Page JS re-reads `state.allCodecsLoaded` before refreshing counts —
  counts only refresh after a completed scan when the page was open during
  the scan (works; reload is also fine).

## 5. Commands run

```
dotnet test ...   # 56/56
dotnet publish -c Release   # deploy zip (logo.png + meta.json + Web assets as files)
```

## 6. Divergences from specification

- Navigation label is "Forge Audio Search" (user decision; spec §3.1
  proposed "Audio Codec Search" — kept as the page subtitle/description).
- Atmos badge added as a track annotation (spec listed Atmos nowhere;
  user-requested, driven by reliable enum metadata).
- Page assets served with file-first override (spec didn't address
  iteration workflow).
