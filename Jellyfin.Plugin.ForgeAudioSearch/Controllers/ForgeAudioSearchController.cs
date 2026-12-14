using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.ForgeAudioSearch.Controllers;

/// <summary>
/// Phase 0 spike controller: proves that a plugin-provided controller
/// with an authenticated endpoint compiles, loads, and routes on Jellyfin 12,
/// and serves the Plugin Pages-registered search page.
/// </summary>
[ApiController]
[Authorize]
[Route("ForgeAudioSearch")]
public class ForgeAudioSearchController : ControllerBase
{
    private const string PageResourceName = "Jellyfin.Plugin.ForgeAudioSearch.Web.audio-codec-search.html";
    private readonly ILogger<ForgeAudioSearchController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="ForgeAudioSearchController"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public ForgeAudioSearchController(ILogger<ForgeAudioSearchController> logger)
    {
        _logger = logger;
    }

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

    /// <summary>
    /// Serves the Audio Codec Search page registered with Plugin Pages.
    /// </summary>
    /// <returns>The HTML page.</returns>
    [HttpGet("audio-codec-search")]
    public IActionResult GetAudioCodecSearchPage()
    {
        Stream? stream = GetType().Assembly.GetManifestResourceStream(PageResourceName);

        if (stream is null)
        {
            return NotFound();
        }

        return File(stream, "text/html; charset=utf-8");
    }

    /// <summary>
    /// Manually (re-)attempts Plugin Pages registration. Useful if the
    /// automatic registration at startup could not find the Plugin Pages
    /// assembly (e.g. plugin load-order timing).
    /// </summary>
    /// <returns>Whether registration succeeded.</returns>
    [Authorize(Policy = "RequiresElevation")]
    [HttpPost("RegisterPage")]
    public IActionResult RegisterPage()
    {
        bool registered = PluginPagesRegistrationService.TryRegisterPage(_logger);
        return registered ? Ok(new { registered = true }) : StatusCode(503, new { registered = false });
    }
}
