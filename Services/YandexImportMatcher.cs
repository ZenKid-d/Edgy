using System.Text.RegularExpressions;
using Edgy.Models;

namespace Edgy.Services;

// Resolves a single Яндекс Музыка track to a playable Edgy Track by searching
// YouTube Music (primary) and SoundCloud (fallback) via YtDlpService. Picks
// the best candidate by artist + duration + title-similarity score.
public class YandexImportMatcher
{
    private readonly YtDlpService _ytdlp;

    public YandexImportMatcher(YtDlpService ytdlp) => _ytdlp = ytdlp;

    public async Task<MatchResult> MatchAsync(YaTrack ya, CancellationToken ct = default)
    {
        // 1) YouTube primary, "Artist - Title".
        var match = await TryMatchAsync(ya, $"{ya.Artist} - {ya.Title}", MusicSource.YouTube, ct);
        if (match != null) return new MatchResult(ya, match);

        // 2) YouTube secondary, "Title Artist" (no dash).
        match = await TryMatchAsync(ya, $"{ya.Title} {ya.Artist}", MusicSource.YouTube, ct);
        if (match != null) return new MatchResult(ya, match);

        // 3) SoundCloud fallback.
        match = await TryMatchAsync(ya, $"{ya.Artist} {ya.Title}", MusicSource.SoundCloud, ct);
        return new MatchResult(ya, match);
    }

    private async Task<Track?> TryMatchAsync(
        YaTrack ya, string query, MusicSource source, CancellationToken ct)
    {
        List<Track> candidates;
        try
        {
            candidates = await _ytdlp.SearchAsync(query, source, ct);
        }
        catch
        {
            return null;
        }

        var yaArtistTokens = TokensFromArtist(ya.Artist);
        var yaTitleNorm = Normalise(ya.Title);

        Track? best = null;
        double bestScore = -1;

        for (var i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];

            // --- Artist gate ---
            var candArtistTokens = TokensFromArtist(c.Artist);
            if (!yaArtistTokens.Overlaps(candArtistTokens)) continue;

            // --- Duration gate ---
            double durScore;
            if (ya.DurationSec <= 0 || c.DurationSeconds <= 0)
            {
                durScore = 0.5;
            }
            else
            {
                var diff = Math.Abs(c.DurationSeconds - ya.DurationSec);
                if (diff > 15) continue;
                durScore = diff <= 5 ? 1.0 : 1.0 - (diff - 5) / 10.0;
            }

            // --- Title similarity ---
            var candTitleNorm = Normalise(c.Title);
            var titleSim = Similarity(yaTitleNorm, candTitleNorm);
            if (titleSim < 0.6) continue;

            // Earlier results from yt-dlp tend to be more relevant.
            var posBonus = 1.0 - i / (double)Math.Max(1, candidates.Count);
            var score = 0.6 * titleSim + 0.3 * durScore + 0.1 * posBonus;

            if (score > bestScore)
            {
                bestScore = score;
                best = c;
            }
        }

        return best;
    }

    private static HashSet<string> TokensFromArtist(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return new HashSet<string>();
        var stripped = Regex.Replace(
            artist.ToLowerInvariant(),
            @"\b(feat|ft|featuring|with|и|and)\b\.?", " ");
        var parts = Regex.Split(stripped, @"[,/&\s]+")
                         .Where(s => s.Length >= 2)
                         .ToArray();
        return new HashSet<string>(parts);
    }

    private static string Normalise(string s)
    {
        s = s.ToLowerInvariant();
        s = Regex.Replace(s, @"\s*[\(\[][^\)\]]*[\)\]]", " "); // drop "(remix)" etc.
        s = Regex.Replace(s, @"[^\p{L}\p{Nd}]+", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    // Levenshtein ratio in [0..1], 1 = identical.
    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        if (a.Length == 0 || b.Length == 0) return 0;

        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(
                    Math.Min(curr[j - 1] + 1, prev[j] + 1),
                    prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        var dist = prev[b.Length];
        var max = Math.Max(a.Length, b.Length);
        return 1.0 - dist / (double)max;
    }
}
