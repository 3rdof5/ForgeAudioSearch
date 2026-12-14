using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ForgeAudioSearch.Controllers;

/// <summary>
/// Phase 0 spike controller: proves that a plugin-provided controller
/// with an authenticated endpoint compiles, loads, and routes on Jellyfin 12.
/// </summary>
[ApiController]
[Authorize]
[Route("ForgeAudioSearch")]
public class ForgeAudioSearchController : ControllerBase
{
    /// <summary>
    /// Simple status endpoint to verify the plugin is loaded and the request is authenticated.
    /// </summary>
    /// <returns>A minimal status response.</returns>
    [HttpGet("Status")]
    public IActionResult GetStatus()
    {
        return Ok(new
        {
            plugin = "Forge Audio Search",
            phase = "Phase 0 spike",
            authenticated = true
        });
    }
}
