using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Edgy.Models;

namespace Edgy.Services;

public class YtDlpService
{
    private const int TimeoutMs = 15000;
    private const int FlatSearchTimeoutMs = 20000;
    private const int SearchTimeoutMs = 120000;
    // How many top music candidates to resolve to full metadata.
    private const int CandidateLimit = 28;

    public Task<List<Track>> SearchAsync(string query, MusicSource source, CancellationToken ct = default) =>
        source == MusicSource.SoundCloud
            ? SearchSoundCloudAsync(query, ct)
            : SearchYouTubeAsync(query, ct);

    private async Task<List<Track>> SearchYouTubeAsync(string query, CancellationToken ct)
    {
        // Phase 1a (fast): flat YouTube Music search. For broad/artist queries this
        // returns only a handful of direct song ids plus an auto-generated
        // "RDCLAK…" playlist that holds the artist's top tracks — capture both.
        var searchUrl = $"https://music.youtube.com/search?q={Uri.EscapeDataString(query)}";
        var searchOut = await RunYtDlpAsync(
            $"--dump-json --no-warnings --flat-playlist \"{searchUrl}\"", ct, FlatSearchTimeoutMs);

        var ids = new List<string>();
        var seen = new HashSet<string>();
        string? topPlaylist = null;
        foreach (var line in searchOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                var id = JObject.Parse(line)["id"]?.ToString() ?? string.Empty;
                if (IsVideoId(id)) { if (seen.Add(id)) ids.Add(id); }
                else if (topPlaylist == null && id.StartsWith("VLRDCLAK"))
                    topPlaylist = id[2..]; // strip "VL" → real list id
            }
            catch { }
        }

