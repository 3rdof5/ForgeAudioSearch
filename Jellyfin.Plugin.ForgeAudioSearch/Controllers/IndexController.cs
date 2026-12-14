using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ForgeAudioSearch.Controllers;

/// <summary>
/// Index administration endpoints.
/// </summary>
[ApiController]
[Authorize]
[Route("ForgeAudioSearch")]
public class IndexController : ControllerBase
{
    private readonly IndexingCoordinator _coordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="IndexController"/> class.
    /// </summary>
    /// <param name="coordinator">The indexing coordinator.</param>
    public IndexController(IndexingCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    /// <summary>
    /// Gets index status: overall state, last scan times, progress, and
    /// per-codec item counts.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The index summary.</returns>
    [HttpGet("IndexStatus")]
    public async Task<IActionResult> GetIndexStatus(CancellationToken cancellationToken)
    {
        return Ok(await _coordinator.GetSummaryAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Triggers a full reindex (administrator only). No-op while a scan is running.
    /// </summary>
    /// <returns>202 when started; 409 when a scan is already running.</returns>
    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("Reindex")]
    public async Task<IActionResult> Reindex()
    {
        var started = await _coordinator.StartFullScanAsync(HttpContext.RequestAborted).ConfigureAwait(false);
        return started
            ? Accepted(new { started = true })
            : Conflict(new { started = false, reason = "A scan is already running." });
    }
}
