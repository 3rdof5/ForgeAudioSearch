using Jellyfin.Plugin.ForgeAudioSearch.Services;
using MediaBrowser.Controller;

namespace Jellyfin.Plugin.ForgeAudioSearch;

/// <summary>
/// Kicks off the initial index scan at server startup (after the server
/// finishes initializing) without blocking it.
/// </summary>
public class IndexInitializationHostedService : IHostedService
{
    private readonly IndexingCoordinator _coordinator;
    private readonly IServerApplicationHost _applicationHost;

    /// <summary>
    /// Initializes a new instance of the <see cref="IndexInitializationHostedService"/> class.
    /// </summary>
    /// <param name="coordinator">The indexing coordinator.</param>
    /// <param name="applicationHost">The application host.</param>
    public IndexInitializationHostedService(IndexingCoordinator coordinator, IServerApplicationHost applicationHost)
    {
        _coordinator = coordinator;
        _applicationHost = applicationHost;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Fire and forget: a full scan must not block Jellyfin startup. The
        // scan waits for the server to finish initializing first — running
        // it too early can extract zero streams (items are not hydrated yet).
        _ = Task.Run(async () =>
        {
            try
            {
                while (!_applicationHost.CoreStartupHasCompleted)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("ForgeAudioSearch: startup gate error: " + ex.Message);
            }

            await _coordinator.InitializeAndScanAsync().ConfigureAwait(false);
        });

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
