using System.IO;
using Microsoft.Data.Sqlite;
using Edgy.Models;

namespace Edgy.Services;

public class DatabaseService
{
    private readonly string _connectionString;

    public DatabaseService()
    {
        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Edgy", "edgy.db");
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        _connectionString = $"Data Source={dbPath}";
        InitializeDatabase();
    }

    private void InitializeDatabase()
    {
        using var conn = new SqliteConnection(_connectionString);
        conn.Open();

        conn.Execute(@"
            CREATE TABLE IF NOT EXISTS listen_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                track_id TEXT NOT NULL,
                title TEXT NOT NULL,
                artist TEXT NOT NULL,
                thumbnail_url TEXT,
                played_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );
        ");
    }

    public async Task RecordPlayAsync(Track track)
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync(
            "INSERT INTO listen_history (track_id, title, artist, thumbnail_url, played_at) VALUES (@id, @title, @artist, @thumb, @at)",
            new { id = track.Id, title = track.Title, artist = track.Artist, thumb = track.ThumbnailUrl, at = DateTime.UtcNow.ToString("o") });
    }

    public async Task<List<Track>> GetHistoryAsync(int limit = 50)
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT track_id, title, artist, thumbnail_url FROM listen_history ORDER BY played_at DESC LIMIT @limit";
        cmd.Parameters.AddWithValue("@limit", limit);

        var tracks = new List<Track>();
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tracks.Add(new Track
            {
                Id = reader.GetString(0),
                Title = reader.GetString(1),
                Artist = reader.GetString(2),
                ThumbnailUrl = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
            });
        }
        return tracks;
    }

    public async Task<AppSettings> LoadSettingsAsync()
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();

        var settings = new AppSettings();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM settings";

        var ci = System.Globalization.CultureInfo.InvariantCulture;
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var key = reader.GetString(0);
            var val = reader.GetString(1);
            switch (key)
            {
                case "AccentColor": settings.AccentColor = val; break;
                case "Volume" when float.TryParse(val, out var v): settings.Volume = v; break;
                case "BackgroundTheme": settings.BackgroundTheme = val; break;
                case "DynamicBackground": settings.DynamicBackground = val == "1" || val == "True"; break;
                case "DynamicIntensity" when double.TryParse(val, System.Globalization.NumberStyles.Float, ci, out var di):
                    settings.DynamicIntensity = di; break;
                case "GlassStrength" when double.TryParse(val, System.Globalization.NumberStyles.Float, ci, out var gs):
                    settings.GlassStrength = gs; break;
                case "UiRadius" when double.TryParse(val, System.Globalization.NumberStyles.Float, ci, out var r):
                    settings.UiRadius = r; break;
                case "SearchSource": settings.SearchSource = val; break;
                case "FullscreenBackground": settings.FullscreenBackground = val; break;
                case "Shuffle": settings.Shuffle = val == "1" || val == "True"; break;
                case "Repeat": settings.Repeat = val; break;
            }
        }
        return settings;
    }

    public async Task SaveSettingAsync(string key, string value)
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        await conn.ExecuteAsync(
            "INSERT INTO settings (key, value) VALUES (@k, @v) ON CONFLICT(key) DO UPDATE SET value=@v",
            new { k = key, v = value });
    }
}

file static class SqliteExtensions
{
    public static void Execute(this SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static async Task ExecuteAsync(this SqliteConnection conn, string sql, object? parms = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        if (parms != null)
            foreach (var prop in parms.GetType().GetProperties())
                cmd.Parameters.AddWithValue("@" + prop.Name, prop.GetValue(parms) ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}
