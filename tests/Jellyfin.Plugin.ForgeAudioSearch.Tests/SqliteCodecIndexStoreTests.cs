using Jellyfin.Plugin.ForgeAudioSearch.Models;
using Jellyfin.Plugin.ForgeAudioSearch.Storage;
using MediaBrowser.Common.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.ForgeAudioSearch.Tests;

/// <summary>
/// Integration-style tests for the SQLite codec index store, run against a
/// temporary database file.
/// </summary>
public class SqliteCodecIndexStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "forge-audio-tests-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteCodecIndexStore _store;

    public SqliteCodecIndexStoreTests()
    {
        Directory.CreateDirectory(_tempDir);
        _store = new SqliteCodecIndexStore(new TestApplicationPaths(_tempDir), NullLogger<SqliteCodecIndexStore>.Instance);
        _store.InitializeAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, true); } catch { /* best effort */ }
    }

    private static AudioTrackRecord Track(Guid itemId, string codecKey, string mediaSourceId = "0", int streamIndex = 1, string? language = null) => new()
    {
        ItemId = itemId,
        ItemType = "Movie",
        MediaSourceId = mediaSourceId,
        StreamIndex = streamIndex,
        CodecRaw = "raw-" + codecKey,
        CodecKey = codecKey,
        DisplayName = codecKey,
        Language = language,
        Channels = 6,
        ChannelLayout = "5.1",
        IsDefault = false,
        IsExternal = false,
        IsCommentary = null,
        LastIndexedUtc = DateTimeOffset.UtcNow
    };

    private static IndexedItemRecord ItemRecord(Guid itemId) => new()
    {
        ItemId = itemId,
        ItemType = "Movie",
        ParentId = null,
        LastIndexedUtc = DateTimeOffset.UtcNow,
        IndexStatus = "Indexed"
    };

    [Fact]
    public async Task ReplaceItem_IsIdempotent_NoDuplicatesOnReindex()
    {
        var id = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(id), [Track(id, "truehd", streamIndex: 1), Track(id, "eac3", streamIndex: 2)]);

        // Re-index with different track set: the removed track must disappear.
        await _store.ReplaceItemAsync(ItemRecord(id), [Track(id, "flac", streamIndex: 1)]);

        var matchingTruehd = await _store.GetMatchingItemIdsAsync(["truehd"]);
        var matchingFlac = await _store.GetMatchingItemIdsAsync(["flac"]);

        Assert.Empty(matchingTruehd);
        Assert.Single(matchingFlac);
    }

    [Fact]
    public async Task MultipleMediaSources_SameStreamIndex_AreDistinctRows()
    {
        var id = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(id),
        [
            Track(id, "truehd", mediaSourceId: "111", streamIndex: 1),
            Track(id, "truehd", mediaSourceId: "222", streamIndex: 1)
        ]);

        var counts = await _store.GetCodecCountsAsync();

        // Distinct-item counting: one item, one codec -> count 1 despite two rows.
        var truehd = Assert.Single(counts, c => c.Key == "truehd");
        Assert.Equal(1, truehd.Count);
    }

    [Fact]
    public async Task Matching_AnySemantics_MultipleCodecs()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(a), [Track(a, "truehd")]);
        await _store.ReplaceItemAsync(ItemRecord(b), [Track(b, "dts-hd-ma")]);
        await _store.ReplaceItemAsync(ItemRecord(c), [Track(c, "aac")]);

        var result = await _store.GetMatchingItemIdsAsync(["truehd", "dts-hd-ma"]);

        Assert.Equal(2, result.Count);
        Assert.Contains(a, result);
        Assert.Contains(b, result);
        Assert.DoesNotContain(c, result);
    }

    [Fact]
    public async Task GetMatchingItemIdsAsync_EmptyKeys_Throws()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.GetMatchingItemIdsAsync([]));
    }

    [Fact]
    public async Task CodecCounts_CountDistinctItems()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(a), [Track(a, "truehd"), Track(a, "eac3", streamIndex: 2)]);
        await _store.ReplaceItemAsync(ItemRecord(b), [Track(b, "truehd")]);

        var counts = await _store.GetCodecCountsAsync();

        Assert.Equal(2, counts.First(c => c.Key == "truehd").Count);
        Assert.Equal(1, counts.First(c => c.Key == "eac3").Count);
    }

    [Fact]
    public async Task Metadata_RecordsScanTimesAndStatus()
    {
        var started = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await _store.SetScanStartedAsync(started);

        var metadata = await _store.GetMetadataAsync();
        Assert.Equal(IndexStatus.Running.ToString(), metadata.OverallStatus);

        var completed = new DateTimeOffset(2026, 1, 1, 12, 30, 0, TimeSpan.Zero);
        await _store.SetScanCompletedAsync(completed, IndexStatus.Complete);

        metadata = await _store.GetMetadataAsync();
        Assert.Equal(started, metadata.LastScanStartedUtc);
        Assert.Equal(completed, metadata.LastScanCompletedUtc);
        Assert.Equal(IndexStatus.Complete.ToString(), metadata.OverallStatus);
    }

    [Fact]
    public async Task PurgeExcept_RemovesOnlyUnretainedItems_AcrossChunks()
    {
        // 950 items forces multiple chunks (chunk size 900) — a regression test
        // for the per-chunk NOT IN purge bug that deleted retained rows in
        // other chunks.
        var retained = new List<Guid>();
        var stale = new List<Guid>();
        for (var i = 0; i < 950; i++)
        {
            var id = Guid.NewGuid();
            retained.Add(id);
            await _store.ReplaceItemAsync(ItemRecord(id), [Track(id, "truehd")]);
        }

        for (var i = 0; i < 5; i++)
        {
            var id = Guid.NewGuid();
            stale.Add(id);
            await _store.ReplaceItemAsync(ItemRecord(id), [Track(id, "aac")]);
        }

        var removed = await _store.PurgeExceptAsync(retained);

        Assert.Equal(5, removed);
        var matchingAac = await _store.GetMatchingItemIdsAsync(["aac"]);
        Assert.Empty(matchingAac);
        var matchingTruehd = await _store.GetMatchingItemIdsAsync(["truehd"]);
        Assert.Equal(950, matchingTruehd.Count);
    }

    [Fact]
    public async Task Matching_LanguageAndChannelFilters()
    {
        var eng = Guid.NewGuid();
        var ger = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(eng), [Track(eng, "truehd", language: "eng")]);
        await _store.ReplaceItemAsync(ItemRecord(ger), [Track(ger, "truehd", language: "ger")]);

        var englishOnly = await _store.GetMatchingItemIdsAsync(["truehd"], language: "eng");
        Assert.Single(englishOnly, x => x == eng);

        var channels8 = await _store.GetMatchingItemIdsAsync(["truehd"], channels: 8);
        Assert.Empty(channels8); // both tracks are 6-channel

        var anyLanguage = await _store.GetMatchingItemIdsAsync(["truehd"]);
        Assert.Equal(2, anyLanguage.Count);
    }

    [Fact]
    public async Task EpisodeCountsBySeries_AggregatesDistinctEpisodes()
    {
        var seriesA = Guid.NewGuid();
        var seriesB = Guid.NewGuid();
        var ep1 = Guid.NewGuid();
        var ep2 = Guid.NewGuid();
        var ep3 = Guid.NewGuid();

        async Task AddEpisode(Guid id, Guid seriesId, string codecKey)
        {
            await _store.ReplaceItemAsync(
                new IndexedItemRecord { ItemId = id, ItemType = "Episode", ParentId = seriesId, LastIndexedUtc = DateTimeOffset.UtcNow, IndexStatus = "Indexed" },
                [Track(id, codecKey)]);
        }

        await AddEpisode(ep1, seriesA, "truehd");
        await AddEpisode(ep2, seriesA, "aac"); // same series, different codec
        await AddEpisode(ep3, seriesB, "aac");

        var counts = await _store.GetEpisodeCountsBySeriesAsync(["truehd", "aac"]);

        Assert.Equal(2, counts.First(c => c.SeriesId == seriesA).EpisodeCount); // ANY semantics across episodes
        Assert.Equal(1, counts.First(c => c.SeriesId == seriesB).EpisodeCount);
        Assert.Equal(2, counts.Count);
    }

    [Fact]
    public async Task GetTracksForItems_ReturnsAllTracksForRequestedItems()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(a), [Track(a, "truehd"), Track(a, "eac3", streamIndex: 2)]);
        await _store.ReplaceItemAsync(ItemRecord(b), [Track(b, "aac")]);

        var tracks = await _store.GetTracksForItemsAsync([a, b]);

        Assert.Equal(3, tracks.Count);
        Assert.Equal(2, tracks.Count(t => t.ItemId == a));
    }

    [Fact]
    public async Task CodecCounts_CanBeScopedToAccessibleItems()
    {
        var accessible = Guid.NewGuid();
        var inaccessible = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(accessible), [Track(accessible, "truehd")]);
        await _store.ReplaceItemAsync(ItemRecord(inaccessible), [Track(inaccessible, "eac3")]);

        var scoped = await _store.GetCodecCountsAsync([accessible]);
        var truehd = Assert.Single(scoped, c => c.Key == "truehd");
        Assert.Equal(1, truehd.Count);
        Assert.DoesNotContain(scoped, c => c.Key == "eac3"); // inaccessible content never leaks

        var emptyScope = await _store.GetCodecCountsAsync(Array.Empty<Guid>());
        Assert.Empty(emptyScope);

        var unscoped = await _store.GetCodecCountsAsync(null);
        Assert.Contains(unscoped, c => c.Key == "eac3");
    }

    [Fact]
    public async Task Initialize_MigratesV1Database_AddsSpatialFormatColumn()
    {
        // Simulate a v1 database (pre-spatial-format) exactly as deployed
        // builds created it, then verify the migration adds the column and
        // the store works end-to-end. Regression for the missing version
        // bump that left live databases un-migrated.
        var dbPath = Path.Combine(_tempDir, "audio-codec-index.db");
        using (var conn = new SqliteConnection("Data Source=" + dbPath))
        {
            conn.Open();
            var create = conn.CreateCommand();
            create.CommandText = """
                CREATE TABLE AudioTracks (
                    ItemId TEXT NOT NULL,
                    ItemType TEXT NOT NULL,
                    MediaSourceId TEXT NOT NULL,
                    StreamIndex INTEGER NOT NULL,
                    CodecRaw TEXT NOT NULL,
                    CodecKey TEXT NOT NULL,
                    DisplayName TEXT NOT NULL,
                    Language TEXT,
                    Channels INTEGER,
                    ChannelLayout TEXT,
                    IsDefault INTEGER NOT NULL,
                    IsExternal INTEGER NOT NULL,
                    IsCommentary INTEGER,
                    LastIndexedUtc TEXT NOT NULL,
                    PRIMARY KEY (ItemId, MediaSourceId, StreamIndex)
                );
                CREATE TABLE IndexedItems (
                    ItemId TEXT PRIMARY KEY,
                    ItemType TEXT NOT NULL,
                    ParentId TEXT,
                    LastIndexedUtc TEXT NOT NULL,
                    IndexStatus TEXT NOT NULL,
                    LastError TEXT
                );
                CREATE TABLE IndexMetadata (Key TEXT PRIMARY KEY, Value TEXT NOT NULL);
                PRAGMA user_version=1;
                """;
            create.ExecuteNonQuery();
        }

        var v1Store = new SqliteCodecIndexStore(new TestApplicationPaths(_tempDir), NullLogger<SqliteCodecIndexStore>.Instance);
        await v1Store.InitializeAsync();

        // Post-migration the store must work fully, including the new column.
        var id = Guid.NewGuid();
        await v1Store.ReplaceItemAsync(ItemRecord(id), new[]
        {
            new AudioTrackRecord
            {
                ItemId = id,
                ItemType = "Movie",
                MediaSourceId = "0",
                StreamIndex = 1,
                CodecRaw = "truehd",
                CodecKey = "truehd",
                DisplayName = "Dolby TrueHD",
                Language = "eng",
                Channels = 8,
                ChannelLayout = "7.1",
                IsDefault = true,
                IsExternal = false,
                IsCommentary = null,
                SpatialFormat = "dolby-atmos",
                LastIndexedUtc = DateTimeOffset.UtcNow
            }
        });

        var tracks = await v1Store.GetTracksForItemsAsync([id]);
        var track = Assert.Single(tracks);
        Assert.Equal("dolby-atmos", track.SpatialFormat);
    }

    [Fact]
    public async Task Initialize_IsRepeatable_AndPreservesData()
    {
        var id = Guid.NewGuid();
        await _store.ReplaceItemAsync(ItemRecord(id), [Track(id, "truehd")]);

        await _store.InitializeAsync(); // second init must not wipe or duplicate schema

        var matching = await _store.GetMatchingItemIdsAsync(["truehd"]);
        Assert.Single(matching, x => x == id);
    }
}

