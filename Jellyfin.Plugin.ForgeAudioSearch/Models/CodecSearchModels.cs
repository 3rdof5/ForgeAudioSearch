using Jellyfin.Plugin.ForgeAudioSearch.Storage;

namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// An audio track that matched the search, as returned to the client.
/// </summary>
/// <param name="CodecKey">Normalized codec key.</param>
/// <param name="DisplayName">Human-readable codec label.</param>
/// <param name="Language">Track language, if known.</param>
/// <param name="Channels">Channel count, if known.</param>
/// <param name="SpatialFormat">Spatial format ("dolby-atmos", "dts-x"), if identified.</param>
public sealed record MatchingTrack(string CodecKey, string DisplayName, string? Language, int? Channels, string? SpatialFormat = null);

/// <summary>
/// A search result item. For movies, <see cref="MatchingTracks"/> lists the
/// tracks that matched. For series, <see cref="MatchingEpisodeCount"/> is the
/// number of episodes with at least one matching track — it never implies the
/// whole series has the codec (spec §5.6).
/// </summary>
public sealed record CodecSearchItem
{
    /// <summary>Gets the Jellyfin item id (movie or series).</summary>
    public required Guid ItemId { get; init; }

    /// <summary>Gets the result type ("Movie" or "Series").</summary>
    public required string ItemType { get; init; }

    /// <summary>Gets the item name.</summary>
    public required string Name { get; init; }

    /// <summary>Gets the production year, if known.</summary>
    public int? Year { get; init; }

    /// <summary>Gets the matching audio tracks (movies only).</summary>
    public IReadOnlyList<MatchingTrack> MatchingTracks { get; init; } = Array.Empty<MatchingTrack>();

    /// <summary>Gets the number of matching episodes (series only).</summary>
    public int? MatchingEpisodeCount { get; init; }
}

/// <summary>Paged search response.</summary>
public sealed record CodecSearchResponse
{
    /// <summary>Gets the result page.</summary>
    public required IReadOnlyList<CodecSearchItem> Items { get; init; }

    /// <summary>Gets the requested start index.</summary>
    public required int StartIndex { get; init; }

    /// <summary>Gets the requested page limit.</summary>
    public required int Limit { get; init; }

    /// <summary>Gets the total result count after all filters and authorization.</summary>
    public required int TotalRecordCount { get; init; }

    /// <summary>Gets the current index status name.</summary>
    public required string IndexStatus { get; init; }

    /// <summary>Gets the last completed scan time, if any.</summary>
    public DateTimeOffset? LastScanCompletedUtc { get; init; }
}

/// <summary>Codec catalog response (options + counts for the current user's scope).</summary>
public sealed record CodecCatalogResponse
{
    /// <summary>Gets the codec options with counts.</summary>
    public required IReadOnlyList<CodecCount> Items { get; init; }

    /// <summary>Gets the current index status name.</summary>
    public required string IndexStatus { get; init; }

    /// <summary>Gets the last completed scan time, if any.</summary>
    public DateTimeOffset? LastScanCompletedUtc { get; init; }
}
