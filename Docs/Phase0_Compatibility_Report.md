# Phase 0 Compatibility Report — Jellyfin Media Format Explorer

**Date:** 2026-12-14
**Status:** Complete — desktop investigation **and** runtime spike both done
**Scope:** Verification of the open compatibility questions in
`Jellyfin_Media_Format_Explorer_Design_Specification.md` §14 (risks) and §15
(first agent task).

---

## 1. Verdict

The proposed architecture is viable on Jellyfin 12 as currently released. All
three version-critical dependencies have been verified at the manifest /
package level:

| Dependency                          | Verified version            | Jellyfin 12 support            | Confidence       |
| ----------------------------------- | --------------------------- | ------------------------------ | ---------------- |
| Jellyfin Server (target)            | **12.4** (stable, latest)   | .NET 10, released 2026-10-26   | Verified (release notes) |
| `Jellyfin.Controller` / `Jellyfin.Model` SDK packages | **12.4.0** (NuGet)          | Published for every 12.x        | Verified (NuGet index)   |
| Plugin Pages (IAmParadox27)         | **3.0.3.0**                 | Explicit `targetAbi` 12.0.0 → 12.4.0 | Verified (manifest) |
| File Transformation (prerequisite)  | **3.0.3.0**                 | Explicit `targetAbi` 12.0.0 → 12.4.0 | Verified (manifest) |

The spec's two highest risks — "Plugin Pages Jellyfin 12 support" and "Jellyfin
12 SDK and ABI details" — are **resolved by evidence**, not assumption:

1. Plugin Pages' manifest publishes the same plugin version (3.0.3.0) with
   per-ABI assets for 10.11.11 and 12.0.0 through 12.4.0, so the "strictly one
   version compatible" model is satisfied for the current server release.
2. Official SDK NuGet packages (`Jellyfin.Controller`, `Jellyfin.Model`) are
   published up to 12.4.0, matching the server version — the version-match rule
   in the official plugin template README can be followed exactly.

---

## 2. Jellyfin 12 facts relevant to this plugin

- **12.0** released 2026-09-08; current stable is **12.4** (2026-10-26).
  12.x is a bugfix series on one ABI; plugins target a specific `targetAbi`.
- Server targets **.NET 10** (12.4 builds on 10.0.14). Plugins must be
  rebuilt/retargeted; 10.11-built plugins do not load.
- Notable removed/changed plugin-facing APIs in 12.0 (from release notes):
  `ISearchEngine` → `ISearchManager`, removal of `IAuthenticationProvider.HasPassword`,
  changes to parts of `IItemRepository` and `IUserManager`. None of these are
  on this plugin's critical path, but they confirm that property/method names
  must be taken from 12.4 assemblies, not older docs.
- New extensibility in 12.x that may be relevant later (not in scope for v1):
  plugins can extend search results and provide similarity/recommendation data.
- Legacy `/emby/` and `/mediabrowser/` routes are removed; the custom page must
  use current API paths.

---

## 3. Plugin Pages integration (v3 payload)

The README documents the v3 registration payload (3.0.0.0+):

```json
{
  "id": "media-format-explorer-audio",
  "url": "audio-codec-search.html",
  "displayText": "Audio Codec Search",
  "icon": "audio-lines",
  "isEnabledAssembly": "...", "isEnabledClass": "...", "isEnabledMethod": "..."
}
```

Registered via reflection against `PluginInterface.RegisterPage`, removed with
`PluginInterface.RemovePage(string id)`. A working reference implementation
exists at
`jellyfin-plugin-home-sections/src/Jellyfin.Plugin.HomeScreenSections/Services/StartupService.cs`
(lines ~120–135), which is the pattern to mirror in
`PluginPagesRegistrationService`.

Remaining integration unknowns (require the Phase 0 spike on a running server,
cannot be settled from documentation):

- Exact assembly/namespace names for reflection at runtime on 12.4.
- How page assets (HTML/CSS/JS) are resolved and served, and whether
  File Transformation is involved in asset loading at page render time.
