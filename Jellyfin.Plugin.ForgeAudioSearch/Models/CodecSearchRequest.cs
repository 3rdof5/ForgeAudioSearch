namespace Jellyfin.Plugin.ForgeAudioSearch.Models;

/// <summary>
/// A codec search request (bound from query string).
/// </summary>
public sealed record CodecSearchRequest
{
    private const int MaxPageSize = 200;
    /// <summary>Gets the normalized codec keys (ANY/OR semantics). Required.</summary>
    public IReadOnlyList<string> Codecs { get; init; } = Array.Empty<string>();

    /// <summary>Gets the content types to include: Movie, Series, or both. Default: Movie.</summary>
    public IReadOnlyList<string> IncludeItemTypes { get; init; } = Array.Empty<string>();

    /// <summary>Gets an optional exact audio language filter.</summary>
    public string? Language { get; init; }

    /// <summary>Gets an optional exact channel count filter.</summary>
    public int? Channels { get; init; }

    /// <summary>Gets an optional title search term.</summary>
    public string? SearchTerm { get; init; }

    /// <summary>Gets optional production years.</summary>
    public IReadOnlyList<int> Years { get; init; } = Array.Empty<int>();

    /// <summary>Gets the result start index (default 0).</summary>
    public int StartIndex { get; init; }

    /// <summary>Gets the page size (default 50, capped at 200).</summary>
    public int Limit { get; init; } = 50;

    /// <summary>Gets the sort field: title (default), year, or datecreated.</summary>
    public string? SortBy { get; init; }

    /// <summary>Gets the sort order: asc (default) or desc.</summary>
    public string? SortOrder { get; init; }

    /// <summary>
    /// Validates and normalizes the request bounds.
    /// </summary>
    public void Validate()
    {
        if (Codecs.Count == 0)
        {
            throw new ArgumentException("At least one codec must be selected.");
        }

        if (StartIndex < 0)
        {
            throw new ArgumentException("startIndex must be >= 0.");
        }
    }

    /// <summary>
    /// Gets the validated page size (capped at <see cref="MaxPageSize"/>).
    /// </summary>
    public int EffectiveLimit => Limit is < 1 or > MaxPageSize ? Math.Clamp(Limit, 1, MaxPageSize) : Limit;
}
