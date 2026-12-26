using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Screenbox.Core.Enums;
using Screenbox.Core.Models;

namespace Screenbox.Core.Services;

/// <summary>
/// Cross-platform SQLite database service following upstream ADR-0001:
/// rebuildable caches separated from durable user playlists, non-destructive user_version,
/// and quarantine recovery strictly on SQLITE_CORRUPT / SQLITE_NOTADB.
/// </summary>
public sealed class DatabaseService : IDatabaseService
{
    private const string DbFileName = "screenbox.db";
    private const int CurrentSchemaVersion = 1;
    private const int MaxRecentEntries = 100;

    private readonly string _dbFolderPath;
    private readonly ILogger<DatabaseService> _logger;
    private readonly object _initLock = new();
    private string? _connectionString;
    private Task? _initTask;

    public DatabaseService(IAppPathsService paths, ILogger<DatabaseService> logger)
        : this(paths.DataDirectory, logger)
    {
    }

    public DatabaseService(string dbFolderPath, ILogger<DatabaseService> logger)
    {
        _dbFolderPath = dbFolderPath;
        _logger = logger;
    }

    public Task InitializeAsync()
    {
        lock (_initLock)
        {
            _initTask ??= InitializeInternalAsync();
            return _initTask;
        }
    }

    private Task InitializeInternalAsync()
    {
        return Task.Run(() =>
        {
            Directory.CreateDirectory(_dbFolderPath);
            string dbPath = Path.Combine(_dbFolderPath, DbFileName);
            _connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Default
            }.ToString();

            try
            {
                EnsureSchema();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // SQLITE_CORRUPT or SQLITE_NOTADB
            {
                _logger.LogError(ex, "Database corruption detected. Attempting playlist salvage and quarantining corrupt file.");
                var salvagedPlaylists = TrySalvagePlaylists();
                QuarantineDatabaseFiles(dbPath);
                EnsureSchema();
                RestoreSalvagedPlaylists(salvagedPlaylists);
            }
        });
    }