- Whether registration is safe at plugin startup on 12.4 and how to
  unregister on shutdown.
- Authenticated request context available to the custom page in both the
  Legacy and the now-default **Modern** web layout (12.0 made Modern the
  default; the Plugin Pages navigation entry must appear in it).

---

## 4. Local environment blocker

`dotnet` is **not installed** on this machine (`dotnet --version` → command not
found). Building even the minimal plugin requires:

- **.NET 10 SDK** (matching the Jellyfin 12.4 target).
- Optionally the dotnet new plugin template from
  `jellyfin/jellyfin-plugin-template` (`dotnet-template/content`).

Note: the template's README is stale in places (it still mentions net8.0/net9.0
and `10.11.5` package versions in prose); the authoritative reference is the
template's actual project files plus the 12.4.0 NuGet packages.

---

## 5. Updated risk table

| Spec §14 risk                          | Status   | Evidence / action |
| -------------------------------------- | -------- | ----------------- |
| Jellyfin 12 SDK and ABI details        | Largely resolved | SDK packages 12.4.0 exist; remaining: compile a minimal plugin against them |
| Plugin Pages Jellyfin 12 support       | Resolved | Manifest: 3.0.3.0 with targetAbi 12.0.0–12.4.0 |
| File Transformation compatibility      | Resolved | Manifest: 3.0.3.0 with targetAbi 12.0.0–12.4.0 |
| Page asset routing                     | Open     | Inspect Plugin Pages source + test on running 12.4 server |
| Authenticated page requests            | Open     | Spike page + API call with real session |
| Stream metadata completeness (DTS:X etc.) | Open by design | Collect real fixtures during Phase 1 |
| Series parent relationships            | Open     | Verify episode → series lookup in 12.4 assemblies |
| Library permissions                    | Open     | Standard `ILibraryManager`/user-item authorization check; test in Phase 3 |
| Large libraries                        | Deferred | Per spec §11: measure after correctness |

---

## 6. Recommended next steps

1. Install the .NET 10 SDK locally.
2. Scaffold `Jellyfin.Plugin.ForgeAudioSearch` from the official template,
   referencing `Jellyfin.Controller` / `Jellyfin.Model` **12.4.0** with
   `ExcludeAssets=runtime`, `net10.0` target. Confirm it compiles.
3. Stand up a Jellyfin 12.4 test server (Docker is the fastest path) with:
   - File Transformation 3.0.3.0
   - Plugin Pages 3.0.3.0
   - the placeholder plugin
4. Register a placeholder page via the v3 payload and verify it opens in the
   Modern layout; confirm the authenticated session reaches a plugin endpoint.
5. Record build output and results, then proceed to Phase 1.

---

## 7. Build spike results (Phase 0, first pass)

**Date:** 2026-12-14

- Installed .NET **10.0.405** SDK (Homebrew `dotnet-sdk@10`); SDK pinned per-repo
  via `global.json` (`rollForward: latestFeature`). An unrelated SDK 11.0.101
  remains installed globally but is not selected inside this repository.
- Scaffolded `Jellyfin.Plugin.ForgeAudioSearch` targeting `net10.0`,
  referencing `Jellyfin.Controller` / `Jellyfin.Model` **12.4.0** with
  `ExcludeAssets=runtime`.

**Commands:**
```
dotnet build Jellyfin.Plugin.ForgeAudioSearch/Jellyfin.Plugin.ForgeAudioSearch.csproj
dotnet --version   # inside repo → 10.0.405
```

**Result:** Build succeeded, 0 warnings, 0 errors. Output:
`bin/Debug/net10.0/Jellyfin.Plugin.ForgeAudioSearch.dll` (+ pdb, deps.json).

