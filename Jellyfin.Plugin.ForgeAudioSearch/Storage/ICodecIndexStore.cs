using Jellyfin.Plugin.ForgeAudioSearch.Models;

namespace Jellyfin.Plugin.ForgeAudioSearch.Storage;

/// <summary>
/// A per-item index outcome row.
/// </summary>
public sealed record IndexedItemRecord
{
    /// <summary>Gets the item id.</summary>
    public required Guid ItemId { get; init; }

    /// <summary>Gets the item type ("Movie" or "Episode").</summary>
    public required string ItemType { get; init; }

    /// <summary>
    /// Gets the parent id for aggregation (series id for episodes; null for movies).
    /// </summary>
    public Guid? ParentId { get; init; }

    /// <summary>Gets the time the item was last indexed.</summary>
    public required DateTimeOffset LastIndexedUtc { get; init; }

    /// <summary>Gets the item index outcome ("Indexed" or "Failed").</summary>
    public required string IndexStatus { get; init; }

    /// <summary>Gets a bounded diagnostic error, when the item failed.</summary>
    public string? LastError { get; init; }
}

/// <summary>Codec count by distinct item.</summary>
public sealed record CodecCount(string Key, string DisplayName, int Count);

/// <summary>Count of distinct matching episodes for a parent series.</summary>
public sealed record SeriesEpisodeCount(Guid SeriesId, int EpisodeCount);

/// <summary>Persisted index metadata.</summary>
public sealed record IndexMetadata
{
    /// <summary>Gets the schema version.</summary>
    public required int SchemaVersion { get; init; }

    /// <summary>Gets the UTC time the last scan started, if any.</summary>
    public DateTimeOffset? LastScanStartedUtc { get; init; }

    /// <summary>Gets the UTC time the last scan completed, if any.</summary>
    public DateTimeOffset? LastScanCompletedUtc { get; init; }

    /// <summary>Gets the indexer version that last wrote the index.</summary>
    public required string IndexerVersion { get; init; }

    /// <summary>Gets the persisted overall status name.</summary>
    public required string OverallStatus { get; init; }
}

/// <summary>
/// Abstraction over the SQLite codec index.
/// </summary>
public interface ICodecIndexStore
{
    /// <summary>
    /// Initializes the database file, applies schema migrations, and sets
    /// overall status to NotInitialized if this is a fresh index.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task InitializeAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Replaces all indexed data for a single item in one transaction.
    /// </summary>
    /// <param name="item">The item outcome record.</param>
    /// <param name="tracks">The audio tracks for the item (empty when the item failed and has no tracks).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task ReplaceItemAsync(IndexedItemRecord item, IReadOnlyList<AudioTrackRecord> tracks, CancellationToken cancellationToken = default);

    /// <summary>Removes all records for items not in the supplied id set.</summary>
    /// <param name="retainedItemIds">Item ids to keep.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of items removed.</returns>
    Task<int> PurgeExceptAsync(IReadOnlyCollection<Guid> retainedItemIds, CancellationToken cancellationToken = default);

    /// <summary>Gets persisted index metadata.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The metadata.</returns>
    Task<IndexMetadata> GetMetadataAsync(CancellationToken cancellationToken = default);

    /// <summary>Records that a scan has started.</summary>
    /// <param name="startedUtc">UTC start time.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SetScanStartedAsync(DateTimeOffset startedUtc, CancellationToken cancellationToken = default);

    /// <summary>Records the outcome of a scan.</summary>
    /// <param name="completedUtc">UTC completion time.</param>
    /// <param name="status">The resulting overall status.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task SetScanCompletedAsync(DateTimeOffset completedUtc, IndexStatus status, CancellationToken cancellationToken = default);

    /// <summary>Gets codec counts (distinct items) across all indexed item types.</summary>
    /// <param name="itemIdsFilter">Optional set of item ids to restrict counts to (e.g. the requesting user's accessible items).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Counts by codec key.</returns>
    Task<IReadOnlyList<CodecCount>> GetCodecCountsAsync(IReadOnlyCollection<Guid>? itemIdsFilter = null, CancellationToken cancellationToken = default);

    /// <summary>Gets the number of indexed audio tracks.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The track count.</returns>
    Task<int> GetTrackCountAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets the number of indexed items.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The item count.</returns>
    Task<int> GetItemCountAsync(CancellationToken cancellationToken = default);

    /// <summary>Gets a bounded sample of indexed tracks (for diagnostics/fixtures).</summary>
    /// <param name="limit">Maximum rows to return.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Sample tracks.</returns>
    Task<IReadOnlyList<AudioTrackRecord>> GetSampleTracksAsync(int limit, CancellationToken cancellationToken = default);

    /// <summary>Gets the ids of up to <paramref name="limit"/> successfully indexed items.</summary>
    /// <param name="limit">Maximum ids.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Sample item ids.</returns>
    Task<IReadOnlyList<Guid>> GetSampleItemIdsAsync(int limit, CancellationToken cancellationToken = default);

    /// <summary>Deletes all indexed data for an item (track rows and item row).</summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets distinct item ids that own at least one audio track with any of
    /// the supplied codec keys (ANY/OR semantics), optionally limited to
    /// specific item types, a language, or a channel count.
    /// </summary>
    /// <param name="codecKeys">Normalized codec keys; must not be empty.</param>
    /// <param name="itemTypes">Optional item type filter ("Movie", "Episode").</param>
    /// <param name="language">Optional exact language filter.</param>
    /// <param name="channels">Optional exact channel count filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Matching item ids.</returns>
    Task<IReadOnlyList<Guid>> GetMatchingItemIdsAsync(
        IReadOnlyCollection<string> codecKeys,
        IReadOnlyCollection<string>? itemTypes = null,
        string? language = null,
        int? channels = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts distinct matching episodes per parent series id, for items
    /// indexed as episodes with a non-null parent.
    /// </summary>
    /// <param name="codecKeys">Normalized codec keys; must not be empty.</param>
    /// <param name="language">Optional exact language filter.</param>
    /// <param name="channels">Optional exact channel count filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Episode counts by series id.</returns>
    Task<IReadOnlyList<SeriesEpisodeCount>> GetEpisodeCountsBySeriesAsync(
        IReadOnlyCollection<string> codecKeys,
        string? language = null,
        int? channels = null,
        CancellationToken cancellationToken = default);

    /// <summary>Gets all indexed track records for the given item ids.</summary>
    /// <param name="itemIds">Item ids (bounded to a page size worth of items).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Track records.</returns>
    Task<IReadOnlyList<AudioTrackRecord>> GetTracksForItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default);
}
