# Jellyfin Media Format Explorer

## Audio Codec Search --- Product & Technical Design Specification

**Document status:** Design proposal / implementation hand-off\
**Initial feature:** Audio codec filtering for movies and TV\
**Target platform:** Jellyfin Server 12 (must be verified against the
exact release and SDK before implementation)\
**Working project name:** `Jellyfin.Plugin.ForgeAudioSearch`
(originally `Jellyfin.Plugin.MediaFormatExplorer`; renamed to match the
repository — see `Docs/Phase0_Compatibility_Report.md`)\
**Initial feature name:** Audio Codec Search\
**Intended audience:** Human developers and AI coding agents

------------------------------------------------------------------------

## 1. Executive summary

Build a Jellyfin server plugin that indexes audio-stream metadata for
library media and provides a dedicated, user-facing search page for
finding movies and TV shows by the audio codecs present in their tracks.

The page should appear in Jellyfin's navigation through the third-party
**Plugin Pages** plugin by IAmParadox27, rather than modifying or
rebuilding Jellyfin Web. The search page is a separate browsing
experience, styled to fit Jellyfin, and calls authenticated endpoints
exposed by this plugin.

The first release is deliberately focused on audio codecs. The project
name leaves room for future media-format discovery features, but those
are not part of the initial scope.

### Core product decisions

  -----------------------------------------------------------------------
  Area                                Decision
  ----------------------------------- -----------------------------------
  Server target                       Jellyfin 12; verify exact stable
                                      release and plugin ABI before
                                      coding

  Plugin language                     C#

  User interface                      Dedicated HTML/CSS/JavaScript page
                                      registered through Plugin Pages

  Main interface modification         None; do not fork or patch Jellyfin
                                      Web for the initial release

  Index storage                       SQLite, subject to confirmation of
                                      supported deployment/runtime
                                      approach

  Content                             Movies and TV shows

  TV matching                         Index episode tracks; aggregate
                                      matching episodes to their parent
                                      series

  Audio tracks                        Index every discovered audio
                                      stream, not just the default stream

  Codec selection                     ANY / OR semantics: an item matches
                                      if at least one track matches at
                                      least one selected codec

  Authentication                      Jellyfin user authentication

  Authorization                       Every search must respect the
                                      requesting user's library access

  Playback                            Use normal Jellyfin item
                                      navigation/playback mechanisms; do
                                      not implement a media player
  -----------------------------------------------------------------------

------------------------------------------------------------------------

## 2. Goals and non-goals

### 2.1 Goals

1.  Discover audio stream metadata for movies and TV episodes in
    accessible Jellyfin libraries.
2.  Normalize codec identifiers into stable, user-friendly filter
    categories.
3.  Persist the index so it survives server restarts.
4.  Keep the index current as media is added, updated, refreshed, or
    removed.
5.  Provide authenticated endpoints for codec discovery and filtered
    item search.
6.  Provide a dedicated page in Jellyfin navigation using Plugin Pages.
7.  Display results using familiar Jellyfin-style artwork and metadata.
8.  Support filtering movies and TV shows, with series results
    explaining which episodes matched.
9.  Combine codec selection with practical search criteria such as
    library, title, year, language, and channel count where supported.
10. Fail safely if the optional Plugin Pages dependency is unavailable
    or incompatible.

### 2.2 Non-goals for the first release

-   Modifying Jellyfin's built-in Movies or TV Shows filter controls.
-   Maintaining a Jellyfin Web fork.
-   Transcoding, remuxing, probing media files with a separate FFmpeg
    process, or changing media.
-   Selecting or changing the playback audio track automatically.
-   Inferring codecs from filenames or release names.
-   Full video codec, HDR, subtitle, bitrate, or dynamic-range
    filtering.
-   Treating a series as having a codec based only on metadata attached
    to the series container; episode media streams are authoritative.
-   Building a replacement media player.

------------------------------------------------------------------------

## 3. User experience

### 3.1 Navigation

Register a page with Plugin Pages using a distinct ID and a clear
display label, for example:

-   **Navigation label:** Audio Codec Search
-   **Page ID:** `media-format-explorer-audio`
-   **Page URL:** a plugin-served static page, subject to Plugin Pages'
    supported URL and asset-loading rules
-   **Icon:** an available icon supported by Plugin Pages

The page should inherit Jellyfin's theme and feel consistent with the
rest of the client.

