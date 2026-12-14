using Jellyfin.Data.Enums;
using Jellyfin.Plugin.ForgeAudioSearch.Models;
using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ForgeAudioSearch.Services;

/// <summary>
/// Coordinates full library scans: discovery, extraction, storage, progress,
/// and error tracking. Prevents overlapping scans, is idempotent, and records
/// per-item failures without aborting the scan.
/// </summary>
public sealed class IndexingCoordinator
{
    private const int PageSize = 500;

    private readonly ICodecIndexStore _store;
    private readonly ILibraryManager _libraryManager;
    private readonly AudioStreamExtractor _extractor;
    private readonly ILogger<IndexingCoordinator> _logger;

    private readonly SemaphoreSlim _scanLock = new(1, 1);
    private CancellationTokenSource? _scanCts;
    private volatile IndexSummary _summary = new() { Status = IndexStatus.NotInitialized };

    /// <summary>
    /// Initializes a new instance of the <see cref="IndexingCoordinator"/> class.
    /// </summary>
    /// <param name="store">The codec index store.</param>
    /// <param name="libraryManager">The library manager.</param>
    /// <param name="extractor">The audio stream extractor.</param>
    /// <param name="logger">The logger.</param>
    public IndexingCoordinator(
        ICodecIndexStore store,
        ILibraryManager libraryManager,
        AudioStreamExtractor extractor,
        ILogger<IndexingCoordinator> logger)
    {
        _store = store;
        _libraryManager = libraryManager;
        _extractor = extractor;
        _logger = logger;
    }

    /// <summary>Gets a value indicating whether a scan is currently running.</summary>
    public bool IsScanning => _summary.Status == IndexStatus.Running;

    /// <summary>
    /// Gets a status summary, refreshing codec counts from the store unless
    /// a scan is running (during a scan counts are meaningless).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The current summary.</returns>
    public async Task<IndexSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var current = _summary;
        if (current.Status != IndexStatus.Running && current.Status != IndexStatus.NotInitialized)
        {
            var counts = await _store.GetCodecCountsAsync(null, cancellationToken).ConfigureAwait(false);
            return current with
            {
                CodecCounts = counts.ToDictionary(c => c.Key, c => c.Count)
            };
        }

