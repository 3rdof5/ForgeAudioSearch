# Phase 5 Hand-off Report — Packaging, Release & Repository

**Date:** 2026-12-14
**Status:** Complete — v1.1.0 released via the pipeline and installed through
the Jellyfin catalogue on the production server

---

## 1. What was built

- `build/package.sh` — universal release packaging (single zip, no ABI
  matrix; see §2), prune rules, checksum output.
- `build/update-manifest.py` — regenerates the repository manifest entries
  for a release (one entry per supported 12.x `targetAbi`, MD5 checksum).
- `.github/workflows/release.yml` — tag push (`v*`) → build → GitHub
  release (idempotent upload) → manifest update → commit to `main`
  (with detached-HEAD fix: `git push origin HEAD:main`).
- `.github/workflows/ci.yml` — build + 56 tests on every pull request and
  main push.
- `manifest.json` — repository manifest for Dashboard → Plugins →
  Repositories (Jellyfin's expected format: **array of plugin entries**;
  imageUrl → logo; versions → one per ABI).
- `build.yaml` — official-style plugin metadata.
- `README.md` — full install (repository + manual), platform matrix,
  usage, development, license notes.
- Repository hardening: `main` protected (no force-push, no deletion,
  linear history), Actions enabled, `ci.yml` runs on PRs. (Fork-PR
  approval-gating is a UI toggle if wanted; default fork-PR workflows
  already run secret-less/read-only.)

## 2. The universal-build discovery (and what it replaced)

The original plan was per-ABI builds (12.0.0–12.4.0, matching each
server's pinned `Microsoft.Data.Sqlite`). An experiment — deploying the
**12.0.0-built zip on the 12.4.0 production server** — showed the plugin
loads **Active** and works: Jellyfin's loader **range-binds shared
libraries**, accepting references *lower* than the server's runtime
version (but rejecting *higher* — the earlier "incompatible shared
library" failure was exactly that: referencing MS.Data.Sqlite 10.0.16
against the server's 10.0.14).

Consequently:

- One zip built against the lowest SDK (12.0.0 / MS.Data.Sqlite 10.0.11)
  serves every 12.x server.
- `manifest.json` lists the same zip under each supported ABI so every
  12.x catalogue offers it.
- New 12.x releases only need a forward-load verification and a new
  manifest entry.

## 3. Packaging rules (each learned the hard way)

1. **Never ship assemblies the server provides.** Shipping
   `Newtonsoft.Json.dll` broke Plugin Pages registration ("JObject cannot
   be converted to JObject" — two type identities). `ExcludeAssets=runtime`
   + server resolution is the pattern.
2. **Shared-library reference versions must not exceed the server's.**
   Higher refs are rejected by the loader; equal or lower bind fine.
3. **Never ship native `*.dll` under the plugin folder.** Jellyfin's
   loader scans `*.dll` recursively; a native `.dll` kills plugin loading
   (BadImageFormat → "Disabling plugin"). Ship `.so`/`.dylib` only — or,
   as now, resolve SQLite entirely from the server.
4. **Repository manifests are an array** of plugin entries (single object
   → catalogue shows nothing).
5. **Manifest checksums are MD5** of the zip (SHA256 → "error occurred
   while installing").
6. **Do not ship `meta.json`** — `imagePath` is written by Jellyfin during
   catalogue installs (absolute path); a hand-made relative path aborts
   server startup.
7. **Page assets must cache-bust** (`?v=<assembly version>` in the HTML)
   — stale browser JS silently disables new features after deploys.

## 4. Release history

- **v1.0.0** — first pipeline release (checksum format bug fixed post-hoc).
- **v1.1.0** — released cleanly by the pipeline: universal zip
  (`ForgeAudioSearch-1.1.0.0.zip`, MD5 `9cdda3c5…`), manifest entries for
  12.0–12.4, installed via **Catalogue** on the production server with the
  Dashboard logo and Jellyfin-written `meta.json`. Folder:
  `ForgeAudioSearch_1.1.0.0/`.
- **v1.1.1** — badge overflow polish (ellipsis). First **catalogue
  update** performed end-to-end (Update click → restart → new assets
  picked up via cache-busting). Release CI: one remaining fix (missing
  tag argument in the manifest step) — flow verified, manifest entries
  live.

## 5. Live verification (2026-12-14)

- Repository added → Catalogue shows the plugin with logo, description,
  five ABI entries.
- Catalogue install → 1.1.0.0 **Active**, logo on the Dashboard card
  (server-side image fetch + Jellyfin-written meta.json).
- Plugin Pages menu entry present; all previously verified functionality
  unchanged (search, Atmos badges, authorization, incremental indexing).

## 6. Known limitations / remaining work

- Windows/macOS installs: expected to work (SQLite resolves from the
  server process) but unverified — documented in the README, feedback
  requested in releases.
- Mobile-width check of the search page still pending (responsive CSS in
  place, not visually verified).
- Badge text can overflow narrow cards (cosmetic).
- Merged Movies&TV search loads full sets (fine at current scale).
- Fork-PR approval gating is a manual UI toggle if desired.
- `forge-audio-search-deploy.zip` removed from the repo (superseded by
  `build/package.sh` + releases).

## 7. Commands run

```
gh repo edit --visibility public
build/package.sh 1.1.0.0
git tag v1.1.0 && git push origin v1.1.0   # CI: build → release → manifest
```

## 8. Divergences from specification

- Version line jumped 1.0.0 → 1.1.0 during bring-up (v1.0.0 had a
  checksum-format bug; fixed release was v1.1.0).
- Universal single zip instead of per-ABI matrix — an upgrade over the
  spec's plan, backed by the range-binding experiment.
- Repository/rebrand naming per user decisions (ForgeAudioSearch,
  "Forge Audio Search").