### 3.2 Search page layout

Recommended controls:

1.  **Library selector**
    -   All libraries the current user is permitted to access, or one
        selected library.
    -   Never expose inaccessible library names or item IDs.
2.  **Content type**
    -   Movies
    -   TV shows
    -   Optionally both
3.  **Codec selector**
    -   Multi-select list of available normalized codecs.
    -   Show result counts where practical.
    -   Searchable list if the codec set becomes large.
4.  **Matching rule**
    -   Initial release: ANY selected codec.
    -   If TrueHD and DTS-HD MA are selected, a title matches if it has
        at least one TrueHD track OR at least one DTS-HD MA track.
    -   Do not implement ALL semantics in the first release unless
        explicitly added as a later feature.
5.  **Optional refinements**
    -   Audio language
    -   Channel count/layout
    -   Include/exclude commentary tracks (only if commentary metadata
        is reliable)
    -   Include/exclude external audio streams
    -   Title search
    -   Year
    -   Sorting and pagination
6.  **Results**
    -   Poster/backdrop artwork and title metadata.
    -   Content type and year.
    -   Matching codec labels.
    -   For series, number of matching episodes and optionally matching
        season/episode identifiers.
    -   A way to open the normal Jellyfin item details page and play the
        item using Jellyfin's normal UI.

### 3.3 Example behaviour

A movie contains: - TrueHD 7.1, English, default - E-AC3 5.1, English -
DTS-HD MA 5.1, German

If the user selects `TrueHD`, `DTS-HD MA`, the movie matches. The result
should be able to show both matching tracks.

A series contains: - S01E01: TrueHD - S01E02: AAC - S01E03: E-AC3

A TrueHD search returns the series and identifies S01E01 as a matching
episode. The series result must not imply that every episode contains
TrueHD.

### 3.4 UX states

The page must handle: - Loading/index status - No codecs discovered - No
matching results - Index not yet built - Plugin API unavailable - Plugin
Pages missing or incompatible - Authentication expired - Permission
denied - Partial indexing failures - Empty codec selection

Avoid silently showing incomplete results as if the index were complete.
Expose index status and last successful update time.

------------------------------------------------------------------------

## 4. Architecture

### 4.1 Logical architecture

``` text
                         Jellyfin Server
                               |
                   Library / Item Metadata APIs
                               |
                       Indexing Coordinator
                               |
                       Audio Stream Extractor
                               |
                        Codec Normalizer
                               |
                         SQLite Index
                               |
                       Query / Search Service
                               |
                    Authenticated Plugin API
                               |
                   Audio Codec Search Web Page
                               |
                    Plugin Pages Navigation
                               |
                   Jellyfin Item Details / Play
```

### 4.2 Responsibilities

**Jellyfin plugin** - Plugin lifecycle and dependency registration. -
Index initialization and migrations. - Full and incremental indexing. -
Audio stream extraction from Jellyfin's media metadata. - Codec
normalization. - Query execution. - Authentication and authorization
enforcement. - Index health/status reporting.

**Plugin Pages** - Adds a user-facing navigation entry and hosts/links
the custom page according to its documented integration contract. - It
is a separate dependency, not the source of media metadata or search
logic.

**Custom page** - Renders controls and results. - Calls the plugin API
using the authenticated Jellyfin session. - Uses Jellyfin's normal
client routes and item APIs for opening media. - Must not contain
secrets or server-side credentials.

### 4.3 Dependency policy

Plugin Pages is an optional integration dependency for the UI. Its
README describes a File Transformation plugin prerequisite and a
version-specific compatibility model. The README historically identifies
Jellyfin 10.10.6 as its baseline and warns that plugin releases are
version-specific.

**Do not assume Plugin Pages is compatible with Jellyfin 12.** Before
implementation: 1. Inspect the current Plugin Pages repository,
releases, manifest, source, and supported Jellyfin versions. 2. Confirm
whether a release explicitly supports the exact Jellyfin 12 server
version and plugin ABI. 3. Confirm its File Transformation dependency
and compatibility. 4. Verify how it serves page assets, handles routes,
and loads authenticated client context. 5. Build a minimal
proof-of-concept page registration. 6. If there is no compatible
release, do not silently use reflection against an incompatible
assembly. Consider contributing/updating Plugin Pages, using a
compatible alternative, or temporarily serving a standalone page through
a documented supported mechanism.

