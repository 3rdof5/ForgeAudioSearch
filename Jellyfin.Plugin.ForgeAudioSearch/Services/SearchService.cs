using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Plugin.ForgeAudioSearch.Models;
using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
using MediaBrowser.Controller.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Executes codec searches: index-side codec matching combined with
/// library-side authorization, filters, sorting, and pagination.
/// Authorization is always enforced server-side via the requesting user
/// (InternalItemsQuery.User); API-key requests are treated as
/// administrator scope.
/// </summary>
public sealed class SearchService
{
    private const int MaxPageSize = 200;

    /// <summary>
    /// Cap for the normalized in-memory title scan (it loads the whole
    /// codec-matched set). Above this, title searches rely on the library's
    /// literal contains-match only.
    /// </summary>
    private const int MaxInMemoryScanSize = 20_000;

    private readonly ICodecIndexStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly IndexingCoordinator _coordinator;
    private readonly ILogger<SearchService> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="SearchService"/> class.
    /// </summary>
    /// <param name="store">The codec index store.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="coordinator">The indexing coordinator.</param>
    /// <param name="logger">The logger.</param>
    public SearchService(
        ICodecIndexStore store,
        ILibraryManager libraryManager,
        IndexingCoordinator coordinator,
        ILogger<SearchService> logger)
    {
        _store = store;
        _libraryManager = libraryManager;
        _coordinator = coordinator;
        _logger = logger;
    }

    /// <summary>
    /// Normalizes a string for title matching: lowercase, alphanumeric-only.
    /// Lets "spiderman" match "Spider-Man: No Way Home".
    /// </summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The normalized value.</returns>
    public static string NormalizeForSearch(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    }

    /// <summary>
    /// Gets the codec catalog with counts restricted to the requesting
    /// user's accessible items (API keys get full scope).
    /// </summary>
    /// <param name="auth">Authorization info for the current request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The catalog.</returns>
    public async Task<CodecCatalogResponse> GetCodecCatalogAsync(AuthorizationInfo auth, CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<Guid>? scope = null;
        if (auth.User is not null)
        {
            scope = _libraryManager.GetItemIds(new InternalItemsQuery
            {
                User = auth.User,
                IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
                Recursive = true
            });
        }

        var counts = await _store.GetCodecCountsAsync(scope, cancellationToken).ConfigureAwait(false);
        var summary = await _coordinator.GetSummaryAsync(cancellationToken).ConfigureAwait(false);

        return new CodecCatalogResponse
        {
            Items = counts,
            IndexStatus = summary.Status.ToString(),
            LastScanCompletedUtc = summary.LastScanCompletedUtc
        };
    }

    /// <summary>
    /// Executes a codec search. Codec selection uses ANY/OR semantics
    /// (spec §6.2): an item matches when at least one track matches at
    /// least one selected codec (plus optional language/channel refinements).
    /// </summary>
    /// <param name="request">The search request.</param>
    /// <param name="auth">Authorization info for the current request.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The paged search response.</returns>
    public async Task<CodecSearchResponse> SearchAsync(CodecSearchRequest request, AuthorizationInfo auth, CancellationToken cancellationToken = default)
    {
        request.Validate();

        var summary = await _coordinator.GetSummaryAsync(cancellationToken).ConfigureAwait(false);
        var user = auth.User; // null for API keys = administrator scope.
        var limit = request.EffectiveLimit;
        var term = request.SearchTerm?.Trim();

        var wantMovies = request.IncludeItemTypes.Count == 0 || request.IncludeItemTypes.Contains("Movie", StringComparer.OrdinalIgnoreCase);
        var wantSeries = request.IncludeItemTypes.Count == 0 || request.IncludeItemTypes.Contains("Series", StringComparer.OrdinalIgnoreCase);
        var mergedMode = wantMovies && wantSeries;

        List<CodecSearchItem> movieItems = [];
        int movieTotal = 0;
        List<CodecSearchItem> seriesItems = [];
        int seriesTotal = 0;

        if (wantMovies)
        {
            var matchingIds = await _store.GetMatchingItemIdsAsync(
                request.Codecs, ["Movie"], request.Language, request.Channels, cancellationToken).ConfigureAwait(false);

            (movieItems, movieTotal) = SearchMoviesAsync(
                matchingIds, request, user, limit, term, mergedMode);
        }

        if (wantSeries)
        {
            var seriesCounts = await _store.GetEpisodeCountsBySeriesAsync(
                request.Codecs, request.Language, request.Channels, cancellationToken).ConfigureAwait(false);

            (seriesItems, seriesTotal) = SearchSeriesAsync(
                seriesCounts, request, user, limit, term, mergedMode);
        }

        List<CodecSearchItem> results;
        int total;

        if (mergedMode)
        {
            results = [.. movieItems, .. seriesItems];
            results = SortMerged(results, request.SortBy, request.SortOrder);
            total = results.Count;
            results = results.Skip(request.StartIndex).Take(limit).ToList();
        }
        else if (wantMovies)
        {
            results = movieItems;
            total = movieTotal;
        }
        else
        {
            results = seriesItems;
            total = seriesTotal;
        }

        return new CodecSearchResponse
        {
            Items = results,
            StartIndex = request.StartIndex,
            Limit = limit,
            TotalRecordCount = total,
            IndexStatus = summary.Status.ToString(),
            LastScanCompletedUtc = summary.LastScanCompletedUtc
        };
    }

