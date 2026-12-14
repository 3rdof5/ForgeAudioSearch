using Jellyfin.Plugin.ForgeAudioSearch.Services;

namespace Jellyfin.Plugin.ForgeAudioSearch;

/// <summary>
/// Kicks off the initial index scan at server startup without blocking it.
/// </summary>
public class IndexInitializationHostedService : IHostedService
{
    private readonly IndexingCoordinator _coordinator;

    /// <summary>
    /// Initializes a new instance of the <see cref="IndexInitializationHostedService"/> class.
    /// </summary>
    /// <param name="coordinator">The indexing coordinator.</param>
    public IndexInitializationHostedService(IndexingCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Fire and forget: a full scan must not block Jellyfin startup.
        _ = _coordinator.InitializeAndScanAsync();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