The media indexing and API features should remain usable even if page
registration cannot occur.

------------------------------------------------------------------------

## 5. Backend design

### 5.1 Suggested solution structure

``` text
Jellyfin.Plugin.MediaFormatExplorer/
├── Jellyfin.Plugin.MediaFormatExplorer.csproj
├── Plugin.cs
├── PluginServiceRegistrator.cs
├── Configuration/
│   └── PluginConfiguration.cs
├── Controllers/
│   ├── AudioCodecController.cs
│   └── IndexController.cs
├── Models/
│   ├── AudioTrackRecord.cs
│   ├── CodecDefinition.cs
│   ├── CodecSearchRequest.cs
│   ├── CodecSearchResult.cs
│   └── IndexStatus.cs
├── Services/
│   ├── IndexingCoordinator.cs
│   ├── AudioStreamExtractor.cs
│   ├── CodecNormaliser.cs
│   ├── CodecQueryService.cs
│   ├── SeriesAggregationService.cs
│   └── PluginPagesRegistrationService.cs
├── Storage/
│   ├── ICodecIndexStore.cs
│   ├── SqliteCodecIndexStore.cs
│   └── Migrations/
├── Web/
│   ├── audio-codec-search.html
│   ├── audio-codec-search.css
│   └── audio-codec-search.js
└── README.md
```

This is a proposed structure, not a requirement to create empty
abstractions. Keep the implementation idiomatic for the exact Jellyfin
12 SDK.

### 5.2 Media metadata source

Use Jellyfin's supported library/item services and media metadata models
to retrieve media streams. Do not query Jellyfin's private database
tables directly.

For each eligible movie or episode, inspect the media sources and their
streams. Identify audio streams using the actual stream type field
supplied by the Jellyfin model. Extract, where available:

-   Parent item ID
-   Item type
-   Media source ID (if needed to disambiguate multiple sources)
-   Stream index
-   Raw codec identifier
-   Codec tag (if available)
-   Language
-   Channel count
-   Channel layout
-   Default flag
-   External flag
-   Display title/name (if available)
-   Commentary/description flags (only if supplied reliably)

The exact Jellyfin 12 API/model property names must be confirmed against
the 12.0.0 assemblies or current official source. Do not copy property
names from older Jellyfin versions without checking.

**Important:** A Jellyfin item can have more than one media source, and
each source can have multiple streams. The index schema should avoid
collisions between stream indexes from different media sources. A
suitable uniqueness key may include item ID, media source ID, and stream
index.

Do not launch FFmpeg or probe media files in the first implementation.
Jellyfin's stored media metadata is the source of truth for this
feature. If metadata is absent or stale, provide an explicit
refresh/reindex path rather than silently inventing values.

### 5.3 Codec normalization

Store both: - `CodecRaw`: exact identifier reported by Jellyfin. -
`CodecKey`: normalized stable key used for filtering. - `DisplayName`:
human-readable label.

Initial proposed keys and labels:

  -----------------------------------------------------------------------
  Normalized key          Display label           Notes
  ----------------------- ----------------------- -----------------------
  `truehd`                Dolby TrueHD            Verify aliases against
                                                  Jellyfin-reported
                                                  identifiers

  `eac3`                  Dolby Digital Plus      
                          (E-AC-3)                

  `ac3`                   Dolby Digital (AC-3)    

  `dts`                   DTS                     Avoid incorrectly
                                                  classifying DTS-HD as
                                                  plain DTS only

  `dts-hd-ma`             DTS-HD Master Audio     Confirm exact
                                                  identifier variants

  `dts-hd-hra`            DTS-HD High Resolution  Separate from MA if
                          Audio                   metadata permits

  `aac`                   AAC                     

  `flac`                  FLAC                    

  `opus`                  Opus                    

  `vorbis`                Vorbis                  

  `pcm`                   PCM                     Preserve raw
                                                  subtype/bit depth where
                                                  available

  `unknown`               Unknown codec           Retain record for
                                                  diagnostics; do not
                                                  offer as a normal codec
                                                  filter by default
  -----------------------------------------------------------------------

The mapping is an initial proposal. Build a fixture set from real
Jellyfin metadata before finalizing aliases. Do not collapse distinct
codecs or profiles unless the user-facing semantics are intentional and
documented.

