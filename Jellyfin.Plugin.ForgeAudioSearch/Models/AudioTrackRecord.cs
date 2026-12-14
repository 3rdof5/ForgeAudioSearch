namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// A single indexed audio stream for an item. One row per
/// (ItemId, MediaSourceId, StreamIndex).
/// </summary>
public sealed record AudioTrackRecord
{
    /// <summary>Gets the id of the owning item (movie or episode).</summary>
    public required Guid ItemId { get; init; }

    /// <summary>Gets the item type ("Movie" or "Episode").</summary>
    public required string ItemType { get; init; }

    /// <summary>Gets the media source id that owns the stream.</summary>
    public required string MediaSourceId { get; init; }

    /// <summary>Gets the stream index within the media source.</summary>
    public required int StreamIndex { get; init; }

    /// <summary>Gets the raw codec identifier as reported by Jellyfin.</summary>
    public required string CodecRaw { get; init; }

    /// <summary>Gets the normalized stable codec key used for filtering.</summary>
    public required string CodecKey { get; init; }

    /// <summary>Gets the human-readable codec label.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the audio language (3-letter code where available).</summary>
    public string? Language { get; init; }

    /// <summary>Gets the channel count.</summary>
    public int? Channels { get; init; }

    /// <summary>Gets the channel layout.</summary>
    public string? ChannelLayout { get; init; }

    /// <summary>Gets a value indicating whether the stream is the default track.</summary>
    public bool IsDefault { get; init; }

    /// <summary>Gets a value indicating whether the stream is an external file.</summary>
    public bool IsExternal { get; init; }

    /// <summary>
    /// Gets a value indicating whether the track is commentary. Not reliably
    /// exposed by Jellyfin metadata; null means unknown.
    /// </summary>
    public bool? IsCommentary { get; init; }

    /// <summary>
    /// Gets the spatial/object-based audio format when Jellyfin metadata
    /// reliably identifies it ("dolby-atmos", "dts-x"), otherwise null.
    /// </summary>
    public string? SpatialFormat { get; init; }

    /// <summary>Gets the time the record was indexed.</summary>
    public required DateTimeOffset LastIndexedUtc { get; init; }
}
