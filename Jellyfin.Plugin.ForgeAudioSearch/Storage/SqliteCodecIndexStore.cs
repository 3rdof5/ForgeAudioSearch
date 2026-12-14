using System.Globalization;
using Jellyfin.Plugin.ForgeAudioSearch.Models;
using MediaBrowser.Common.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.ForgeAudioSearch.Storage;

/// <summary>
/// SQLite-backed implementation of <see cref="ICodecIndexStore"/>.
/// Uses parameterized SQL, transactions for per-item replacement, and a
/// PRAGMA user_version-based schema migration.
/// </summary>
public sealed class SqliteCodecIndexStore : ICodecIndexStore
{
    private const int CurrentSchemaVersion = 1;
    private const string IndexerVersion = "1.0.0";

    private readonly string _dbPath;
    private readonly ILogger<SqliteCodecIndexStore> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>
    /// Initializes a new instance of the <see cref="SqliteCodecIndexStore"/> class.
    /// </summary>
    /// <param name="applicationPaths">The Jellyfin application paths.</param>
    /// <param name="logger">The logger.</param>
    public SqliteCodecIndexStore(IApplicationPaths applicationPaths, ILogger<SqliteCodecIndexStore> logger)
    {
        _dbPath = Path.Combine(applicationPaths.DataPath, "ForgeAudioSearch", "audio-codec-index.db");
        _logger = logger;
    }

    /// <summary>Gets the database file path (for diagnostics).</summary>
    public string DbPath => _dbPath;

