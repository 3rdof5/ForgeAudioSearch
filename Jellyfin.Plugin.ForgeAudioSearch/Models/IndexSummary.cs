namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// Point-in-time snapshot of index health, reported by the status endpoint.
/// </summary>
public sealed record IndexSummary
{
    /// <summary>Gets the overall index status.</summary>
    public required IndexStatus Status { get; init; }

    /// <summary>Gets the UTC time the last (or current) scan started.</summary>
    public DateTimeOffset? LastScanStartedUtc { get; init; }

    /// <summary>Gets the UTC time the last scan completed, if it did.</summary>
    public DateTimeOffset? LastScanCompletedUtc { get; init; }

    /// <summary>Gets the number of items processed so far (during a run) or in the last completed scan.</summary>
    public int? ProcessedItemCount { get; init; }

    /// <summary>Gets the total number of eligible items discovered by the current/last scan.</summary>
    public int? TotalItemCount { get; init; }

    /// <summary>Gets the number of items that failed to index.</summary>
    public int? FailedItemCount { get; init; }

    /// <summary>Gets the last scan error, if any (bounded, non-sensitive text).</summary>
    public string? LastError { get; init; }

    /// <summary>Gets distinct-item counts per normalized codec key.</summary>
    public IReadOnlyDictionary<string, int> CodecCounts { get; init; } = new Dictionary<string, int>();
}