For example, do not assume every `dts`-family string means DTS-HD MA.
DTS core, DTS-HD HRA, DTS-HD MA, and DTS:X may require different
handling depending on the metadata Jellyfin exposes. DTS:X may be an
object-based format/metadata layer rather than a distinct base codec
identifier; only expose it as a separate filter if Jellyfin metadata can
reliably identify it.

Unknown identifiers should be retained, not discarded.

### 5.4 SQLite index

Use a SQLite database in the plugin's supported data directory, not in
Jellyfin's library database.

Proposed tables:

**AudioTracks** - `ItemId` - `ItemType` (`Movie` or `Episode`) -
`MediaSourceId` (nullable only if Jellyfin metadata does not provide
it) - `StreamIndex` - `CodecRaw` - `CodecKey` - `DisplayName` -
`Language` - `Channels` - `ChannelLayout` - `IsDefault` - `IsExternal` -
`IsCommentary` (nullable/unknown where not reliable) - `LastIndexedUtc`

**IndexedItems** - `ItemId` - `ItemType` - `LastIndexedUtc` -
`MetadataFingerprint` or equivalent change marker, if available -
`IndexStatus` - `LastError` (bounded diagnostic text; do not store
sensitive data)

**IndexMetadata** - Schema version - Last full scan started/completed -
Last incremental update - Indexer version - Overall status

Suggested indexes: - `(CodecKey, ItemType, ItemId)` - `(ItemId)` -
`(Language, ItemId)` - `(Channels, ItemId)`

Use parameterized SQL, transactions for per-item replacement,
cancellation tokens, and schema migrations. Consider batching during
large scans. Do not open one database connection per individual stream
if a more efficient batching strategy is practical.

### 5.5 Indexing lifecycle

Implement:

**Initial scan** 1. Initialize/migrate SQLite. 2. Enumerate eligible
movies and episodes using supported Jellyfin services. 3. Read media
stream metadata. 4. Replace the indexed records for each item
transactionally. 5. Record progress and errors. 6. Mark the index
complete only after the scan finishes.

**Incremental updates** - Subscribe to supported Jellyfin item/library
change notifications or use the supported scheduled task/event mechanism
for the exact server version. - Reindex changed movies and episodes. -
Remove records for deleted items. - Handle metadata refreshes that
change media sources or streams. - Make event handling idempotent.

**Recovery** - If the process stops mid-scan, the index must remain
usable but report that a scan is incomplete. - A subsequent scan must
safely resume or rebuild. - Provide an administrator-triggered full
rebuild. - Do not run overlapping full scans.

The exact event interfaces and service registration must be validated
against Jellyfin 12 before implementation.

### 5.6 TV series aggregation

Index individual episodes as the authoritative records.

When the user searches the TV Shows content type: 1. Query matching
episode IDs from the audio index. 2. Resolve those episodes to parent
series IDs using supported Jellyfin item relationships. 3. Return
distinct series. 4. Include matching episode counts and, optionally,
matching episode summaries. 5. Apply the user's library permissions
before returning results.

Do not claim the entire series has the codec on every episode. The UI
must label the result as "X matching episodes" or equivalent.

For a future episode-level mode, return matching episodes directly. This
is not required for the initial release but the data model should not
prevent it.

------------------------------------------------------------------------

## 6. Search API design

The endpoint paths below are proposed contracts. Confirm Jellyfin 12
plugin controller routing conventions and authorization attributes
before implementation.

### 6.1 Codec catalog

`GET /AudioCodecFilters/Codecs`

Returns normalized codec options and counts for the current user's
accessible libraries.

Example response:

``` json
{
  "items": [
    {
      "key": "truehd",
      "displayName": "Dolby TrueHD",
      "itemCount": 142
    },
    {
      "key": "eac3",
      "displayName": "Dolby Digital Plus (E-AC-3)",
      "itemCount": 318
    }
  ],
  "indexStatus": "Complete",
  "lastIndexedUtc": "2026-01-01T12:00:00Z"
}
```

Counts must be clearly defined (distinct movies, distinct series, or
distinct items) and consistent with the selected content scope. Do not
use a global count that leaks inaccessible library contents.

### 6.2 Search

`GET /AudioCodecFilters/Items` or a POST search endpoint if the filter
contract becomes too complex.

Proposed request fields: - `parentId` or selected library IDs -
`includeItemTypes`: Movie, Series, or both - `codecs`: one or more
normalized codec keys - `match`: initially fixed to `any` - `languages`:
optional - `channels`: optional - `searchTerm`: optional - `years`:
optional - `startIndex` - `limit` - `sortBy` - `sortOrder`