    private SqliteConnection OpenConnection()
    {
        if (_connectionString is null)
            throw new InvalidOperationException("DatabaseService must be initialized before use.");

        SqliteConnection connection = new(_connectionString);
        try
        {
            connection.Open();
            using SqliteCommand pragma = connection.CreateCommand();
            pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA journal_mode=WAL;";
            pragma.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void EnsureSchema()
    {
        using SqliteConnection connection = OpenConnection();
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = $"""
            {CreateLibraryFoldersSql}
            {CreateMediaRecordsSql}
            {CreatePlaybackProgressSql}
            {CreateRecentEntriesSql}
            {CreatePlaylistsSql}
            {CreatePlaylistItemsSql}
            PRAGMA user_version = {CurrentSchemaVersion};
            """;
        cmd.ExecuteNonQuery();
    }

    private List<(PlaylistModel Playlist, List<string> Paths)> TrySalvagePlaylists()
    {
        List<(PlaylistModel, List<string>)> salvaged = [];
        try
        {
            using SqliteConnection connection = OpenConnection();
            List<PlaylistModel> playlists = ReadPlaylists(connection);
            foreach (PlaylistModel pl in playlists)
            {
                List<string> items = [];
                using SqliteCommand cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT path FROM playlist_items WHERE playlist_id = $id ORDER BY sort_order ASC;";
                cmd.Parameters.AddWithValue("$id", pl.Id);
                using SqliteDataReader reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    items.Add(reader.GetString(0));
                }
                salvaged.Add((pl, items));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Best-effort playlist salvage could not recover rows.");
        }
        return salvaged;
    }

    private void RestoreSalvagedPlaylists(List<(PlaylistModel Playlist, List<string> Paths)> salvaged)
    {
        if (salvaged.Count == 0) return;

        using SqliteConnection connection = OpenConnection();
        using SqliteTransaction tx = connection.BeginTransaction();
        foreach (var (pl, paths) in salvaged)
        {
            using (SqliteCommand insertPl = connection.CreateCommand())
            {
                insertPl.Transaction = tx;
                insertPl.CommandText = "INSERT OR IGNORE INTO playlists (id, display_name, last_updated) VALUES ($id, $name, $ts);";
                insertPl.Parameters.AddWithValue("$id", pl.Id);
                insertPl.Parameters.AddWithValue("$name", pl.DisplayName);
                insertPl.Parameters.AddWithValue("$ts", pl.LastUpdated.ToUnixTimeSeconds());
                insertPl.ExecuteNonQuery();
            }

            for (int i = 0; i < paths.Count; i++)
            {
                using SqliteCommand insertItem = connection.CreateCommand();
                insertItem.Transaction = tx;
                insertItem.CommandText = "INSERT INTO playlist_items (playlist_id, path, sort_order) VALUES ($pid, $path, $ord);";
                insertItem.Parameters.AddWithValue("$pid", pl.Id);
                insertItem.Parameters.AddWithValue("$path", paths[i]);
                insertItem.Parameters.AddWithValue("$ord", i);
                insertItem.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }

    private void QuarantineDatabaseFiles(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        string corruptPath = dbPath + ".corrupt";
        try
        {
            if (File.Exists(corruptPath)) File.Delete(corruptPath);
            if (File.Exists(dbPath)) File.Move(dbPath, corruptPath);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to quarantine corrupt database file.");
        }

        string[] suffixes = ["-wal", "-shm"];
        foreach (string suffix in suffixes)
        {
            string sidecar = dbPath + suffix;
            try
            {
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete sidecar file '{Sidecar}'.", sidecar);
            }
        }
    }

    public async Task<IReadOnlyList<LibraryFolderModel>> GetLibraryFoldersAsync(MediaPlaybackType mediaType)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            List<LibraryFolderModel> list = [];
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT id, path, media_type FROM library_folders WHERE media_type = $type ORDER BY path ASC;";
            cmd.Parameters.AddWithValue("$type", (int)mediaType);
            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new LibraryFolderModel(reader.GetInt64(0), reader.GetString(1), (MediaPlaybackType)reader.GetInt32(2)));
            }
            return (IReadOnlyList<LibraryFolderModel>)list;
        });
    }

    public async Task AddLibraryFolderAsync(string path, MediaPlaybackType mediaType)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO library_folders (path, media_type) VALUES ($path, $type);";
            cmd.Parameters.AddWithValue("$path", Path.GetFullPath(path));
            cmd.Parameters.AddWithValue("$type", (int)mediaType);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task RemoveLibraryFolderAsync(string path, MediaPlaybackType mediaType)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM library_folders WHERE path = $path AND media_type = $type;";
            cmd.Parameters.AddWithValue("$path", Path.GetFullPath(path));
            cmd.Parameters.AddWithValue("$type", (int)mediaType);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task<IReadOnlyList<MediaRecordModel>> GetMediaRecordsAsync(MediaPlaybackType mediaType)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            List<MediaRecordModel> list = [];
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT path, title, media_type, date_added, duration_ticks, year, artist, album,
                       album_artist, composers, genre, track_number, bitrate, subtitle,
                       producers, writers, width, height, video_bitrate
                FROM media_records
                WHERE media_type = $type
                ORDER BY COALESCE(NULLIF(title, ''), path) ASC;
                """;
            cmd.Parameters.AddWithValue("$type", (int)mediaType);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new MediaRecordModel
                {
                    Path = r.GetString(0),
                    Title = r.IsDBNull(1) ? null : r.GetString(1),
                    MediaType = (MediaPlaybackType)r.GetInt32(2),
                    DateAdded = r.IsDBNull(3) ? DateTimeOffset.UtcNow : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(3)),
                    Duration = r.IsDBNull(4) ? TimeSpan.Zero : TimeSpan.FromTicks(r.GetInt64(4)),
                    Year = r.IsDBNull(5) ? 0u : (uint)Math.Max(0, r.GetInt64(5)),
                    Artist = r.IsDBNull(6) ? null : r.GetString(6),
                    Album = r.IsDBNull(7) ? null : r.GetString(7),
                    AlbumArtist = r.IsDBNull(8) ? null : r.GetString(8),
                    Composers = r.IsDBNull(9) ? null : r.GetString(9),
                    Genre = r.IsDBNull(10) ? null : r.GetString(10),
                    TrackNumber = r.IsDBNull(11) ? 0u : (uint)Math.Max(0, r.GetInt64(11)),
                    Bitrate = r.IsDBNull(12) ? 0u : (uint)Math.Max(0, r.GetInt64(12)),
                    Subtitle = r.IsDBNull(13) ? null : r.GetString(13),
                    Producers = r.IsDBNull(14) ? null : r.GetString(14),
                    Writers = r.IsDBNull(15) ? null : r.GetString(15),
                    Width = r.IsDBNull(16) ? 0u : (uint)Math.Max(0, r.GetInt64(16)),
                    Height = r.IsDBNull(17) ? 0u : (uint)Math.Max(0, r.GetInt64(17)),
                    VideoBitrate = r.IsDBNull(18) ? 0u : (uint)Math.Max(0, r.GetInt64(18))
                });
            }
            return (IReadOnlyList<MediaRecordModel>)list;
        });
    }

    public async Task ReplaceMediaRecordsAsync(MediaPlaybackType mediaType, IReadOnlyList<MediaRecordModel> records)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteTransaction tx = connection.BeginTransaction();
            using (SqliteCommand del = connection.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM media_records WHERE media_type = $type;";
                del.Parameters.AddWithValue("$type", (int)mediaType);
                del.ExecuteNonQuery();
            }

            foreach (MediaRecordModel rec in records)
            {
                using SqliteCommand ins = connection.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT OR REPLACE INTO media_records
                    (path, title, media_type, date_added, duration_ticks, year, artist, album,
                     album_artist, composers, genre, track_number, bitrate, subtitle,
                     producers, writers, width, height, video_bitrate)
                    VALUES ($path, $title, $type, $date, $dur, $year, $artist, $album,
                            $albumArtist, $composers, $genre, $track, $bitrate, $sub,
                            $prod, $writers, $w, $h, $vbr);
                    """;
                ins.Parameters.AddWithValue("$path", rec.Path);
                ins.Parameters.AddWithValue("$title", (object?)rec.Title ?? DBNull.Value);
                ins.Parameters.AddWithValue("$type", (int)mediaType);
                ins.Parameters.AddWithValue("$date", rec.DateAdded.ToUnixTimeSeconds());
                ins.Parameters.AddWithValue("$dur", rec.Duration.Ticks);
                ins.Parameters.AddWithValue("$year", (long)rec.Year);
                ins.Parameters.AddWithValue("$artist", (object?)rec.Artist ?? DBNull.Value);
                ins.Parameters.AddWithValue("$album", (object?)rec.Album ?? DBNull.Value);
                ins.Parameters.AddWithValue("$albumArtist", (object?)rec.AlbumArtist ?? DBNull.Value);
                ins.Parameters.AddWithValue("$composers", (object?)rec.Composers ?? DBNull.Value);
                ins.Parameters.AddWithValue("$genre", (object?)rec.Genre ?? DBNull.Value);
                ins.Parameters.AddWithValue("$track", (long)rec.TrackNumber);
                ins.Parameters.AddWithValue("$bitrate", (long)rec.Bitrate);
                ins.Parameters.AddWithValue("$sub", (object?)rec.Subtitle ?? DBNull.Value);
                ins.Parameters.AddWithValue("$prod", (object?)rec.Producers ?? DBNull.Value);
                ins.Parameters.AddWithValue("$writers", (object?)rec.Writers ?? DBNull.Value);
                ins.Parameters.AddWithValue("$w", (long)rec.Width);
                ins.Parameters.AddWithValue("$h", (long)rec.Height);
                ins.Parameters.AddWithValue("$vbr", (long)rec.VideoBitrate);
                ins.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    public async Task<TimeSpan?> GetPlaybackProgressAsync(string location)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT position_ticks FROM playback_progress WHERE location = $loc;";
            cmd.Parameters.AddWithValue("$loc", location);
            object? result = cmd.ExecuteScalar();
            return result is long ticks ? TimeSpan.FromTicks(ticks) : (TimeSpan?)null;
        });
    }

    public async Task SetPlaybackProgressAsync(string location, TimeSpan position)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO playback_progress (location, position_ticks) VALUES ($loc, $ticks);";
            cmd.Parameters.AddWithValue("$loc", location);
            cmd.Parameters.AddWithValue("$ticks", position.Ticks);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task RemovePlaybackProgressAsync(string location)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM playback_progress WHERE location = $loc;";
            cmd.Parameters.AddWithValue("$loc", location);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task<IReadOnlyList<RecentEntryModel>> GetRecentEntriesAsync(int limit = MaxRecentEntries)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            List<RecentEntryModel> list = [];
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT id, kind, source_id, title, subtitle, token, last_played
                FROM recent_entries
                ORDER BY last_played DESC
                LIMIT $limit;
                """;
            cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, MaxRecentEntries));
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new RecentEntryModel(
                    r.GetString(0),
                    (RecentItemKind)r.GetInt32(1),
                    r.GetString(2),
                    r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4),
                    r.IsDBNull(5) ? null : r.GetString(5),
                    DateTimeOffset.FromUnixTimeMilliseconds(r.GetInt64(6))));
            }
            return (IReadOnlyList<RecentEntryModel>)list;
        });
    }

    public async Task UpsertRecentEntryAsync(RecentEntryModel entry)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteTransaction tx = connection.BeginTransaction();
            using (SqliteCommand cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT OR REPLACE INTO recent_entries (id, kind, source_id, title, subtitle, token, last_played)
                    VALUES ($id, $kind, $src, $title, $sub, $tok, $ts);
                    """;
                cmd.Parameters.AddWithValue("$id", entry.Id);
                cmd.Parameters.AddWithValue("$kind", (int)entry.Kind);
                cmd.Parameters.AddWithValue("$src", entry.SourceId);
                cmd.Parameters.AddWithValue("$title", entry.Title);
                cmd.Parameters.AddWithValue("$sub", (object?)entry.Subtitle ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tok", (object?)entry.Token ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$ts", entry.LastPlayed.ToUnixTimeMilliseconds());
                cmd.ExecuteNonQuery();
            }

            using (SqliteCommand trim = connection.CreateCommand())
            {
                trim.Transaction = tx;
                trim.CommandText = $"""
                    DELETE FROM recent_entries
                    WHERE id NOT IN (
                        SELECT id FROM recent_entries ORDER BY last_played DESC LIMIT {MaxRecentEntries}
                    );
                    """;
                trim.ExecuteNonQuery();
            }
            tx.Commit();
        });
    }

    public async Task RemoveRecentEntryAsync(string id)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM recent_entries WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task ClearRecentEntriesAsync()
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM recent_entries;";
            cmd.ExecuteNonQuery();
        });
    }

    public async Task<IReadOnlyList<PlaylistModel>> GetPlaylistsAsync()
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            return (IReadOnlyList<PlaylistModel>)ReadPlaylists(connection);
        });
    }

    public async Task<PlaylistModel?> GetPlaylistAsync(string id)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT id, display_name, last_updated FROM playlists WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            using SqliteDataReader r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            return new PlaylistModel(r.GetString(0), r.GetString(1), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(2)));
        });
    }

    public async Task<PlaylistModel> CreatePlaylistAsync(string displayName)
    {
        await InitializeAsync();
        string id = Guid.NewGuid().ToString("N");
        DateTimeOffset now = DateTimeOffset.UtcNow;
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "INSERT INTO playlists (id, display_name, last_updated) VALUES ($id, $name, $ts);";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$name", displayName.Trim());
            cmd.Parameters.AddWithValue("$ts", now.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        });
        return new PlaylistModel(id, displayName.Trim(), now);
    }

    public async Task RenamePlaylistAsync(string id, string newDisplayName)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE playlists SET display_name = $name, last_updated = $ts WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.Parameters.AddWithValue("$name", newDisplayName.Trim());
            cmd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            cmd.ExecuteNonQuery();
        });
    }

    public async Task DeletePlaylistAsync(string id)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM playlists WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task<IReadOnlyList<PlaylistItemRecord>> GetPlaylistItemsAsync(string playlistId)
    {
        await InitializeAsync();
        return await Task.Run(() =>
        {
            List<PlaylistItemRecord> list = [];
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = """
                SELECT id, playlist_id, path, sort_order
                FROM playlist_items
                WHERE playlist_id = $pid
                ORDER BY sort_order ASC, id ASC;
                """;
            cmd.Parameters.AddWithValue("$pid", playlistId);
            using SqliteDataReader r = cmd.ExecuteReader();
            while (r.Read())
            {
                list.Add(new PlaylistItemRecord(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3)));
            }
            return (IReadOnlyList<PlaylistItemRecord>)list;
        });
    }

    public async Task AddPlaylistItemsAsync(string playlistId, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteTransaction tx = connection.BeginTransaction();
            int nextOrder = 0;
            using (SqliteCommand maxCmd = connection.CreateCommand())
            {
                maxCmd.Transaction = tx;
                maxCmd.CommandText = "SELECT COALESCE(MAX(sort_order), -1) + 1 FROM playlist_items WHERE playlist_id = $pid;";
                maxCmd.Parameters.AddWithValue("$pid", playlistId);
                nextOrder = Convert.ToInt32(maxCmd.ExecuteScalar());
            }

            foreach (string path in paths)
            {
                using SqliteCommand ins = connection.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO playlist_items (playlist_id, path, sort_order) VALUES ($pid, $path, $ord);";
                ins.Parameters.AddWithValue("$pid", playlistId);
                ins.Parameters.AddWithValue("$path", path);
                ins.Parameters.AddWithValue("$ord", nextOrder++);
                ins.ExecuteNonQuery();
            }

            using (SqliteCommand upd = connection.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = "UPDATE playlists SET last_updated = $ts WHERE id = $pid;";
                upd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                upd.Parameters.AddWithValue("$pid", playlistId);
                upd.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    public async Task RemovePlaylistItemAsync(long itemId)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteCommand cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM playlist_items WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", itemId);
            cmd.ExecuteNonQuery();
        });
    }

    public async Task ReplacePlaylistItemsAsync(string playlistId, IReadOnlyList<string> orderedPaths)
    {
        await InitializeAsync();
        await Task.Run(() =>
        {
            using SqliteConnection connection = OpenConnection();
            using SqliteTransaction tx = connection.BeginTransaction();
            using (SqliteCommand del = connection.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM playlist_items WHERE playlist_id = $pid;";
                del.Parameters.AddWithValue("$pid", playlistId);
                del.ExecuteNonQuery();
            }

            for (int i = 0; i < orderedPaths.Count; i++)
            {
                using SqliteCommand ins = connection.CreateCommand();
                ins.Transaction = tx;
                ins.CommandText = "INSERT INTO playlist_items (playlist_id, path, sort_order) VALUES ($pid, $path, $ord);";
                ins.Parameters.AddWithValue("$pid", playlistId);
                ins.Parameters.AddWithValue("$path", orderedPaths[i]);
                ins.Parameters.AddWithValue("$ord", i);
                ins.ExecuteNonQuery();
            }

            tx.Commit();
        });
    }

    private static List<PlaylistModel> ReadPlaylists(SqliteConnection connection)
    {
        List<PlaylistModel> list = [];
        using SqliteCommand cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id, display_name, last_updated FROM playlists ORDER BY display_name COLLATE NOCASE ASC;";
        using SqliteDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new PlaylistModel(r.GetString(0), r.GetString(1), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(2))));
        }
        return list;
    }

    private const string CreateLibraryFoldersSql = """
        CREATE TABLE IF NOT EXISTS library_folders (
            id         INTEGER PRIMARY KEY AUTOINCREMENT,
            path       TEXT    UNIQUE NOT NULL,
            media_type INTEGER        NOT NULL
        );
        """;

    private const string CreateMediaRecordsSql = """
        CREATE TABLE IF NOT EXISTS media_records (
            path           TEXT PRIMARY KEY,
            title          TEXT,
            media_type     INTEGER,
            date_added     INTEGER,
            duration_ticks INTEGER,
            year           INTEGER,
            artist         TEXT,
            album          TEXT,
            album_artist   TEXT,
            composers      TEXT,
            genre          TEXT,
            track_number   INTEGER,
            bitrate        INTEGER,
            subtitle       TEXT,
            producers      TEXT,
            writers        TEXT,
            width          INTEGER,
            height         INTEGER,
            video_bitrate  INTEGER
        );
        """;

    private const string CreatePlaybackProgressSql = """
        CREATE TABLE IF NOT EXISTS playback_progress (
            location       TEXT    PRIMARY KEY,
            position_ticks INTEGER NOT NULL
        );
        """;

    private const string CreateRecentEntriesSql = """
        CREATE TABLE IF NOT EXISTS recent_entries (
            id          TEXT    PRIMARY KEY,
            kind        INTEGER NOT NULL,
            source_id   TEXT    NOT NULL,
            title       TEXT    NOT NULL,
            subtitle    TEXT,
            token       TEXT,
            last_played INTEGER NOT NULL
        );
        """;

    private const string CreatePlaylistsSql = """
        CREATE TABLE IF NOT EXISTS playlists (
            id           TEXT PRIMARY KEY,
            display_name TEXT    NOT NULL,
            last_updated INTEGER NOT NULL
        );
        """;

    private const string CreatePlaylistItemsSql = """
        CREATE TABLE IF NOT EXISTS playlist_items (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            playlist_id TEXT    NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
            path        TEXT    NOT NULL,
            sort_order  INTEGER NOT NULL
        );
        """;
}