        // Phase 1b (fast): expand that top-tracks playlist flat for full coverage.
        if (topPlaylist != null)
        {
            var plUrl = $"https://music.youtube.com/playlist?list={topPlaylist}";
            var plOut = await RunYtDlpAsync(
                $"--dump-json --no-warnings --flat-playlist --playlist-items 1:40 \"{plUrl}\"",
                ct, FlatSearchTimeoutMs);
            foreach (var line in plOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!line.StartsWith('{')) continue;
                try
                {
                    var id = JObject.Parse(line)["id"]?.ToString() ?? string.Empty;
                    if (IsVideoId(id) && seen.Add(id)) ids.Add(id);
                }
                catch { }
            }
        }

        if (ids.Count == 0) return [];
        ids = ids.Take(CandidateLimit).ToList();

        // Phase 2 (bounded): resolve full metadata for the candidates only. This
        // avoids the multi-minute shelf/album expansion of a non-flat music search.
        var urls = string.Join(" ", ids.Select(i => $"\"https://music.youtube.com/watch?v={i}\""));
        var output = await RunYtDlpAsync(
            $"--dump-json --no-warnings {urls}", ct, SearchTimeoutMs);

        var tracks = new List<Track>();
        var dedupe = new HashSet<string>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                var json = JObject.Parse(line);
                var id = json["id"]?.ToString() ?? string.Empty;
                if (!IsVideoId(id)) continue;

                var artistsArr = json["artists"] as JArray;
                var duration = (int)(json["duration"]?.ToObject<double>() ?? 0);

                // Keep catalog songs (have an "artists" array) and music videos
                // (song-length clips). Drop podcasts/interviews/reactions/mixes,
                // which have no artists and run far longer than a track.
                var isCatalog = artistsArr is { Count: > 0 };
                if (!isCatalog && (duration < 45 || duration > 660)) continue;

                var rawTitle = json["title"]?.ToString() ?? "Unknown";
                var title = CleanTitle(rawTitle);
                var artist = isCatalog
                    ? string.Join(", ", artistsArr!.Select(a => a.ToString()))
                    : CleanChannel(json["channel"]?.ToString()
                                   ?? json["uploader"]?.ToString() ?? "Unknown");

                // Collapse the same song appearing under several video ids
                // (e.g. audio track + official video).
                if (!dedupe.Add($"{artist}|{title}".ToLowerInvariant())) continue;

                var thumbnail = string.Empty;
                if (json["thumbnails"] is JArray thumbs && thumbs.Count > 0)
                    thumbnail = thumbs.Last?["url"]?.ToString() ?? string.Empty;
                else
                    thumbnail = json["thumbnail"]?.ToString() ?? string.Empty;

                tracks.Add(new Track
                {
                    Id = id,
                    Title = string.IsNullOrWhiteSpace(title) ? rawTitle : title,
                    Artist = artist,
                    ThumbnailUrl = thumbnail,
                    DurationSeconds = duration
                });
            }
            catch { }
        }

        return tracks;
    }

    private static bool IsVideoId(string id) =>
        id.Length == 11 && id.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-');

    // "Drake - God's Plan (Official Music Video)" → "God's Plan"
    private static string CleanTitle(string t)
    {
        t = Regex.Replace(t, @"\s*[\(\[][^\)\]]*[\)\]]", "");
        var dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && dash < 40) t = t[(dash + 3)..];
        return t.Trim();
    }

    private static string CleanChannel(string ch)
    {
        if (ch.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            return ch[..^" - Topic".Length].Trim();
        if (ch.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase))
            return ch[..^"VEVO".Length].Trim();
        return ch;
    }

    private async Task<List<Track>> SearchSoundCloudAsync(string query, CancellationToken ct)
    {
        var q = query.Replace("\"", string.Empty);
        // Flat keeps it fast (~2s); flat scsearch still yields webpage_url,
        // uploader, title and duration — enough for the list and playback.
        var output = await RunYtDlpAsync(
            $"--dump-json --no-warnings --flat-playlist \"scsearch25:{q}\"", ct, FlatSearchTimeoutMs);

        var tracks = new List<Track>();
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.StartsWith('{')) continue;
            try
            {
                var json = JObject.Parse(line);
                var id = json["id"]?.ToString() ?? string.Empty;
                var webpage = json["webpage_url"]?.ToString() ?? string.Empty;
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(webpage)) continue;

                var thumbnail = string.Empty;
                if (json["thumbnails"] is JArray thumbs && thumbs.Count > 0)
                    thumbnail = thumbs.Last?["url"]?.ToString() ?? string.Empty;
                else
                    thumbnail = json["thumbnail"]?.ToString() ?? string.Empty;

                tracks.Add(new Track
                {
                    Id = id,
                    Title = json["title"]?.ToString() ?? "Unknown",
                    Artist = json["uploader"]?.ToString() ?? "Unknown",
                    ThumbnailUrl = thumbnail,
                    DurationSeconds = (int)(json["duration"]?.ToObject<double>() ?? 0),
                    Source = MusicSource.SoundCloud,
                    SourceUrl = webpage
                });
            }
            catch { }
        }

        return tracks;
    }

    // Returns a playable location: a direct stream URL (YouTube) or a local
    // file path (SoundCloud — HLS-only, so yt-dlp+ffmpeg downloads it first).
    public async Task<string> ResolvePlaybackAsync(Track track, CancellationToken ct = default)
    {
        if (track.Source != MusicSource.SoundCloud)
            return await GetStreamUrlAsync(track.Id, ct);

        Directory.CreateDirectory(ScCacheDir);
        var existing = Directory.GetFiles(ScCacheDir, track.Id + ".*");
        if (existing.Length > 0) return existing[0];

        var outTemplate = Path.Combine(ScCacheDir, "%(id)s.%(ext)s");
        await RunYtDlpAsync(
            $"-f bestaudio --no-playlist --no-warnings -o \"{outTemplate}\" \"{track.SourceUrl}\"",
            ct, SearchTimeoutMs);

        var produced = Directory.GetFiles(ScCacheDir, track.Id + ".*");
        if (produced.Length == 0)
            throw new Exception("SoundCloud needs ffmpeg. Install: winget install ffmpeg");
        return produced[0];
    }

    public async Task<string> GetStreamUrlAsync(string videoId, CancellationToken ct = default)
    {
        var url = $"https://www.youtube.com/watch?v={videoId}";
        var args = $"-f bestaudio --get-url --no-warnings \"{url}\"";
        var output = await RunYtDlpAsync(args, ct);
        return output.Trim().Split('\n')[0].Trim();
    }

    public static string ScCacheDir => Path.Combine(Path.GetTempPath(), "Edgy", "sc");

    public static void CleanupCache()
    {
        try
        {
            if (Directory.Exists(ScCacheDir)) Directory.Delete(ScCacheDir, true);
        }
        catch { }
    }

    private async Task<string> RunYtDlpAsync(string args, CancellationToken ct, int timeoutMs = TimeoutMs)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);

        var psi = new ProcessStartInfo("yt-dlp", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start yt-dlp");

        var output = await process.StandardOutput.ReadToEndAsync(cts.Token);
        await process.WaitForExitAsync(cts.Token);
        return output;
    }

    public static bool IsAvailable()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("yt-dlp", "--version")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(2000);
            return p?.ExitCode == 0;
        }
        catch { return false; }
    }
}