Example:

``` http
GET /AudioCodecFilters/Items?includeItemTypes=Movie&codecs=truehd,dts-hd-ma&startIndex=0&limit=50
```

Semantics: - Codec selection uses ANY / OR. - A movie matches if any
indexed audio stream has any selected codec key. - A series matches if
any episode has any selected codec key. - Empty codec selection should
return a validation error or a clearly defined unfiltered response;
prefer validation error to accidentally returning the entire library. -
Enforce sensible maximum page size. - Return `totalRecordCount` after
all filters and authorization have been applied.

Example response:

``` json
{
  "items": [
    {
      "itemId": "00000000-0000-0000-0000-000000000000",
      "itemType": "Movie",
      "name": "Example Film",
      "year": 2024,
      "matchingTracks": [
        {
          "codecKey": "truehd",
          "displayName": "Dolby TrueHD",
          "language": "eng",
          "channels": 8
        }
      ],
      "matchingEpisodeCount": null
    }
  ],
  "startIndex": 0,
  "limit": 50,
  "totalRecordCount": 1,
  "indexStatus": "Complete"
}
```

This is an illustrative API shape. Prefer Jellyfin's normal DTOs or a
well-defined response wrapper and avoid duplicating large amounts of
item metadata unnecessarily.

### 6.3 Index administration

Provide administrator-only operations, for example: -
`GET /AudioCodecFilters/IndexStatus` - `POST /AudioCodecFilters/Reindex`

Do not allow ordinary users to trigger expensive full-library
reindexing.

### 6.4 Combining other Jellyfin filters

The first release may provide its own page-level search fields (title,
library, year, language, channels). It does not need to modify
Jellyfin's built-in filter state.

If using Jellyfin's library services to retrieve candidate items,
combine the codec index with supported library queries efficiently.
Avoid loading the entire library and filtering it in application memory.

For large result sets: 1. Query matching IDs from the indexed codec
condition. 2. Intersect with the user's permitted library scope and
other server-side criteria. 3. Fetch item DTOs in batches. 4. Apply
stable sorting and pagination after the complete filter set. 5. Ensure
the reported total count matches the filtered result set.

------------------------------------------------------------------------

## 7. Authentication, authorization, and security

This is a release-blocking area.

-   Use Jellyfin's authenticated request context.
-   Respect the current user's permitted libraries and item visibility.
-   Do not trust client-supplied user IDs or library IDs as proof of
    access.
-   Re-check authorization server-side for every search.
-   Restrict reindexing and diagnostics to administrators.
-   Use parameterized SQL.
-   Validate and bound all query parameters.
-   Avoid exposing filesystem paths, raw exception details, or internal
    database information.
-   Do not embed API keys in static JavaScript.
-   Use the current Jellyfin session/token mechanism supported by the
    web client.
-   Avoid logging access tokens or other credentials.

The page should use the current authenticated session and the plugin API
should authorize the request independently.

------------------------------------------------------------------------

## 8. Plugin Pages integration

Repository: https://github.com/IAmParadox27/jellyfin-plugin-pages

The Plugin Pages README describes a v3 registration payload with fields
such as:

``` json
{
  "id": "media-format-explorer-audio",
  "url": "audio-codec-search.html",
  "displayText": "Audio Codec Search",
  "icon": "audio-lines"
}
```

It documents registering a page through `PluginInterface.RegisterPage`
and removing it through `PluginInterface.RemovePage(string id)`, with
reflection used by the documented integration example. The exact method
signatures and loading model must be inspected in the current source
before use.

### Required compatibility investigation

Before writing integration code: - Inspect the latest Plugin Pages
release and manifest. - Verify explicit support for the selected
Jellyfin 12 release. - Verify the File Transformation prerequisite and
its compatible version. - Inspect the current v3 page payload model. -
Inspect how page assets are resolved and served. - Inspect the Home
Screen Sections example referenced by the README. - Determine whether
registration is safe during plugin startup and how to unregister on
shutdown. - Test the page in desktop and mobile Jellyfin clients.

Avoid hard-coding assumptions about assembly paths, reflection
signatures, or page URL routing. Encapsulate integration in
`PluginPagesRegistrationService`.

