using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Subscribes to Jellyfin library change events (ItemAdded/ItemUpdated/
/// ItemRemoved) and incrementally reindexes the affected items.
///
/// Event handlers only enqueue item ids (cheap, thread-safe). A background
/// loop drains the queue in batches after a debounce interval, so event
/// storms (e.g. a metadata refresh) collapse into one reindex per item.
/// Reindexing is idempotent: <see cref="ICodecIndexStore.ReplaceItemAsync"/>
/// replaces the item's records transactionally.
/// </summary>
public sealed class ItemChangeService : IHostedService, IDisposable
{
    private readonly ILibraryManager _libraryManager;
    private readonly IndexingCoordinator _coordinator;
    private readonly ItemChangeQueue _queue = new();
    private readonly ILogger<ItemChangeService> _logger;
    private readonly IServerApplicationHost _applicationHost;

    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private TimeSpan _debounce = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemChangeService"/> class.
    /// </summary>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="coordinator">The indexing coordinator.</param>
    /// <param name="applicationHost">The application host (startup readiness).</param>
    /// <param name="logger">The logger.</param>
    public ItemChangeService(
        ILibraryManager libraryManager,
        IndexingCoordinator coordinator,
        IServerApplicationHost applicationHost,
        ILogger<ItemChangeService> logger)
    {
        _libraryManager = libraryManager;
        _coordinator = coordinator;
        _applicationHost = applicationHost;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded += OnItemChanged;
        _libraryManager.ItemUpdated += OnItemChanged;
        _libraryManager.ItemRemoved += OnItemRemoved;

        _loopCts = new CancellationTokenSource();
        _loopTask = Task.Run(() => ProcessLoopAsync(_loopCts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _libraryManager.ItemAdded -= OnItemChanged;
        _libraryManager.ItemUpdated -= OnItemChanged;
        _libraryManager.ItemRemoved -= OnItemRemoved;

        if (_loopCts is not null)
        {
            _loopCts.Cancel();
            try
            {
                if (_loopTask is not null)
                {
                    await _loopTask.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // expected on shutdown
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _loopCts?.Dispose();
    }

    private void OnItemChanged(object? sender, ItemChangeEventArgs e)
    {
        if (e.Item is not (Movie or Episode))
        {
            return;
        }

        _queue.Enqueue(e.Item.Id);
    }

    private void OnItemRemoved(object? sender, ItemChangeEventArgs e)
    {
        _queue.Enqueue(e.Item.Id);
    }

    private async Task ProcessLoopAsync(CancellationToken cancellationToken)
    {
        // Wait for the server to finish initializing before processing
        // changes; events during boot are covered by the initial full scan.
        try
        {
            while (!_applicationHost.CoreStartupHasCompleted)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _logger.LogInformation("Incremental indexing active (listening for library changes).");

        while (!cancellationToken.IsCancellationRequested)
        {
            var waited = false;
            try
            {
                await Task.Delay(_debounce, cancellationToken).ConfigureAwait(false);

                var batch = _queue.Drain(200);
                if (batch.Count == 0)
                {
                    continue;
                }

                _logger.LogDebug("Reindexing {Count} changed item(s).", batch.Count);
                foreach (var itemId in batch)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    // Give the debounce a chance to collapse bursts inside a batch.
                    if (_queue.Count > 0 && !waited)
                    {
                        waited = true;
                    }

                    await _coordinator.ReindexItemAsync(itemId, CancellationToken.None).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Incremental reindexing iteration failed; continuing.");
            }
        }
    }
}
