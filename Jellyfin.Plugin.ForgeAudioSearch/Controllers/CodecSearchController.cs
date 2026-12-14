using Jellyfin.Plugin.ForgeAudioSearch.Models;
using Jellyfin.Plugin.ForgeAudioSearch.Services;
using MediaBrowser.Controller.Net;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ForgeAudioSearch.Controllers;

/// <summary>
/// User-facing codec search endpoints. Every request is authorized against
/// the requesting user's library access (API keys = administrator scope).
/// </summary>
[ApiController]
[Authorize]
[Route("ForgeAudioSearch")]
public class CodecSearchController : ControllerBase
{
    private readonly SearchService _searchService;
    private readonly IAuthorizationContext _authorizationContext;

    /// <summary>
    /// Initializes a new instance of the <see cref="CodecSearchController"/> class.
    /// </summary>
    /// <param name="searchService">The search service.</param>
    /// <param name="authorizationContext">The authorization context.</param>
    public CodecSearchController(SearchService searchService, IAuthorizationContext authorizationContext)
    {
        _searchService = searchService;
        _authorizationContext = authorizationContext;
    }

    /// <summary>
    /// Gets the codec catalog (options + counts scoped to the requesting user).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The codec catalog.</returns>
    [HttpGet("Codecs")]
    public async Task<IActionResult> GetCodecs(CancellationToken cancellationToken)
    {
        var auth = await _authorizationContext.GetAuthorizationInfo(HttpContext).ConfigureAwait(false);
        return Ok(await _searchService.GetCodecCatalogAsync(auth, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Searches for movies/series by audio codec (ANY semantics).
    /// </summary>
    /// <param name="codecs">Comma-separated normalized codec keys (required).</param>
    /// <param name="includeItemTypes">Comma-separated: Movie and/or Series. Default: Movie.</param>
    /// <param name="language">Optional exact audio language.</param>
    /// <param name="channels">Optional exact channel count.</param>
    /// <param name="searchTerm">Optional title filter.</param>
    /// <param name="years">Optional comma-separated production years.</param>
    /// <param name="startIndex">Result start index.</param>
    /// <param name="limit">Page size (default 50, max 200).</param>
    /// <param name="sortBy">title (default), year, or datecreated.</param>
    /// <param name="sortOrder">asc (default) or desc.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The paged search response.</returns>
    [HttpGet("Items")]
    public async Task<IActionResult> SearchItems(
        [FromQuery] string codecs,
        [FromQuery] string? includeItemTypes = null,
        [FromQuery] string? language = null,
        [FromQuery] int? channels = null,
        [FromQuery] string? searchTerm = null,
        [FromQuery] string? years = null,
        [FromQuery] int startIndex = 0,
        [FromQuery] int limit = 50,
        [FromQuery] string? sortBy = null,
        [FromQuery] string? sortOrder = null,
        CancellationToken cancellationToken = default)
    {
        var auth = await _authorizationContext.GetAuthorizationInfo(HttpContext).ConfigureAwait(false);

        var request = new CodecSearchRequest
        {
            Codecs = ParseList(codecs),
            IncludeItemTypes = ParseList(includeItemTypes),
            Language = language,
            Channels = channels,
            SearchTerm = searchTerm,
            Years = ParseIntList(years),
            StartIndex = startIndex,
            Limit = limit,
            SortBy = sortBy,
            SortOrder = sortOrder
        };

        try
        {
            return Ok(await _searchService.SearchAsync(request, auth, cancellationToken).ConfigureAwait(false));
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
    }

    private static string[] ParseList(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static int[] ParseIntList(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Array.Empty<int>();
        }

        return value
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(v => int.TryParse(v, out _))
            .Select(int.Parse)
            .ToArray();
    }
}