If Plugin Pages is unavailable: - Log a clear warning. - Keep indexing
and API functionality operational. - Do not crash plugin startup. -
Document that the UI navigation page is unavailable until the dependency
is installed/compatible.

If Plugin Pages is incompatible with Jellyfin 12, pause integration and
choose a supported alternative. Do not claim compatibility merely
because the plugin compiles.

------------------------------------------------------------------------

## 9. Frontend implementation

Use a small, self-contained HTML/CSS/JavaScript frontend initially
unless the Plugin Pages integration example establishes a different
supported build pattern.

### Requirements

-   Match Jellyfin theme colours and layout conventions.
-   Work at desktop, tablet, and mobile widths.
-   Use accessible labels, keyboard navigation, and visible focus
    states.
-   Provide loading, error, empty, and partial-index states.
-   Debounce text search.
-   Avoid firing a request for every checkbox interaction if a
    deliberate Apply action is used.
-   Preserve filter selections while paging and sorting.
-   Clear/reset filters.
-   Avoid rendering untrusted metadata as HTML.
-   Use Jellyfin's existing item routes for details/playback.
-   Do not assume private frontend JavaScript APIs are stable.

### Suggested initial page controls

-   Library: accessible libraries / all accessible libraries
-   Content: Movies / TV Shows / Both
-   Codec: multi-select
-   Search: title
-   Language: optional
-   Channels: optional
-   Sort: title / year / recently added
-   Results: poster grid with matching track details
-   Pagination or incremental loading

### Results display

For a movie: - Poster - Title and year - Matching codec labels -
Matching audio track language and channel count

For a series: - Poster - Series title and year - Number of matching
episodes - Optional expandable matching episode list

Do not show codec details that were not actually returned by Jellyfin
metadata.

------------------------------------------------------------------------

## 10. Configuration and administration

Proposed plugin settings:

-   Enable movie indexing
-   Enable TV episode indexing
-   Include external audio streams
-   Automatic incremental updates
-   Database location (prefer a fixed supported plugin data directory
    rather than arbitrary user paths)
-   Full reindex action
-   Index status and last completed scan
-   Diagnostic summary (counts and errors, without sensitive data)

All audio tracks should be indexed by default, including non-default
tracks. External streams should be represented distinctly and controlled
by configuration. The initial user-facing default can include them, but
this behaviour should be verified against Jellyfin's stream metadata
semantics.

------------------------------------------------------------------------

## 11. Performance and reliability

-   Index asynchronously; do not block Jellyfin startup on a full scan.
-   Use bounded concurrency for metadata retrieval.
-   Batch database writes where practical.
-   Use SQLite transactions and indexes.
-   Avoid N+1 item lookups during series aggregation and result
    rendering.
-   Cache codec catalog/count results briefly if appropriate, while
    ensuring user-specific permissions are respected.
-   Implement cancellation and shutdown handling.
-   Make indexing idempotent.
-   Prevent concurrent full rebuilds.
-   Keep the page responsive while the index is incomplete.
-   Record per-item failures and continue scanning other items.
-   Rebuild from Jellyfin metadata, not from the SQLite index itself.

Do not optimize prematurely. First establish correct results and measure
realistic library sizes.

------------------------------------------------------------------------

## 12. Testing strategy

### 12.1 Unit tests

-   Codec normalization and alias handling.
-   Unknown codec preservation.
-   ANY matching semantics.
-   Multiple tracks on one media source.
-   Multiple media sources and stream-index uniqueness.
-   Missing language/channel metadata.
-   External and non-default tracks.
-   Series aggregation and distinct episode counting.
-   Pagination boundaries.

### 12.2 Integration tests

Use a Jellyfin 12 test server with a controlled media library
containing: - A movie with one audio track. - A movie with multiple
tracks using different codecs. - A movie where the desired codec is not
the default track. - A movie with an external audio stream. - A movie
with missing or unusual codec metadata. - A series with different codecs
in different episodes. - A series where only one episode matches. -
Multiple libraries with different user permissions.

Verify: - Search results are correct. - Inaccessible items never
appear. - Counts do not leak inaccessible content. - Deleting or
replacing media updates the index. - Restarting the server preserves the
index. - Interrupted indexing recovers safely. - Page registration and
navigation work with the exact supported Plugin Pages version. - The
page works on desktop and mobile clients.

### 12.3 Acceptance criteria for first usable release