    private (List<CodecSearchItem> Items, int Total) SearchMoviesAsync(
        IReadOnlyList<Guid> matchingIds,
        CodecSearchRequest request,
        User? user,
        int limit,
        string? term,
        bool mergedMode)
    {
        if (matchingIds.Count == 0)
        {
            return ([], 0);
        }

        if (mergedMode || term is null)
        {
            // Merged mode loads full sets (global sort/page happens after
            // the merge). Without a term, single-type requests use
            // query-level pagination.
            var all = _libraryManager.GetItemsResult(new InternalItemsQuery
            {
                User = user,
                IncludeItemTypes = [BaseItemKind.Movie],
                ItemIds = matchingIds.ToArray(),
                SearchTerm = term,
                Years = request.Years.ToArray(),
                OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                Recursive = true
            });

            if (!mergedMode)
            {
                return (
                    ToMovieItems(all.Items, request.Codecs),
                    all.TotalRecordCount);
            }

            // Merged mode with a term: if the literal filter found nothing,
            // try the normalized scan before giving up.
            var items = all.Items.ToList();
            var total = all.TotalRecordCount;
            if (total == 0 && matchingIds.Count <= MaxInMemoryScanSize)
            {
                var full = _libraryManager.GetItemsResult(new InternalItemsQuery
                {
                    User = user,
                    IncludeItemTypes = [BaseItemKind.Movie],
                    ItemIds = matchingIds.ToArray(),
                    Years = request.Years.ToArray(),
                    OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                    Recursive = true
                });

                var norm = NormalizeForSearch(term);
                items = full.Items
                    .Where(i => NormalizeForSearch(i.Name).Contains(norm, StringComparison.Ordinal))
                    .ToList();
                total = items.Count;
            }

            return (ToMovieItems(items, request.Codecs), total);
        }

        // Single-type search with a term: fast path (literal contains,
        // query-level pagination) first; normalized in-memory fallback only
        // when the fast path finds nothing.
        var page = _libraryManager.GetItemsResult(new InternalItemsQuery
        {
            User = user,
            IncludeItemTypes = [BaseItemKind.Movie],
            ItemIds = matchingIds.ToArray(),
            SearchTerm = term,
            Years = request.Years.ToArray(),
            OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
            StartIndex = request.StartIndex,
            Limit = limit,
            Recursive = true
        });

        if (page.TotalRecordCount > 0)
        {
            return (ToMovieItems(page.Items, request.Codecs), page.TotalRecordCount);
        }

        if (matchingIds.Count > MaxInMemoryScanSize)
        {
            _logger.LogWarning(
                "Title search fallback skipped: {Count} codec-matched movies exceed the in-memory scan cap.",
                matchingIds.Count);
            return ([], 0);
        }

        var everything = _libraryManager.GetItemsResult(new InternalItemsQuery
        {
            User = user,
            IncludeItemTypes = [BaseItemKind.Movie],
            ItemIds = matchingIds.ToArray(),
            Years = request.Years.ToArray(),
            OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
            Recursive = true
        });

        var normalizedTerm = NormalizeForSearch(term);
        var filtered = everything.Items
            .Where(i => NormalizeForSearch(i.Name).Contains(normalizedTerm, StringComparison.Ordinal))
            .ToList();

        return (
            ToMovieItems(filtered.Skip(request.StartIndex).Take(limit), request.Codecs),
            filtered.Count);
    }

