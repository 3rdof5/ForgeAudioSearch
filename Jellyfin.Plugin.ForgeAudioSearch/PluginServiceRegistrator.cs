using Jellyfin.Plugin.ForgeAudioSearch.Services;
using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Controller;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.ForgeAudioSearch;

/// <summary>
/// Registers plugin services with Jellyfin's DI container.
/// Minimal for Phase 0; expanded as indexing services are added.
/// </summary>
/// <remarks>
/// Note (Jellyfin 12.x): this interface moved from MediaBrowser.Common.Plugins
/// to MediaBrowser.Controller.Plugins, and RegisterServices gained an
/// IServerApplicationHost parameter.
/// </remarks>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<ICodecIndexStore, SqliteCodecIndexStore>();
        serviceCollection.AddSingleton<AudioStreamExtractor>();
        serviceCollection.AddSingleton<IndexingCoordinator>();
        serviceCollection.AddSingleton<ItemChangeQueue>();
        serviceCollection.AddSingleton<SearchService>();

        serviceCollection.AddHostedService<PageRegistrationHostedService>();
        serviceCollection.AddHostedService<IndexInitializationHostedService>();
        serviceCollection.AddHostedService<ItemChangeService>();
    }
}