1.  Plugin loads on the explicitly supported Jellyfin 12 release.
2.  Initial scan indexes movies and TV episodes.
3.  Every discovered audio stream is indexed, not only the default.
4.  Selecting one codec returns the correct movies.
5.  Selecting multiple codecs uses ANY semantics.
6.  TV results identify series with at least one matching episode.
7.  Matching episode counts are correct.
8.  Search respects the user's library permissions.
9.  The SQLite index survives server restart.
10. Item changes and deletions update the index.
11. The Plugin Pages navigation entry opens the search page on a
    verified compatible release.
12. Missing/incompatible Plugin Pages does not prevent the server-side
    index/API from operating.
13. No Jellyfin Web fork or patch is required.

------------------------------------------------------------------------

## 13. Phased implementation plan

### Phase 0 --- Compatibility spike

**Do this before committing to the architecture.**

-   Confirm the exact Jellyfin 12 release, .NET target, plugin SDK
    packages, and plugin ABI.
-   Build a minimal empty plugin against that release.
-   Inspect Plugin Pages and File Transformation compatibility.
-   Prove page registration and asset loading.
-   Confirm authentication context available to the custom page.
-   Document any incompatibilities and decide whether to proceed with
    Plugin Pages.

**Exit condition:** a minimal plugin loads, and a test page is visible
through Plugin Pages on the target server/client combination.

### Phase 1 --- Index core

-   Plugin lifecycle and dependency registration.
-   SQLite schema and migrations.
-   Codec normalization.
-   Extract audio stream metadata for one movie and one episode.
-   Unit tests for normalizer and storage.
-   Initial full scan with progress/status.

**Exit condition:** a test library is indexed and records can be
inspected and queried.

### Phase 2 --- Incremental indexing

-   Add/update/delete event handling or supported scheduled refresh.
-   Idempotent item reindexing.
-   Interrupted scan recovery.
-   Administrator-triggered rebuild.

**Exit condition:** library changes correctly update the index without
requiring a full scan.

### Phase 3 --- Search API

-   Codec catalog endpoint.
-   Movie search endpoint.
-   Series aggregation endpoint.
-   Pagination and sorting.
-   User permission enforcement.
-   API integration tests.

**Exit condition:** authenticated API requests return correct results
for movies and series.

### Phase 4 --- Search page

-   Register page through Plugin Pages.
-   Build controls and result grid.
-   Integrate authenticated API calls.
-   Add Jellyfin item detail/playback navigation.
-   Desktop/mobile and theme testing.

**Exit condition:** a user can navigate to Audio Codec Search and
find/play matching items.

### Phase 5 --- Hardening and release

-   Performance tests on a realistically sized library.
-   Security review.
-   Error handling and logging.
-   Documentation and installation instructions.
-   Plugin manifest/repository packaging.
-   Explicit compatibility matrix.

**Exit condition:** reproducible build, documented installation, and
passing acceptance tests.

------------------------------------------------------------------------

## 14. Risks and decisions to resolve

  -----------------------------------------------------------------------
  Risk / unknown          Why it matters          Required action
  ----------------------- ----------------------- -----------------------
  Jellyfin 12 SDK and ABI Plugin                  Verify against exact
  details                 compilation/loading is  release assemblies and
                          version-sensitive       official templates

  Plugin Pages Jellyfin   README baseline is      Verify current
  12 support              older and versions may  release/manifest or
                          be strict               complete Phase 0 spike

  File Transformation     Required by Plugin      Verify compatible
  compatibility           Pages README            version and behaviour

  Page asset routing      Custom page must load   Inspect Plugin Pages
                          its CSS/JS reliably     source and test

  Authenticated page      Search API must use     Prove session/token
  requests                current Jellyfin        handling in test page
                          identity                

  Stream metadata         Codec/profile           Collect real metadata
  completeness            identifiers may vary    fixtures

  DTS:X identification    May not be represented  Only expose if reliable
                          as a distinct base      metadata exists
                          codec                   

  Series parent           Episode results must    Use supported item
  relationships           aggregate correctly     relationships and test

  Library permissions     Search results can leak Enforce authorization
                          media existence         server-side

  Large libraries         Full scans and large ID Async scan, batching,
                          sets can be expensive   indexed queries,
                                                  measure
  -----------------------------------------------------------------------

Do not treat estimates or older API examples as proof of compatibility.
Confirm each version-specific interface in the target Jellyfin
source/assemblies.

