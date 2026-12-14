# Forge Audio Search

A Jellyfin server plugin that indexes audio-stream metadata for movies and TV
episodes and provides a dedicated, user-facing **Audio Codec Search** page —
find titles by the audio codecs present in their tracks (TrueHD, DTS-HD MA,
E-AC-3, FLAC, and more).

- **Target platform:** Jellyfin Server **12.4** (.NET 10)
- **UI integration:** dedicated page registered via the
  [Plugin Pages](https://github.com/IAmParadox27/jellyfin-plugin-pages) plugin
  (3.0.3.0, with [File Transformation](https://github.com/IAmParadox27/jellyfin-plugin-file-transformation))
- **Storage:** SQLite index of every discovered audio stream (not just default tracks)
- **Matching semantics:** ANY/OR — an item matches if at least one track matches
  at least one selected codec; series results are aggregated from matching episodes

## Repository layout

```
Docs/                                    Design specification and reports
Jellyfin.Plugin.ForgeAudioSearch/        Plugin source (net10.0)
```

## Status

**Phase 0 — compatibility spike.** Verified against Jellyfin 12.4:

- `Jellyfin.Controller` / `Jellyfin.Model` NuGet packages exist for 12.4.0; the
  minimal plugin skeleton builds clean on .NET 10.
- Plugin Pages 3.0.3.0 and File Transformation 3.0.3.0 publish explicit
  `targetAbi` builds for 12.0.0–12.4.0.

See [Docs/Phase0_Compatibility_Report.md](Docs/Phase0_Compatibility_Report.md)
for details, and
[Docs/Jellyfin_Media_Format_Explorer_Design_Specification.md](Docs/Jellyfin_Media_Format_Explorer_Design_Specification.md)
for the full product & technical design specification.

## Development

Build (requires the .NET 10 SDK; pinned by `global.json`):

```sh
dotnet build Jellyfin.Plugin.ForgeAudioSearch/Jellyfin.Plugin.ForgeAudioSearch.csproj
```

## License

GPLv3 — see [LICENSE](LICENSE). As a compiled Jellyfin plugin, the binary links
against GPLv3-licensed Jellyfin assemblies and is therefore distributed under
the GPLv3, consistent with the official Jellyfin plugin template.

Plugin ID (GUID): `6BC6F03A-8073-4D60-94E5-80A5B92D282D`
