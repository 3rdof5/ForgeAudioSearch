using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ForgeAudioSearch.Controllers;

/// <summary>
/// Temporary administrator diagnostics for Phase 1 bring-up. Removed before release.
/// </summary>
[ApiController]
[Authorize(Policy = "RequiresElevation")]
[Route("ForgeAudioSearch")]
public class DiagnosticsController : ControllerBase
{
    private readonly ICodecIndexStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly ILogger<DiagnosticsController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiagnosticsController"/> class.
    /// </summary>
    /// <param name="store">The codec index store.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="mediaSourceManager">The media source manager.</param>
    /// <param name="logger">The logger.</param>
    public DiagnosticsController(
        ICodecIndexStore store,
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        ILogger<DiagnosticsController> logger)
    {
        _store = store;
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _logger = logger;
    }

    /// <summary>
    /// Reports index row counts and, for a few indexed items, what each
    /// media-source API actually returns. Used to verify stream extraction
    /// against the running server.
    /// </summary>
    /// <returns>Diagnostics payload.</returns>
    [HttpGet("DebugDiagnostics")]
    public async Task<IActionResult> GetDiagnostics()
    {
        var trackCount = await _store.GetTrackCountAsync().ConfigureAwait(false);
        var itemCount = await _store.GetItemCountAsync().ConfigureAwait(false);
        var sampleTracks = await _store.GetSampleTracksAsync(10).ConfigureAwait(false);

        var itemDiagnostics = new List<object>();
        var sampleIds = await _store.GetSampleItemIdsAsync(3).ConfigureAwait(false);
        foreach (var id in sampleIds)
        {
            var item = _libraryManager.GetItemById(id);
            if (item is null)
            {
                itemDiagnostics.Add(new { itemId = id, error = "Item not found in library" });
                continue;
            }

            var staticSources = _mediaSourceManager.GetStaticMediaSources(item, enablePathSubstitution: false, user: null);
            var streamsByItemId = _mediaSourceManager.GetMediaStreams(id);

            itemDiagnostics.Add(new
            {
                itemId = id,
                itemType = item.GetType().Name,
                staticSourceCount = staticSources.Count,
                staticSourceDetails = staticSources.Select(s => new
                {
                    id = s.Id,
                    name = s.Name,
                    streamCount = s.MediaStreams.Count,
                    audioStreams = s.MediaStreams.Count(st => st.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio)
                }),
                getMediaStreamsCount = streamsByItemId.Count,
                getMediaStreamsAudio = streamsByItemId.Count(st => st.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio),
                streamSample = streamsByItemId
                    .Where(st => st.Type == MediaBrowser.Model.Entities.MediaStreamType.Audio)
                    .Take(3)
                    .Select(st => new { st.Codec, st.Profile, st.Language, st.Channels, st.ChannelLayout, st.IsDefault, st.IsExternal })
            });
        }

        return Ok(new
        {
            trackCount,
            itemCount,
            sampleTracks,
            itemDiagnostics
        });
    }
}