------------------------------------------------------------------------

## 15. Instructions for an AI coding agent

The following instructions are intended to be supplied alongside this
specification when asking an AI coding agent to implement the project.

### Agent role

Act as a senior C#/.NET developer experienced with Jellyfin plugin
development and web UI integration. Implement this specification
incrementally, prioritizing compatibility, correctness, security, and
maintainability.

### Mandatory working rules

1.  **Inspect before coding.** Check the exact Jellyfin 12 release,
    plugin SDK, official plugin template, and current Plugin Pages/File
    Transformation source. Do not assume API names or signatures from
    older releases.
2.  **Prove compatibility early.** Complete Phase 0 before implementing
    the full plugin.
3.  **Do not invent Jellyfin APIs.** Verify services, event interfaces,
    models, controller attributes, DI registration, and plugin lifecycle
    against the target release.
4.  **Do not access Jellyfin's private database.** Use supported
    Jellyfin services and metadata models.
5.  **Do not patch Jellyfin Web.** The initial UI must be a separate
    Plugin Pages page if a compatible integration is available.
6.  **Keep Plugin Pages optional at the backend level.** Its absence
    must not prevent indexing or API startup.
7.  **Use all audio streams.** Never restrict indexing to the default
    stream.
8.  **Use ANY matching.** Multiple selected codecs are combined with OR
    semantics.
9.  **Index episodes.** Derive series matches from matching episode
    records.
10. **Enforce authorization on the server.** Never trust client-supplied
    user or library identifiers.
11. **Use migrations and parameterized SQL.**
12. **Write tests with each feature.** Include real metadata fixtures
    and permission tests.
13. **Keep commits and changes small.** Complete one milestone, build,
    test, and report before moving to the next.
14. **Do not claim success without evidence.** Report exact build/test
    commands and outcomes. Identify any unverified assumptions.
15. **Do not add future features prematurely.** Keep the first release
    focused on audio codec discovery and search.

### First task for the coding agent

Do not immediately implement the entire specification.

Start with a compatibility and repository investigation:

1.  Inspect the current Jellyfin 12 source/release and official plugin
    template.
2.  Determine the correct .NET target and package versions.
3.  Inspect the current Plugin Pages repository, releases, manifest, and
    File Transformation dependency.
4.  Determine whether Plugin Pages explicitly supports the chosen
    Jellyfin 12 version.
5.  Inspect the Home Screen Sections integration example and current
    page registration API.
6.  Create the smallest possible Jellyfin plugin that compiles and
    loads.
7.  If compatibility is confirmed, register a placeholder page and
    verify it opens in Jellyfin.
8.  Produce a short compatibility report with links, exact versions,
    build output, and unresolved risks.

Only after that report should the agent proceed to Phase 1.

### Required agent hand-off report after each phase

-   Files added/changed.
-   Architectural decisions made.
-   Exact commands run.
-   Build and test results.
-   Jellyfin/Plugin Pages versions tested.
-   Known limitations.
-   Remaining work.
-   Any divergence from this specification and the reason.

------------------------------------------------------------------------

## 16. Reference repositories and resources

-   Jellyfin plugin template:
    https://github.com/jellyfin/jellyfin-plugin-template
-   Jellyfin server: https://github.com/jellyfin/jellyfin
-   Jellyfin Web: https://github.com/jellyfin/jellyfin-web
-   Plugin Pages: https://github.com/IAmParadox27/jellyfin-plugin-pages
-   File Transformation:
    https://github.com/IAmParadox27/jellyfin-plugin-file-transformation
-   Home Screen Sections (Plugin Pages integration example):
    https://github.com/IAmParadox27/jellyfin-plugin-home-sections

Use current repository documentation and source as the authority for
version-specific implementation details.

------------------------------------------------------------------------

## 17. Final product definition

The initial product is a Jellyfin plugin that adds a dedicated **Audio
Codec Search** page to Jellyfin navigation through a compatible Plugin
Pages integration.

It indexes every available audio stream for movies and TV episodes,
stores normalized metadata in SQLite, and provides an authenticated
search API. Users select one or more codecs and receive movies or series
containing at least one matching track. Series results are derived from
their episodes and identify how many episodes match.

The first release does not modify Jellyfin's built-in library filters,
does not fork Jellyfin Web, and does not alter media files or playback.
The architecture should remain modular enough to support future
media-format search features without expanding the initial
implementation scope.
