using System.Reflection;
using System.Runtime.Loader;
using Newtonsoft.Json.Linq;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Registers this plugin's pages with the Plugin Pages plugin
/// (https://github.com/IAmParadox27/jellyfin-plugin-pages).
///
/// Plugin Pages must remain optional: if its assembly is not loaded, we log a
/// warning and keep indexing/API functionality operational (spec §8).
/// The integration mirrors the proven pattern in
/// jellyfin-plugin-home-sections (Services/StartupService.cs) and uses only
/// the documented public entry point, PluginInterface.RegisterPage.
/// </summary>
public static class PluginPagesRegistrationService
{
    private const string PluginPagesInterfaceType = "Jellyfin.Plugin.PluginPages.PluginInterface";
    private const string PageId = "forge-audio-search";

    /// <summary>
    /// Attempts to register the Audio Codec Search page with Plugin Pages.
    /// </summary>
    /// <param name="logger">Logger for diagnostics (no secrets).</param>
    /// <returns><c>true</c> if the page was registered.</returns>
    public static bool TryRegisterPage(ILogger logger)
    {
        Assembly? pluginPagesAssembly = AssemblyLoadContext.All
            .SelectMany(static x => x.Assemblies)
            .FirstOrDefault(static x => x.FullName?.Contains("Jellyfin.Plugin.PluginPages") ?? false);

        if (pluginPagesAssembly is null)
        {
            logger.LogWarning(
                "Plugin Pages plugin is not loaded. The Audio Codec Search page will not appear in navigation, but indexing and API functionality remain operational.");
            return false;
        }

        Type? pluginInterface = pluginPagesAssembly.GetType(PluginPagesInterfaceType);
        MethodInfo? registerPage = pluginInterface?.GetMethod("RegisterPage");

        if (registerPage is null)
        {
            logger.LogWarning(
                "Plugin Pages assembly was found but does not expose PluginInterface.RegisterPage. Installed version may be incompatible.");
            return false;
        }

        // Payload model (v3.x): Id, Url, DisplayText, Icon; optional
        // IsEnabledAssembly/Class/Method are not used here.
        var payload = new JObject
        {
            ["Id"] = PageId,
            ["Url"] = "/ForgeAudioSearch/audio-codec-search",
            ["DisplayText"] = "Audio Codec Search",
            ["Icon"] = "graphic_eq"
        };

        try
        {
            registerPage.Invoke(null, new object?[] { payload });
            logger.LogInformation("Registered Audio Codec Search page with Plugin Pages.");
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                ex,
                "Failed to register the Audio Codec Search page with Plugin Pages. Indexing and API functionality remain operational.");
            return false;
        }
    }
}
