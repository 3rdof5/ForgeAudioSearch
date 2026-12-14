using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.ForgeAudioSearch.Models;
using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Net;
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
    /// Normalizes a string for title matching: lowercase, alphanumeric-only.
    /// Lets "spiderman" match "Spider-Man: No Way Home" (spec §3.2 title
    /// search usability).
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

        int movieTotal;
        int seriesTotal;

        var wantMovies = request.IncludeItemTypes.Count == 0 || request.IncludeItemTypes.Contains("Movie", StringComparer.OrdinalIgnoreCase);
        var wantSeries = request.IncludeItemTypes.Count == 0 || request.IncludeItemTypes.Contains("Series", StringComparer.OrdinalIgnoreCase);

        var codecKeys = request.Codecs;
        var results = new List<CodecSearchItem>();

        if (wantMovies)
        {
            var matchingIds = await _store.GetMatchingItemIdsAsync(
                codecKeys, ["Movie"], request.Language, request.Channels, cancellationToken).ConfigureAwait(false);

            if (matchingIds.Count > 0)
            {
                if (wantSeries)
                {
                    // Combined movie+series requests merge both result sets
                    // (no query-level pagination); filter/sort/page in memory.
                    var all = _libraryManager.GetItemsResult(new InternalItemsQuery
                    {
                        User = user,
                        IncludeItemTypes = [BaseItemKind.Movie],
                        ItemIds = matchingIds.ToArray(),
                        Years = request.Years.ToArray(),
                        Recursive = true
                    });

                    results.AddRange(ToMovieItems(all.Items, codecKeys));
                    movieTotal = all.TotalRecordCount;
                }
                else if (!string.IsNullOrEmpty(request.SearchTerm))
                {
                    // Title filtering is done in memory with normalized
                    // comparison so "spiderman" matches "Spider-Man" etc.
                    var all = _libraryManager.GetItemsResult(new InternalItemsQuery
                    {
                        User = user,
                        IncludeItemTypes = [BaseItemKind.Movie],
                        ItemIds = matchingIds.ToArray(),
                        Years = request.Years.ToArray(),
                        OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                        Recursive = true
                    });

                    var term = NormalizeForSearch(request.SearchTerm);
                    var filtered = all.Items
                        .Where(i => NormalizeForSearch(i.Name).Contains(term, StringComparison.Ordinal))
                        .ToList();

                    movieTotal = filtered.Count;
                    results.AddRange(ToMovieItems(
                        filtered.Skip(request.StartIndex).Take(limit),
                        codecKeys));
                }
                else
                {
                    var page = _libraryManager.GetItemsResult(new InternalItemsQuery
                    {
                        User = user,
                        IncludeItemTypes = [BaseItemKind.Movie],
                        ItemIds = matchingIds.ToArray(),
                        Years = request.Years.ToArray(),
                        OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                        StartIndex = request.StartIndex,
                        Limit = limit,
                        Recursive = true
                    });

                    results.AddRange(ToMovieItems(page.Items, codecKeys));
                    movieTotal = page.TotalRecordCount;
                }
            }
            else
            {
                movieTotal = 0;
            }
        }
        else
        {
            movieTotal = 0;
        }

        if (wantSeries)
        {
            var seriesCounts = await _store.GetEpisodeCountsBySeriesAsync(
                codecKeys, request.Language, request.Channels, cancellationToken).ConfigureAwait(false);

            if (seriesCounts.Count > 0)
            {
                var countMap = seriesCounts.ToDictionary(c => c.SeriesId, c => c.EpisodeCount);

                var query = new InternalItemsQuery
                {
                    User = user,
                    IncludeItemTypes = [BaseItemKind.Series],
                    ItemIds = countMap.Keys.ToArray(),
                    OrderBy = BuildOrderBy(request.SortBy, request.SortOrder),
                    Recursive = true
                };

                if (wantMovies)
                {
                    var allSeries = _libraryManager.GetItemsResult(query);
                    results.AddRange(ToSeriesItems(allSeries.Items, countMap));
                    seriesTotal = allSeries.TotalRecordCount;
                }
                else if (!string.IsNullOrEmpty(request.SearchTerm))
                {
                    // Normalized in-memory title matching (see movie branch).
                    var allSeries = _libraryManager.GetItemsResult(query);
                    var term = NormalizeForSearch(request.SearchTerm);
                    var filtered = allSeries.Items
                        .Where(i => NormalizeForSearch(i.Name).Contains(term, StringComparison.Ordinal))
                        .ToList();

                    seriesTotal = filtered.Count;
                    results.AddRange(ToSeriesItems(
                        filtered.Skip(request.StartIndex).Take(limit),
                        countMap));
                }
                else
                {
                    query.StartIndex = request.StartIndex;
                    query.Limit = limit;
                    var page = _libraryManager.GetItemsResult(query);
                    results.AddRange(ToSeriesItems(page.Items, countMap));
                    seriesTotal = page.TotalRecordCount;
                }
            }
            else
            {
                seriesTotal = 0;
            }
        }
        else
        {
            seriesTotal = 0;
        }

        var total = movieTotal + seriesTotal;

        if (wantMovies && wantSeries)
        {
            // Normalized title filter over the merged set, then global sort
            // and pagination.
            if (!string.IsNullOrEmpty(request.SearchTerm))
            {
                var term = NormalizeForSearch(request.SearchTerm);
                results = results
                    .Where(i => NormalizeForSearch(i.Name).Contains(term, StringComparison.Ordinal))
                    .ToList();
            }

            results = SortMerged(results, request.SortBy, request.SortOrder);
            total = results.Count;
            results = results.Skip(request.StartIndex).Take(limit).ToList();
        }

        return new CodecSearchResponse
        {
            Items = results,
            StartIndex = request.StartIndex,
            Limit = request.Limit,
            TotalRecordCount = total,
            IndexStatus = summary.Status.ToString(),
            LastScanCompletedUtc = summary.LastScanCompletedUtc
        };
    }

    private List<CodecSearchItem> ToMovieItems(IEnumerable<BaseItem> items, IReadOnlyCollection<string> codecKeys)
    {
        var list = items.ToList();
        var byId = list.Select(i => i.Id).ToList();
        var tracks = _store.GetTracksForItemsAsync(byId).ConfigureAwait(false).GetAwaiter().GetResult();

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
                ? t.Select(x => new MatchingTrack(x.CodecKey, x.DisplayName, x.Language, x.Channels, x.SpatialFormat)).ToList()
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