/// <summary>
/// Minimal IApplicationPaths stub pointing everything at a temp directory.
/// </summary>
public class TestApplicationPaths : IApplicationPaths
{
    public TestApplicationPaths(string root)
    {
        var rootFull = Path.GetFullPath(root);
        BackupPath = Path.Combine(rootFull, "backup");
        CachePath = Path.Combine(rootFull, "cache");
        ConfigurationDirectoryPath = Path.Combine(rootFull, "config");
        DataPath = rootFull;
        ImageCachePath = Path.Combine(rootFull, "images");
        LogDirectoryPath = Path.Combine(rootFull, "logs");
        PluginConfigurationsPath = Path.Combine(rootFull, "configurations");
        PluginsPath = Path.Combine(rootFull, "plugins");
        ProgramDataPath = rootFull;
        ProgramSystemPath = rootFull;
        SystemConfigurationFilePath = Path.Combine(rootFull, "system.xml");
        TempDirectory = Path.Combine(rootFull, "temp");
        TrickplayPath = Path.Combine(rootFull, "trickplay");
        VirtualDataPath = rootFull;
        WebPath = Path.Combine(rootFull, "web");
    }

    public string BackupPath { get; set; }
    public string CachePath { get; set; }
    public string ConfigurationDirectoryPath { get; set; }
    public string DataPath { get; set; }
    public string ImageCachePath { get; set; }
    public string LogDirectoryPath { get; set; }
    public string PluginConfigurationsPath { get; set; }
    public string PluginsPath { get; set; }
    public string ProgramDataPath { get; set; }
    public string ProgramSystemPath { get; set; }
    public string SystemConfigurationFilePath { get; set; }
    public string TempDirectory { get; set; }
    public string TrickplayPath { get; set; }
    public string VirtualDataPath { get; set; }
    public string WebPath { get; set; }

    public void MakeSanityCheckOrThrow()
    {
    }

    public void CreateAndCheckMarker(string name, string value, bool overwrite = true)
    {
    }
}