    private (List<CodecSearchItem> Items, int Total) SearchSeriesAsync(
        IReadOnlyList<SeriesEpisodeCount> seriesCounts,
        CodecSearchRequest request,
        User? user,
        int limit,
        string? term,
        bool mergedMode)
    {
        if (seriesCounts.Count == 0)
        {
            return ([], 0);
        }

        var countMap = seriesCounts.ToDictionary(c => c.SeriesId, c => c.EpisodeCount);

        if (mergedMode || term is null)
        {
            var all = _libraryManager.GetItemsResult(new InternalItemsQuery
            {
                User = user,
                IncludeItemTypes = [BaseItemKind.Series],
                ItemIds = countMap.Keys.ToArray(),
                SearchTerm = term,
                OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                Recursive = true
            });

            if (!mergedMode)
            {
                return (ToSeriesItems(all.Items, countMap), all.TotalRecordCount);
            }

            var items = all.Items.ToList();
            var total = all.TotalRecordCount;
            if (total == 0 && !string.IsNullOrEmpty(term))
            {
                // Series sets are small; the normalized fallback is always safe.
                var full = _libraryManager.GetItemsResult(new InternalItemsQuery
                {
                    User = user,
                    IncludeItemTypes = [BaseItemKind.Series],
                    ItemIds = countMap.Keys.ToArray(),
                    OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                    Recursive = true
                });

                var norm = NormalizeForSearch(term);
                items = full.Items
                    .Where(i => NormalizeForSearch(i.Name).Contains(norm, StringComparison.Ordinal))
                    .ToList();
                total = items.Count;
            }

            return (ToSeriesItems(items, countMap), total);
        }

        // Single-type search with a term: fast path first, normalized
        // fallback second (series sets are small).
        var page = _libraryManager.GetItemsResult(new InternalItemsQuery
        {
            User = user,
            IncludeItemTypes = [BaseItemKind.Series],
            ItemIds = countMap.Keys.ToArray(),
            SearchTerm = term,
            OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
            StartIndex = request.StartIndex,
            Limit = limit,
            Recursive = true
        });

        if (page.TotalRecordCount > 0)
        {
            return (ToSeriesItems(page.Items, countMap), page.TotalRecordCount);
        }

        var everything = _libraryManager.GetItemsResult(new InternalItemsQuery
        {
            User = user,
            IncludeItemTypes = [BaseItemKind.Series],
            ItemIds = countMap.Keys.ToArray(),
            OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
            Recursive = true
        });

        var normalizedTerm = NormalizeForSearch(term);
        var filtered = everything.Items
            .Where(i => NormalizeForSearch(i.Name).Contains(normalizedTerm, StringComparison.Ordinal))
            .ToList();

        return (
            ToSeriesItems(filtered.Skip(request.StartIndex).Take(limit), countMap),
            filtered.Count);
    }

    private List<CodecSearchItem> ToMovieItems(IEnumerable<BaseItem> items, IReadOnlyCollection<string> codecKeys)
    {
        var list = items.ToList();
        var tracks = _store.GetTracksForItemsAsync(list.Select(i => i.Id).ToList())
            .ConfigureAwait(false).GetAwaiter().GetResult();

        var tracksByItem = tracks
            .Where(t => codecKeys.Contains(t.CodecKey))
            .GroupBy(t => t.ItemId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return list.Select(item => new CodecSearchItem
        {
            ItemId = item.Id,
            ItemType = "Movie",
            Name = item.Name ?? string.Empty,
            Year = item.ProductionYear,
            MatchingTracks = tracksByItem.TryGetValue(item.Id, out var t)
                ? [.. t.Select(x => new MatchingTrack(x.CodecKey, x.DisplayName, x.Language, x.Channels, x.SpatialFormat))]
                : Array.Empty<MatchingTrack>()
        }).ToList();
    }

    private static List<CodecSearchItem> ToSeriesItems(IEnumerable<BaseItem> items, IReadOnlyDictionary<Guid, int> countMap)
    {
        return items.Select(item => new CodecSearchItem
        {
            ItemId = item.Id,
            ItemType = "Series",
            Name = item.Name ?? string.Empty,
            Year = item.ProductionYear,
            MatchingEpisodeCount = countMap.TryGetValue(item.Id, out var count) ? count : 0
        }).ToList();
    }

    private static IReadOnlyList<(ItemSortBy, SortOrder)> BuildOrderBy(string? sortBy, string? sortOrder)
    {
        var field = sortBy?.ToLowerInvariant() switch
        {
            "year" => ItemSortBy.ProductionYear,
            "datecreated" => ItemSortBy.DateCreated,
            _ => ItemSortBy.SortName
        };

        var order = string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase)
            ? SortOrder.Descending
            : SortOrder.Ascending;

        return [(field, order)];
    }

    private static List<CodecSearchItem> SortMerged(List<CodecSearchItem> items, string? sortBy, string? sortOrder)
    {
        return sortBy?.ToLowerInvariant() switch
        {
            "year" => sortOrder == "desc"
                ? items.OrderByDescending(i => i.Year ?? int.MinValue).ToList()
                : items.OrderBy(i => i.Year ?? int.MaxValue).ToList(),
            "datecreated" => items, // merged date-created ordering requires item data; fall back to name
            _ => sortOrder == "desc"
                ? items.OrderByDescending(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList()
                : items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList()
        };
    }
}
