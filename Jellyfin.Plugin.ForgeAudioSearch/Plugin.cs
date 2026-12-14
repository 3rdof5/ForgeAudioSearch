using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Serialization;
using Jellyfin.Plugin.ForgeAudioSearch.Configuration;

namespace Jellyfin.Plugin.ForgeAudioSearch;

/// <summary>
/// Main plugin class for Forge Audio Search.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">The Jellyfin application paths.</param>
    /// <param name="xmlSerializer">The XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the current plugin instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Forge Audio Search";

    /// <inheritdoc />
    public override string Description => "Indexes audio-stream metadata and provides an Audio Codec Search page (Forge Audio Search).";

    /// <inheritdoc />
    public override Guid Id => Guid.Parse("6BC6F03A-8073-4D60-94E5-80A5B92D282D");
}