> Note: the scaffold was initially created as `Jellyfin.Plugin.MediaFormatExplorer`
> (the spec's §1 "working project name") and was renamed to
> `Jellyfin.Plugin.ForgeAudioSearch` to match the repository/project name.
> Plugin GUID: `6BC6F03A-8073-4D60-94E5-80A5B92D282D`.

**API discoveries (12.x, verified against package XML docs):**
- The NuGet packages are named `Jellyfin.Controller`/`Jellyfin.Model`, but the
  assemblies inside are `MediaBrowser.Controller.dll`/`MediaBrowser.Model.dll`.
- `IPluginServiceRegistrator` **moved** from `MediaBrowser.Common.Plugins`
  (10.x location) to `MediaBrowser.Controller.Plugins`.
- Its method signature is now
  `RegisterServices(IServiceCollection, MediaBrowser.Controller.IServerApplicationHost)`
  — an `IServerApplicationHost` parameter was added.
- `BasePlugin<T>` remains in `MediaBrowser.Common.Plugins` (Jellyfin.Common
  package, transitively referenced) with ctor
  `(MediaBrowser.Common.Configuration.IApplicationPaths,
  MediaBrowser.Model.Serialization.IXmlSerializer)` — unchanged.
- A stub `IPluginServiceRegistrator` and a `[Authorize]`ed status controller
  (`GET /MediaFormatExplorer/Status`) are included in the spike.

**Remaining Phase 0 work (requires a running server):** deploy the DLL to a
Jellyfin 12.4 test instance with File Transformation + Plugin Pages 3.0.3.0,
confirm the plugin loads and the status endpoint answers for an authenticated
session, then register a placeholder page via the v3 payload.

### 7.1 Runtime spike results (2026-12-14)

Deployed to the user's production Jellyfin **12.4.0** instance (Unraid,
`appdata/jellyfin/data/plugins/ForgeAudioSearch_1.0.0.0/Jellyfin.Plugin.ForgeAudioSearch.dll`,
container restart required). Verified from the dev machine:

- `GET /ForgeAudioSearch/Status` → **HTTP 401** unauthenticated (controller
  routed, authorization enforced as designed).
- Same endpoint with an API key → **HTTP 200**, body:
  `{"plugin":"Forge Audio Search","phase":"Phase 0 spike","authenticated":true}`.
- `GET /Plugins` lists **Forge Audio Search 1.0.0.0** as loaded.

**Plugin Pages registration verified end-to-end:**

- `GET /PluginPages/User` returns the registered page:
  `forge-audio-search` → `/ForgeAudioSearch/audio-codec-search`,
  display text "Audio Codec Search", icon `graphic_eq`.
- Registration happens automatically at startup via
  `PageRegistrationHostedService` (no manual call needed; Plugin Pages'
  assembly is loaded before hosted services start).
- In the Jellyfin Web **Modern** layout, the page opens from the **user menu
  (top-right avatar), not the hamburger drawer** — Plugin Pages 3.0.3.0
  injects a "Plugin Settings" section there. Documented for Phase 4.
- The wrapper loads plugin URLs via an authenticated `ApiClient.ajax` call
  and injects the HTML into the web shell; unauthenticated direct access to
  the page URL correctly returns 401.
- The placeholder page resolved the session through the host client's
  `ApiClient` and displayed the authenticated username.

**Phase 0 exit conditions: met.** (The Dashboard's "error getting plugin
details from the repository" warning is expected until Phase 5 packaging
publishes a manifest.)

---

## 8. Sources

- Jellyfin 12.0 release notes:
  https://github.com/jellyfin/jellyfin/releases/tag/v12.0
- Jellyfin 12.0 announcement: https://jellyfin.org/posts/jellyfin-release-12.0
- Jellyfin 12.4 release: https://github.com/jellyfin/jellyfin/releases/tag/v12.4
- SDK packages on NuGet: https://api.nuget.org/v3-flatcontainer/jellyfin.controller/index.json
- Plugin Pages: https://github.com/IAmParadox27/jellyfin-plugin-pages
- Plugin Pages manifest:
  https://www.iamparadox.dev/jellyfin/plugins/manifest.json
- File Transformation:
  https://github.com/IAmParadox27/jellyfin-plugin-file-transformation
- Plugin template: https://github.com/jellyfin/jellyfin-plugin-template
