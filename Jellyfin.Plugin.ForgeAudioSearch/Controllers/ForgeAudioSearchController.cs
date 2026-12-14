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
    /// The wrapper loads this via an authenticated ApiClient call, so the
    /// HTML stays behind authorization.
    /// </summary>
    /// <returns>The HTML page.</returns>
    [HttpGet("audio-codec-search")]
    public IActionResult GetAudioCodecSearchPage()
    {
        var stream = GetType().Assembly.GetManifestResourceStream("Jellyfin.Plugin.ForgeAudioSearch.Web.audio-codec-search.html");

        if (stream is null)
        {
            return NotFound();
        }

        // Cache-bust asset URLs with the assembly version.
        using var reader = new StreamReader(stream);
        var html = reader.ReadToEnd();
        html = html.Replace("%VERSION%", GetType().Assembly.GetName().Version?.ToString() ?? "0");

        // File-first override for the HTML shell itself.
        var assemblyLocation = Path.GetDirectoryName(GetType().Assembly.Location);
        if (!string.IsNullOrEmpty(assemblyLocation))
        {
            var filePath = Path.Combine(assemblyLocation, "audio-codec-search.html");
            if (!System.IO.File.Exists(filePath))
            {
                filePath = Path.Combine(assemblyLocation, "Web", "audio-codec-search.html");
            }

            if (System.IO.File.Exists(filePath))
            {
                html = System.IO.File.ReadAllText(filePath).Replace("%VERSION%", GetType().Assembly.GetName().Version?.ToString() ?? "0");
            }
        }

        var bytes = System.Text.Encoding.UTF8.GetBytes(html);
        return File(bytes, "text/html; charset=utf-8");
    }

    /// <summary>
    /// Page stylesheet. Anonymous by design: static asset with no user data,
    /// and the browser fetches link/script tags without the auth header.
    /// </summary>
    /// <returns>The stylesheet.</returns>
    [HttpGet("audio-codec-search.css")]
    [AllowAnonymous]
    public IActionResult GetStyleSheet()
    {
        return ServeResource("Jellyfin.Plugin.ForgeAudioSearch.Web.audio-codec-search.css", "text/css; charset=utf-8");
    }

    /// <summary>
    /// Page script. Anonymous by design (see stylesheet notes): contains no
    /// secrets — all API access happens through the host client session.
    /// </summary>
    /// <returns>The script.</returns>
    [HttpGet("audio-codec-search.js")]
    [AllowAnonymous]
    public IActionResult GetScript()
    {
        return ServeResource("Jellyfin.Plugin.ForgeAudioSearch.Web.audio-codec-search.js", "application/javascript; charset=utf-8");
    }

    /// <summary>
    /// Plugin logo (also used by the Dashboard and repository manifest).
    /// Anonymous static asset.
    /// </summary>
    /// <returns>The logo image.</returns>
    [HttpGet("logo")]
    [AllowAnonymous]
    public IActionResult GetLogo()
    {
        return ServeResource("Jellyfin.Plugin.ForgeAudioSearch.logo.png", "image/png");
    }

    private IActionResult ServeResource(string resourceName, string contentType)
    {
        // File-first: when the plugin folder contains the asset (e.g. an
        // updated Web/ file dropped in post-deploy), serve it directly —
        // page tweaks then need no restart. Embedded resources are the
        // fallback for clean installs.
        var assemblyLocation = Path.GetDirectoryName(GetType().Assembly.Location);
        if (!string.IsNullOrEmpty(assemblyLocation))
        {
            var fileName = resourceName.Split('.').Last() == "html" || resourceName.EndsWith(".html")
                ? "audio-codec-search.html"
                : resourceName.Split('.').Last() switch
                {
                    "css" => "audio-codec-search.css",
                    "js" => "audio-codec-search.js",
                    "png" => "logo.png",
                    _ => null
                };

            if (fileName is not null)
            {
                var direct = Path.Combine(assemblyLocation, fileName);
                if (System.IO.File.Exists(direct))
                {
                    return PhysicalFile(direct, contentType);
                }

                var inWeb = Path.Combine(assemblyLocation, "Web", fileName);
                if (System.IO.File.Exists(inWeb))
                {
                    return PhysicalFile(inWeb, contentType);
                }
            }
        }

        var stream = GetType().Assembly.GetManifestResourceStream(resourceName);

        if (stream is null)
        {
            return NotFound();
        }

        return File(stream, contentType);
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
