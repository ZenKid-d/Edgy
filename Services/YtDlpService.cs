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

    // Results fetched/returned per page (used for the initial search and for
    // each "load more" when the user scrolls to the bottom of the list).
    public const int PageSize = 24;

    public Task<List<Track>> SearchAsync(string query, MusicSource source, CancellationToken ct = default) =>
        SearchAsync(query, source, 0, PageSize, ct);

    public Task<List<Track>> SearchAsync(
        string query, MusicSource source, int offset, int count, CancellationToken ct = default) =>
        source == MusicSource.SoundCloud
            ? SearchSoundCloudAsync(query, offset, count, ct)
            : SearchYouTubeAsync(query, offset, count, ct);

    private async Task<List<Track>> SearchYouTubeAsync(string query, int offset, int count, CancellationToken ct)
    {
        var ids = await CollectYouTubeIdsAsync(query, ct);
        if (ids.Count <= offset) return [];
        ids = ids.Skip(offset).Take(count).ToList();
        return await ResolveYouTubeTracksAsync(ids, ct);
    }

    private async Task<List<string>> CollectYouTubeIdsAsync(string query, CancellationToken ct)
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

        return ids;
    }

    private async Task<List<Track>> ResolveYouTubeTracksAsync(List<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];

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

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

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

    private async Task<List<Track>> SearchSoundCloudAsync(string query, int offset, int count, CancellationToken ct)
    {
        var q = query.Replace("\"", string.Empty);
        // scsearch returns the first N hits; ask for enough to cover the
        // requested window, then slice off the page we want. Flat keeps it
        // fast (~2s) and still yields webpage_url/uploader/title/duration.
        var total = offset + count;
        var output = await RunYtDlpAsync(
            $"--dump-json --no-warnings --flat-playlist \"scsearch{total}:{q}\"", ct, FlatSearchTimeoutMs);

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

                // Prefer the real track artist/title (present even in flat
                // search) over the uploading account — e.g. Drake's "Sticky"
                // is posted by the "octobersveryown" account, but its
                // metadata correctly says artist=Drake, track=Sticky.
                string artist;
                if (json["artists"] is JArray artistsArr && artistsArr.Count > 0)
                    artist = string.Join(", ", artistsArr.Select(a => a.ToString()));
                else
                    artist = FirstNonEmpty(
                        json["artist"]?.ToString(),
                        json["uploader"]?.ToString()) ?? "Unknown";

                var title = FirstNonEmpty(
                    json["track"]?.ToString(),
                    json["title"]?.ToString()) ?? "Unknown";

                tracks.Add(new Track
                {
                    Id = id,
                    Title = title,
                    Artist = artist,
                    ThumbnailUrl = thumbnail,
                    DurationSeconds = (int)(json["duration"]?.ToObject<double>() ?? 0),
                    Source = MusicSource.SoundCloud,
                    SourceUrl = webpage
                });
            }
            catch { }
        }

        return tracks.Skip(offset).Take(count).ToList();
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

        // SoundCloud is HLS-only, so yt-dlp must remux with ffmpeg. The WPF
        // process doesn't always inherit the PATH entry for a winget-installed
        // ffmpeg, so point yt-dlp at it explicitly when we can locate it.
        var ffmpegDir = FfmpegDir;
        var ffmpegArg = ffmpegDir != null ? $"--ffmpeg-location \"{ffmpegDir}\" " : string.Empty;

        var result = await RunYtDlpRawAsync(
            $"-f bestaudio --no-playlist --no-warnings {ffmpegArg}-o \"{outTemplate}\" \"{track.SourceUrl}\"",
            ct, SearchTimeoutMs);

        var produced = Directory.GetFiles(ScCacheDir, track.Id + ".*");
        if (produced.Length == 0)
        {
            // Surface (and log) the real yt-dlp reason instead of guessing.
            try
            {
                File.WriteAllText(
                    Path.Combine(Path.GetDirectoryName(ScCacheDir)!, "sc-last-error.log"),
                    $"url={track.SourceUrl}\nffmpeg={ffmpegDir}\nexit={result.Code}\n\n{result.Err}");
            }
            catch { }

            if (ffmpegDir == null)
                throw new Exception("SoundCloud needs ffmpeg. Install: winget install ffmpeg");

            var err = result.Err ?? string.Empty;

            // Some official SoundCloud uploads are DRM-protected: only the
            // official site/app can decrypt them, no third-party tool can
            // download them (independent of any subscription).
            if (err.Contains("DRM", StringComparison.OrdinalIgnoreCase))
                throw new DrmProtectedException("DRM-protected — playing via SoundCloud's official player.");

            // Older yt-dlp reports the same DRM tracks as a 404 when fetching
            // the format info JSON. Treat the metadata-resolve failure the same.
            if (err.Contains("Unable to download JSON metadata", StringComparison.OrdinalIgnoreCase)
                || err.Contains("HTTP Error 404", StringComparison.OrdinalIgnoreCase)
                || err.Contains("Unable to extract", StringComparison.OrdinalIgnoreCase))
                throw new DrmProtectedException("Unavailable for direct streaming — playing via SoundCloud's official player.");

            throw new Exception($"SoundCloud: {ShortError(result.Err)}");
        }
        return produced[0];
    }

    public async Task<string> GetStreamUrlAsync(string videoId, CancellationToken ct = default)
    {
        var url = $"https://www.youtube.com/watch?v={videoId}";
        var args = $"-f bestaudio --get-url --no-warnings \"{url}\"";
        var output = await RunYtDlpAsync(args, ct);
        return output.Trim().Split('\n')[0].Trim();
    }

    private static string? _ffmpegDir;
    private static bool _ffmpegResolved;

    // Directory containing ffmpeg.exe, or null if not found. yt-dlp needs
    // ffmpeg for HLS (SoundCloud) but the GUI process may not have it on PATH.
    public static string? FfmpegDir
    {
        get
        {
            if (_ffmpegResolved) return _ffmpegDir;
            _ffmpegResolved = true;
            _ffmpegDir = FindFfmpegDir();
            return _ffmpegDir;
        }
    }

    private static string? FindFfmpegDir()
    {
        // 1. Anywhere on PATH.
        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator))
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(dir) &&
                    File.Exists(Path.Combine(dir.Trim(), "ffmpeg.exe")))
                    return dir.Trim();
            }
            catch { }
        }

        // 2. winget package locations (ffmpeg installed via winget lands here
        //    but the versioned subfolder isn't always added to PATH).
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var roots = new[]
            {
                Path.Combine(local, "Microsoft", "WinGet", "Packages"),
                Path.Combine(local, "Microsoft", "WinGet", "Links"),
            };
            foreach (var root in roots)
            {
                if (!Directory.Exists(root)) continue;
                var hit = Directory
                    .EnumerateFiles(root, "ffmpeg.exe", SearchOption.AllDirectories)
                    .FirstOrDefault();
                if (hit != null) return Path.GetDirectoryName(hit);
            }
        }
        catch { }

        return null;
    }

    public static bool IsFfmpegAvailable() => FfmpegDir != null;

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
        => (await RunYtDlpRawAsync(args, ct, timeoutMs)).Out;

    private async Task<(string Out, string Err, int Code)> RunYtDlpRawAsync(
        string args, CancellationToken ct, int timeoutMs = TimeoutMs)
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

        // Drain stderr concurrently — a long HLS download can fill the stderr
        // pipe buffer, and an unread pipe would block yt-dlp indefinitely.
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cts.Token);
        var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        await Task.WhenAll(stdoutTask, stderrTask);
        await process.WaitForExitAsync(cts.Token);
        return (stdoutTask.Result, stderrTask.Result, process.ExitCode);
    }

    // Last error line from yt-dlp, trimmed for display in a toast.
    private static string ShortError(string? stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr)) return "unknown error";
        var line = stderr
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
            ?? stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()
            ?? "unknown error";
        line = line.Replace("ERROR:", "").Trim();
        return line.Length > 160 ? line[..160] + "…" : line;
    }

    public static bool IsAvailable()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("yt-dlp", "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });
            if (p == null) return false;
            // Cold Python/yt-dlp startup can take several seconds; drain the
            // output pipe and wait generously. Only read ExitCode once the
            // process has actually exited (accessing it early throws).
            p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(15000))
            {
                try { p.Kill(); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch { return false; }
    }
}