    /// <inheritdoc />
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_dbPath)!);

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        var schemaVersion = await GetUserVersionAsync(connection, cancellationToken).ConfigureAwait(false);
        if (schemaVersion < CurrentSchemaVersion)
        {
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (schemaVersion < 1)
            {
                await CreateSchemaAsync(connection, tx).ConfigureAwait(false);
            }
            else if (schemaVersion < 2)
            {
                // v1 → v2 upgrade: the fresh-create path above already has the
                // column, so only ALTER when upgrading an existing v1 file.
                await using var alter = connection.CreateCommand();
                alter.Transaction = tx;
                alter.CommandText = "ALTER TABLE AudioTracks ADD COLUMN SpatialFormat TEXT";
                await alter.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            await SetUserVersionAsync(connection, CurrentSchemaVersion, cancellationToken).ConfigureAwait(false);
            _logger.LogInformation(
                "Audio codec index schema migrated from v{From} to v{To} at {Path}",
                Math.Max(schemaVersion, 0), CurrentSchemaVersion, _dbPath);
        }
    }

    /// <inheritdoc />
    public async Task ReplaceItemAsync(IndexedItemRecord item, IReadOnlyList<AudioTrackRecord> tracks, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var delete = connection.CreateCommand())
            {
                delete.Transaction = tx;
                delete.CommandText = "DELETE FROM AudioTracks WHERE ItemId = @id";
                delete.Parameters.AddWithValue("@id", item.ItemId.ToString("N"));
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = tx;
                upsert.CommandText = """
                    INSERT INTO IndexedItems (ItemId, ItemType, ParentId, LastIndexedUtc, IndexStatus, LastError)
                    VALUES (@id, @type, @parent, @indexed, @status, @error)
                    ON CONFLICT(ItemId) DO UPDATE SET
                        ItemType = excluded.ItemType,
                        ParentId = excluded.ParentId,
                        LastIndexedUtc = excluded.LastIndexedUtc,
                        IndexStatus = excluded.IndexStatus,
                        LastError = excluded.LastError
                    """;
                upsert.Parameters.AddWithValue("@id", item.ItemId.ToString("N"));
                upsert.Parameters.AddWithValue("@type", item.ItemType);
                upsert.Parameters.AddWithValue("@parent", item.ParentId?.ToString("N") ?? (object)DBNull.Value);
                upsert.Parameters.AddWithValue("@indexed", FormatDate(item.LastIndexedUtc));
                upsert.Parameters.AddWithValue("@status", item.IndexStatus);
                upsert.Parameters.AddWithValue("@error", (object?)item.LastError ?? DBNull.Value);
                await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            foreach (var track in tracks)
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT OR REPLACE INTO AudioTracks
                        (ItemId, ItemType, MediaSourceId, StreamIndex, CodecRaw, CodecKey, DisplayName,
                         Language, Channels, ChannelLayout, IsDefault, IsExternal, IsCommentary, SpatialFormat, LastIndexedUtc)
                    VALUES
                        (@itemId, @itemType, @mediaSourceId, @streamIndex, @codecRaw, @codecKey, @displayName,
                         @language, @channels, @channelLayout, @isDefault, @isExternal, @isCommentary, @spatial, @lastIndexedUtc)
                    """;
                insert.Parameters.AddWithValue("@itemId", track.ItemId.ToString("N"));
                insert.Parameters.AddWithValue("@itemType", track.ItemType);
                insert.Parameters.AddWithValue("@mediaSourceId", track.MediaSourceId);
                insert.Parameters.AddWithValue("@streamIndex", track.StreamIndex);
                insert.Parameters.AddWithValue("@codecRaw", track.CodecRaw);
                insert.Parameters.AddWithValue("@codecKey", track.CodecKey);
                insert.Parameters.AddWithValue("@displayName", track.DisplayName);
                insert.Parameters.AddWithValue("@language", (object?)track.Language ?? DBNull.Value);
                insert.Parameters.AddWithValue("@channels", track.Channels ?? (object)DBNull.Value);
                insert.Parameters.AddWithValue("@channelLayout", (object?)track.ChannelLayout ?? DBNull.Value);
                insert.Parameters.AddWithValue("@isDefault", track.IsDefault ? 1 : 0);
                insert.Parameters.AddWithValue("@isExternal", track.IsExternal ? 1 : 0);
                insert.Parameters.AddWithValue("@isCommentary", track.IsCommentary is null ? DBNull.Value : (track.IsCommentary.Value ? 1 : 0));
                insert.Parameters.AddWithValue("@spatial", (object?)track.SpatialFormat ?? DBNull.Value);
                insert.Parameters.AddWithValue("@lastIndexedUtc", FormatDate(track.LastIndexedUtc));
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeExceptAsync(IReadOnlyCollection<Guid> retainedItemIds, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            // Stage the retained ids in a temp table so the delete compares
            // against the complete set (per-chunk NOT IN deletes would remove
            // rows belonging to items in other chunks).
            await using (var create = connection.CreateCommand())
            {
                create.Transaction = tx;
                create.CommandText = "CREATE TEMP TABLE IF NOT EXISTS RetainedIds (ItemId TEXT PRIMARY KEY)";
                await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var clear = connection.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM RetainedIds";
                await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var ids = retainedItemIds.Select(id => id.ToString("N")).ToList();
            const int chunkSize = 900;
            for (var offset = 0; offset < ids.Count; offset += chunkSize)
            {
                var chunk = ids.Skip(offset).Take(chunkSize).ToList();

                await using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT OR IGNORE INTO RetainedIds (ItemId) VALUES " +
                    string.Join(",", chunk.Select((_, i) => "(@i" + i + ")"));
                for (var i = 0; i < chunk.Count; i++)
                {
                    insert.Parameters.AddWithValue("@i" + i, chunk[i]);
                }

                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var removed = 0;

            await using (var del = connection.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM AudioTracks WHERE ItemId NOT IN (SELECT ItemId FROM RetainedIds)";
                removed += await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var delItems = connection.CreateCommand())
            {
                delItems.Transaction = tx;
                delItems.CommandText = "DELETE FROM IndexedItems WHERE ItemId NOT IN (SELECT ItemId FROM RetainedIds)";
                await delItems.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var drop = connection.CreateCommand())
            {
                drop.Transaction = tx;
                drop.CommandText = "DROP TABLE IF EXISTS RetainedIds";
                await drop.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
            return removed;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task DeleteItemAsync(Guid itemId, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var del = connection.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM AudioTracks WHERE ItemId = @id";
                del.Parameters.AddWithValue("@id", itemId.ToString("N"));
                await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var delItems = connection.CreateCommand())
            {
                delItems.Transaction = tx;
                delItems.CommandText = "DELETE FROM IndexedItems WHERE ItemId = @id";
                delItems.Parameters.AddWithValue("@id", itemId.ToString("N"));
                await delItems.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IndexMetadata> GetMetadataAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Key, Value FROM IndexMetadata";
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                result[reader.GetString(0)] = reader.GetString(1);
            }
        }

        return new IndexMetadata
        {
            SchemaVersion = CurrentSchemaVersion,
            IndexerVersion = result.GetValueOrDefault("IndexerVersion", IndexerVersion),
            LastScanStartedUtc = result.TryGetValue("LastScanStartedUtc", out var s) ? ParseDate(s) : null,
            LastScanCompletedUtc = result.TryGetValue("LastScanCompletedUtc", out var c) ? ParseDate(c) : null,
            OverallStatus = result.GetValueOrDefault("OverallStatus", IndexStatus.NotInitialized.ToString())
        };
    }

    /// <inheritdoc />
    public async Task SetScanStartedAsync(DateTimeOffset startedUtc, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await SetMetadataAsync(connection, tx, "LastScanStartedUtc", FormatDate(startedUtc)).ConfigureAwait(false);
            await SetMetadataAsync(connection, tx, "OverallStatus", IndexStatus.Running.ToString()).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task SetScanCompletedAsync(DateTimeOffset completedUtc, IndexStatus status, CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await SetMetadataAsync(connection, tx, "LastScanCompletedUtc", FormatDate(completedUtc)).ConfigureAwait(false);
            await SetMetadataAsync(connection, tx, "OverallStatus", status.ToString()).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<CodecCount>> GetCodecCountsAsync(IReadOnlyCollection<Guid>? itemIdsFilter = null, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();

        if (itemIdsFilter is { Count: > 0 })
        {
            // Stage the accessible item ids in a temp table so counts only
            // include content the requesting user can access.
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var create = connection.CreateCommand())
            {
                create.Transaction = tx;
                create.CommandText = "CREATE TEMP TABLE IF NOT EXISTS ScopeIds (ItemId TEXT PRIMARY KEY)";
                await create.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var clear = connection.CreateCommand())
            {
                clear.Transaction = tx;
                clear.CommandText = "DELETE FROM ScopeIds";
                await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var ids = itemIdsFilter.Select(id => id.ToString("N")).ToList();
            const int chunkSize = 900;
            for (var offset = 0; offset < ids.Count; offset += chunkSize)
            {
                var chunk = ids.Skip(offset).Take(chunkSize).ToList();
                await using var insert = connection.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = "INSERT OR IGNORE INTO ScopeIds (ItemId) VALUES " + string.Join(",", chunk.Select((_, i) => "(@s" + i + ")"));
                for (var i = 0; i < chunk.Count; i++)
                {
                    insert.Parameters.AddWithValue("@s" + i, chunk[i]);
                }

                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        else if (itemIdsFilter is not null && itemIdsFilter.Count == 0)
        {
            // Empty scope: nothing is accessible.
            return Array.Empty<CodecCount>();
        }

        command.CommandText = itemIdsFilter is { Count: > 0 }
            ? """
              SELECT CodecKey, MAX(DisplayName) AS DisplayName, COUNT(DISTINCT ItemId) AS ItemCount
              FROM AudioTracks
              WHERE ItemId IN (SELECT ItemId FROM ScopeIds)
              GROUP BY CodecKey
              ORDER BY ItemCount DESC
              """
            : """
              SELECT CodecKey, MAX(DisplayName) AS DisplayName, COUNT(DISTINCT ItemId) AS ItemCount
              FROM AudioTracks
              GROUP BY CodecKey
              ORDER BY ItemCount DESC
              """;

        var results = new List<CodecCount>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new CodecCount(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));
        }

        if (itemIdsFilter is { Count: > 0 })
        {
            await using var drop = connection.CreateCommand();
            drop.CommandText = "DROP TABLE IF EXISTS ScopeIds";
            await drop.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<int> GetTrackCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM AudioTracks";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public async Task<int> GetItemCountAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM IndexedItems";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt32(result, CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AudioTrackRecord>> GetSampleTracksAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT ItemId, ItemType, MediaSourceId, StreamIndex, CodecRaw, CodecKey, DisplayName,
                   Language, Channels, ChannelLayout, IsDefault, IsExternal, IsCommentary, SpatialFormat
            FROM AudioTracks
            ORDER BY ItemId, MediaSourceId, StreamIndex
            LIMIT @limit
            """;
        command.Parameters.AddWithValue("@limit", limit);

        var results = new List<AudioTrackRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AudioTrackRecord
            {
                ItemId = Guid.ParseExact(reader.GetString(0), "N"),
                ItemType = reader.GetString(1),
                MediaSourceId = reader.GetString(2),
                StreamIndex = reader.GetInt32(3),
                CodecRaw = reader.GetString(4),
                CodecKey = reader.GetString(5),
                DisplayName = reader.GetString(6),
                Language = reader.IsDBNull(7) ? null : reader.GetString(7),
                Channels = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                ChannelLayout = reader.IsDBNull(9) ? null : reader.GetString(9),
                IsDefault = reader.GetInt64(10) != 0,
                IsExternal = reader.GetInt64(11) != 0,
                IsCommentary = reader.IsDBNull(12) ? null : reader.GetInt64(12) != 0,
                SpatialFormat = reader.IsDBNull(13) ? null : reader.GetString(13),
                LastIndexedUtc = DateTimeOffset.UtcNow
            });
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetSampleItemIdsAsync(int limit, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT ItemId FROM IndexedItems WHERE IndexStatus = 'Indexed' LIMIT @limit";
        command.Parameters.AddWithValue("@limit", limit);

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(Guid.ParseExact(reader.GetString(0), "N"));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetMatchingItemIdsAsync(
        IReadOnlyCollection<string> codecKeys,
        IReadOnlyCollection<string>? itemTypes = null,
        string? language = null,
        int? channels = null,
        CancellationToken cancellationToken = default)
    {
        if (codecKeys.Count == 0)
        {
            throw new ArgumentException("At least one codec key is required.", nameof(codecKeys));
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();

        var codecParams = new List<string>();
        var i = 0;
        foreach (var key in codecKeys)
        {
            var name = "@k" + i++;
            codecParams.Add(name);
            command.Parameters.AddWithValue(name, key);
        }

        var sql = "SELECT DISTINCT ItemId FROM AudioTracks WHERE CodecKey IN (" + string.Join(",", codecParams) + ")";

        if (itemTypes is { Count: > 0 })
        {
            var typeParams = new List<string>();
            foreach (var type in itemTypes)
            {
                var name = "@t" + i++;
                typeParams.Add(name);
                command.Parameters.AddWithValue(name, type);
            }

            sql += " AND ItemType IN (" + string.Join(",", typeParams) + ")";
        }

        if (!string.IsNullOrEmpty(language))
        {
            sql += " AND Language = @lang";
            command.Parameters.AddWithValue("@lang", language);
        }

        if (channels is not null)
        {
            sql += " AND Channels = @ch";
            command.Parameters.AddWithValue("@ch", channels.Value);
        }

        command.CommandText = sql;

        var results = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(Guid.ParseExact(reader.GetString(0), "N"));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SeriesEpisodeCount>> GetEpisodeCountsBySeriesAsync(
        IReadOnlyCollection<string> codecKeys,
        string? language = null,
        int? channels = null,
        CancellationToken cancellationToken = default)
    {
        if (codecKeys.Count == 0)
        {
            throw new ArgumentException("At least one codec key is required.", nameof(codecKeys));
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();

        var codecParams = new List<string>();
        var i = 0;
        foreach (var key in codecKeys)
        {
            var name = "@k" + i++;
            codecParams.Add(name);
            command.Parameters.AddWithValue(name, key);
        }

        var sql = """
            SELECT ii.ParentId, COUNT(DISTINCT a.ItemId) AS EpisodeCount
            FROM AudioTracks a
            JOIN IndexedItems ii ON a.ItemId = ii.ItemId
            WHERE a.CodecKey IN (LIST) AND ii.ItemType = 'Episode' AND ii.ParentId IS NOT NULL
            GROUP BY ii.ParentId
            """;
        sql = sql.Replace("LIST", string.Join(",", codecParams));

        if (!string.IsNullOrEmpty(language))
        {
            sql = sql.Replace("GROUP BY", " AND a.Language = @lang GROUP BY");
            command.Parameters.AddWithValue("@lang", language);
        }

        if (channels is not null)
        {
            sql = sql.Replace("GROUP BY", " AND a.Channels = @ch GROUP BY");
            command.Parameters.AddWithValue("@ch", channels.Value);
        }

        command.CommandText = sql;

        var results = new List<SeriesEpisodeCount>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new SeriesEpisodeCount(
                Guid.ParseExact(reader.GetString(0), "N"),
                reader.GetInt32(1)));
        }

        return results;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<AudioTrackRecord>> GetTracksForItemsAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken = default)
    {
        if (itemIds.Count == 0)
        {
            return Array.Empty<AudioTrackRecord>();
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();

        var idParams = new List<string>();
        var i = 0;
        foreach (var id in itemIds)
        {
            var name = "@i" + i++;
            idParams.Add(name);
            command.Parameters.AddWithValue(name, id.ToString("N"));
        }

        command.CommandText = """
            SELECT ItemId, ItemType, MediaSourceId, StreamIndex, CodecRaw, CodecKey, DisplayName,
                   Language, Channels, ChannelLayout, IsDefault, IsExternal, IsCommentary, SpatialFormat
            FROM AudioTracks
            WHERE ItemId IN (LIST)
            ORDER BY ItemId, MediaSourceId, StreamIndex
            """.Replace("LIST", string.Join(",", idParams));

        var results = new List<AudioTrackRecord>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            results.Add(new AudioTrackRecord
            {
                ItemId = Guid.ParseExact(reader.GetString(0), "N"),
                ItemType = reader.GetString(1),
                MediaSourceId = reader.GetString(2),
                StreamIndex = reader.GetInt32(3),
                CodecRaw = reader.GetString(4),
                CodecKey = reader.GetString(5),
                DisplayName = reader.GetString(6),
                Language = reader.IsDBNull(7) ? null : reader.GetString(7),
                Channels = reader.IsDBNull(8) ? null : reader.GetInt32(8),
                ChannelLayout = reader.IsDBNull(9) ? null : reader.GetString(9),
                IsDefault = reader.GetInt64(10) != 0,
                IsExternal = reader.GetInt64(11) != 0,
                IsCommentary = reader.IsDBNull(12) ? null : reader.GetInt64(12) != 0,
                SpatialFormat = reader.IsDBNull(13) ? null : reader.GetString(13),
                LastIndexedUtc = DateTimeOffset.UtcNow
            });
        }

        return results;
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString());

        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA journal_mode=WAL";
            await pragma.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        return connection;
    }

    private static async Task CreateSchemaAsync(SqliteConnection connection, SqliteTransaction tx)
    {
        await using var tracks = connection.CreateCommand();
        tracks.Transaction = tx;
        tracks.CommandText = """
            CREATE TABLE IF NOT EXISTS AudioTracks (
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
                SpatialFormat TEXT,
                LastIndexedUtc TEXT NOT NULL,
                PRIMARY KEY (ItemId, MediaSourceId, StreamIndex)
            )
            """;
        await tracks.ExecuteNonQueryAsync().ConfigureAwait(false);

        await using var tracksIndex = connection.CreateCommand();
        tracksIndex.Transaction = tx;
        tracksIndex.CommandText = """
            CREATE INDEX IF NOT EXISTS IX_AudioTracks_Codec ON AudioTracks (CodecKey, ItemType, ItemId);
            CREATE INDEX IF NOT EXISTS IX_AudioTracks_Language ON AudioTracks (Language, ItemId);
            CREATE INDEX IF NOT EXISTS IX_AudioTracks_Channels ON AudioTracks (Channels, ItemId);
            """;
        await tracksIndex.ExecuteNonQueryAsync().ConfigureAwait(false);

        await using var items = connection.CreateCommand();
        items.Transaction = tx;
        items.CommandText = """
            CREATE TABLE IF NOT EXISTS IndexedItems (
                ItemId TEXT PRIMARY KEY,
                ItemType TEXT NOT NULL,
                ParentId TEXT,
                LastIndexedUtc TEXT NOT NULL,
                IndexStatus TEXT NOT NULL,
                LastError TEXT
            )
            """;
        await items.ExecuteNonQueryAsync().ConfigureAwait(false);

        await using var parentIndex = connection.CreateCommand();
        parentIndex.Transaction = tx;
        parentIndex.CommandText = "CREATE INDEX IF NOT EXISTS IX_IndexedItems_Parent ON IndexedItems (ParentId, ItemType)";
        await parentIndex.ExecuteNonQueryAsync().ConfigureAwait(false);

        await using var meta = connection.CreateCommand();
        meta.Transaction = tx;
        meta.CommandText = """
            CREATE TABLE IF NOT EXISTS IndexMetadata (
                Key TEXT PRIMARY KEY,
                Value TEXT NOT NULL
            )
            """;
        await meta.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static async Task<long> GetUserVersionAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    private static async Task SetUserVersionAsync(SqliteConnection connection, int version, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version=" + version.ToString(CultureInfo.InvariantCulture);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task SetMetadataAsync(SqliteConnection connection, SqliteTransaction tx, string key, string value)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            INSERT INTO IndexMetadata (Key, Value) VALUES (@key, @value)
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value
            """;
        command.Parameters.AddWithValue("@key", key);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static string FormatDate(DateTimeOffset value) => value.UtcDateTime.ToString("o", CultureInfo.InvariantCulture);

    private static DateTimeOffset? ParseDate(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : null;
}