        return current;
    }

    /// <summary>
    /// Indexes (or re-indexes) a single item by id, using the shared
    /// idempotent write path. Items that no longer exist or are not
    /// movies/episodes are removed from the index.
    /// </summary>
    /// <param name="itemId">The item id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A task.</returns>
    public async Task ReindexItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        var item = _libraryManager.GetItemById(itemId);
        if (item is null)
        {
            await _store.DeleteItemAsync(itemId, cancellationToken).ConfigureAwait(false);
            return;
        }

        await IndexItemAsync(item, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Indexes a single loaded item: extract audio tracks and replace the
    /// item's indexed records. Never throws for extraction failures —
    /// failures are recorded as item status.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> when the item indexed successfully.</returns>
    private async Task<bool> IndexItemAsync(BaseItem item, CancellationToken cancellationToken)
    {
        try
        {
            var indexedUtc = DateTimeOffset.UtcNow;
            var (itemType, tracks) = _extractor.Extract(item, indexedUtc);
            await _store.ReplaceItemAsync(
                new IndexedItemRecord
                {
                    ItemId = item.Id,
                    ItemType = itemType,
                    ParentId = item is Episode episode && episode.SeriesId != Guid.Empty ? episode.SeriesId : null,
                    LastIndexedUtc = indexedUtc,
                    IndexStatus = "Indexed"
                },
                tracks,
                cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to index item {ItemId} ({ItemName})", item.Id, item.Name);

            try
            {
                await _store.ReplaceItemAsync(
                    new IndexedItemRecord
                    {
                        ItemId = item.Id,
                        ItemType = item is Episode ? "Episode" : "Movie",
                        ParentId = item is Episode ep && ep.SeriesId != Guid.Empty ? ep.SeriesId : null,
                        LastIndexedUtc = DateTimeOffset.UtcNow,
                        IndexStatus = "Failed",
                        LastError = Truncate(ex.Message, 500)
                    },
                    Array.Empty<AudioTrackRecord>(),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception innerEx)
            {
                _logger.LogWarning(innerEx, "Could not record failure for item {ItemId}", item.Id);
            }

            return false;
        }
    }

    /// <summary>
    /// Initializes the index and starts a full scan in the background without
    /// blocking the caller (Jellyfin startup must not be blocked, spec §11).
    /// </summary>
    /// <returns>A task that completes when initialization has been kicked off.</returns>
    public Task InitializeAndScanAsync()
    {
        return Task.Run(async () =>
        {
            try
            {
                await _store.InitializeAsync().ConfigureAwait(false);
                var metadata = await _store.GetMetadataAsync().ConfigureAwait(false);
                _summary = new IndexSummary
                {
                    Status = IndexStatus.NotInitialized,
                    LastScanStartedUtc = metadata.LastScanStartedUtc,
                    LastScanCompletedUtc = metadata.LastScanCompletedUtc,
                    LastError = metadata.OverallStatus is "Incomplete" or "Failed" or "Running"
                        ? "The previous scan did not finish; a new scan is starting."
                        : null
                };

                _logger.LogInformation("Starting initial audio codec index scan.");
                await StartFullScanAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Never leave index-availability state silent: migrations or
                // metadata reads failing here must be visible in the log.
                _logger.LogError(ex, "Audio codec index initialization failed; the index is unavailable until a successful scan runs.");
                _summary = new IndexSummary
                {
                    Status = IndexStatus.Failed,
                    LastError = "Index initialization failed: " + Truncate(ex.Message, 200)
                };
            }
        });
    }

    /// <summary>
    /// Starts a full scan if none is running. Returns immediately; the scan
    /// proceeds in the background.
    /// </summary>
    /// <param name="cancellationToken">Token used to start the scan work, not to cancel it.</param>
    /// <returns><c>true</c> if a scan was started; <c>false</c> if one is already running.</returns>
    public async Task<bool> StartFullScanAsync(CancellationToken cancellationToken = default)
    {
        if (!await _scanLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            _logger.LogWarning("A full scan is already running; ignoring the request.");
            return false;
        }

        _scanCts = new CancellationTokenSource();
        var cts = _scanCts;

        _ = Task.Run(() => RunScanAsync(cts.Token), CancellationToken.None)
            .ContinueWith(
                _ => { _scanLock.Release(); cts.Dispose(); },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

        return true;
    }

    private async Task RunScanAsync(CancellationToken cancellationToken)
    {
        var startedUtc = DateTimeOffset.UtcNow;
        await _store.SetScanStartedAsync(startedUtc, cancellationToken).ConfigureAwait(false);
        _summary = new IndexSummary
        {
            Status = IndexStatus.Running,
            LastScanStartedUtc = startedUtc
        };

        var failed = 0;
        var processed = 0;
        var total = 0;
        string? lastError = null;
        var seenIds = new List<Guid>();

        try
        {
            var processedInPass = 0;
            while (true)
            {
                var query = new InternalItemsQuery
                {
                    IncludeItemTypes = [BaseItemKind.Movie, BaseItemKind.Episode],
                    StartIndex = processedInPass,
                    Limit = PageSize
                };

                var page = _libraryManager.GetItemsResult(query);
                total = page.TotalRecordCount;

                if (page.Items.Count == 0)
                {
                    break;
                }

                foreach (var item in page.Items)
                {
                    if (item is not (MediaBrowser.Controller.Entities.Movies.Movie or Episode))
                    {
                        processedInPass++;
                        continue;
                    }

                    seenIds.Add(item.Id);
                    var ok = await IndexItemAsync(item, cancellationToken).ConfigureAwait(false);
                    if (!ok)
                    {
                        failed++;
                        lastError = lastError ?? $"Item {item.Id} failed to index; see per-item record.";
                    }

                    processed++;
                    processedInPass++;
                }

                if (page.Items.Count < PageSize)
                {
                    break;
                }
            }

            var purged = await _store.PurgeExceptAsync(seenIds, cancellationToken).ConfigureAwait(false);
            var completedUtc = DateTimeOffset.UtcNow;
            var status = failed > 0 ? IndexStatus.Incomplete : IndexStatus.Complete;

            await _store.SetScanCompletedAsync(completedUtc, status, cancellationToken).ConfigureAwait(false);
            _summary = new IndexSummary
            {
                Status = status,
                LastScanStartedUtc = startedUtc,
                LastScanCompletedUtc = completedUtc,
                ProcessedItemCount = processed,
                TotalItemCount = total,
                FailedItemCount = failed,
                LastError = lastError
            };

            _logger.LogInformation(
                "Audio codec index scan complete: {Processed}/{Total} items indexed ({Failed} failed, {Purged} stale rows removed).",
                processed, total, failed, purged);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Audio codec index scan was cancelled.");
            await _store.SetScanCompletedAsync(DateTimeOffset.UtcNow, IndexStatus.Incomplete, CancellationToken.None).ConfigureAwait(false);
            _summary = _summary with { Status = IndexStatus.Incomplete, LastError = "Scan cancelled." };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Audio codec index scan failed.");
            await _store.SetScanCompletedAsync(DateTimeOffset.UtcNow, IndexStatus.Failed, CancellationToken.None).ConfigureAwait(false);
            _summary = _summary with { Status = IndexStatus.Failed, LastError = Truncate(ex.Message, 300) };
        }
    }

    private static string Truncate(string value, int maxLength) =>
        string.IsNullOrEmpty(value) || value.Length <= maxLength ? value : value[..maxLength];
}
