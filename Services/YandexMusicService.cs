using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using Edgy.Models;

namespace Edgy.Services;

// Thin wrapper around the (unofficial but well-known) Yandex Music REST API
// used only to read the *user's own* data — likes and playlists — with their
// OAuth token. All endpoints go through https://api.music.yandex.net and
// require "Authorization: OAuth <token>". JSON parsing matches the style of
// YtDlpService.cs (JObject, no attribute-driven DTOs).
public class YandexMusicService
{
    private const string ApiBase = "https://api.music.yandex.net";

    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(20)
    };
    private string? _token;

    public bool HasToken => !string.IsNullOrEmpty(_token);

    public void SetToken(string? token)
    {
        _token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    }

    public async Task<string> GetUidAsync(CancellationToken ct = default)
    {
        var root = await GetJsonAsync("/account/status", ct);
        var uid = root["result"]?["account"]?["uid"]?.ToString();
        if (string.IsNullOrEmpty(uid))
            throw new InvalidOperationException("Yandex: no uid in /account/status");
        return uid;
    }

    public async Task<List<YaTrackRef>> GetLikedTrackRefsAsync(string uid, CancellationToken ct = default)
    {
        var root = await GetJsonAsync($"/users/{uid}/likes/tracks", ct);
        var arr = root["result"]?["library"]?["tracks"] as JArray ?? [];
        var result = new List<YaTrackRef>(arr.Count);
        foreach (var item in arr)
        {
            if (!long.TryParse(item["id"]?.ToString(), out var id)) continue;
            long? album = long.TryParse(item["albumId"]?.ToString(), out var a) ? a : null;
            result.Add(new YaTrackRef(id, album));
        }
        return result;
    }

    // Resolves a batch of track ids to full metadata. Yandex accepts up to
    // ~200 ids per request; we chunk to be safe.
    public async Task<List<YaTrack>> GetTracksMetaAsync(
        IEnumerable<long> ids, CancellationToken ct = default)
    {
        var all = ids.Distinct().ToList();
        var result = new List<YaTrack>(all.Count);
        const int chunk = 200;
        for (var i = 0; i < all.Count; i += chunk)
        {
            var slice = all.Skip(i).Take(chunk);
            var form = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>(
                    "track-ids", string.Join(",", slice)),
                new KeyValuePair<string, string>("with-positions", "false"),
            });
            var root = await PostJsonAsync("/tracks", form, ct);
            if (root["result"] is JArray tracks)
                foreach (var t in tracks)
                    if (TryParseTrack(t, out var ya)) result.Add(ya);
        }
        return result;
    }

    public async Task<List<YaPlaylist>> GetPlaylistsAsync(string uid, CancellationToken ct = default)
    {
        var root = await GetJsonAsync($"/users/{uid}/playlists/list", ct);
        var arr = root["result"] as JArray ?? [];
        var result = new List<YaPlaylist>(arr.Count);
        foreach (var item in arr)
        {
            if (!long.TryParse(item["kind"]?.ToString(), out var kind)) continue;
            var title = item["title"]?.ToString() ?? "Untitled";
            var count = (int)(item["trackCount"]?.ToObject<int>() ?? 0);
            result.Add(new YaPlaylist(kind, title, count));
        }
        return result;
    }

    public async Task<YaPlaylistFull> GetPlaylistAsync(
        string uid, long kind, CancellationToken ct = default)
    {
        var root = await GetJsonAsync(
            $"/users/{uid}/playlists/{kind}?rich-tracks=true", ct);

        var pl = root["result"];
        var title = pl?["title"]?.ToString() ?? "Untitled";
        var count = (int)(pl?["trackCount"]?.ToObject<int>() ?? 0);
        var meta = new YaPlaylist(kind, title, count);

        var tracks = new List<YaTrack>();
        if (pl?["tracks"] is JArray arr)
        {
            foreach (var entry in arr)
            {
                // Each entry has shape { id, track: {...} }.
                var t = entry["track"] ?? entry;
                if (TryParseTrack(t, out var ya)) tracks.Add(ya);
            }
        }
        return new YaPlaylistFull(meta, tracks);
    }

    // --------------------------- internals ---------------------------

    private static bool TryParseTrack(JToken t, out YaTrack ya)
    {
        ya = default!;
        if (!long.TryParse(t["id"]?.ToString(), out var id)) return false;
        var title = t["title"]?.ToString() ?? string.Empty;

        // Skip stub/unavailable entries (Yandex sometimes returns shells).
        if (string.IsNullOrEmpty(title)) return false;

        // artists: [{ name, ... }, ...]
        string artist = "Unknown";
        if (t["artists"] is JArray artists && artists.Count > 0)
            artist = string.Join(", ",
                artists.Select(a => a["name"]?.ToString())
                       .Where(n => !string.IsNullOrEmpty(n)));

        var durationMs = (long)(t["durationMs"]?.ToObject<long>() ?? 0);
        var duration = (int)Math.Round(durationMs / 1000.0);

        // coverUri = "avatars.yandex.net/get-music-content/.../%%"
        string? cover = t["coverUri"]?.ToString();
        if (!string.IsNullOrEmpty(cover))
            cover = "https://" + cover.Replace("%%", "200x200");

        ya = new YaTrack(id, title, artist, duration, cover);
        return true;
    }

    private async Task<JObject> GetJsonAsync(string path, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, ApiBase + path);
        AddAuth(req);
        return await SendAsync(req, ct);
    }

    private async Task<JObject> PostJsonAsync(string path, HttpContent body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, ApiBase + path) { Content = body };
        AddAuth(req);
        return await SendAsync(req, ct);
    }

    private void AddAuth(HttpRequestMessage req)
    {
        if (!string.IsNullOrEmpty(_token))
            req.Headers.TryAddWithoutValidation("Authorization", "OAuth " + _token);
        req.Headers.TryAddWithoutValidation(
            "User-Agent", "Yandex-Music-API");
    }

    private async Task<JObject> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);

        if (resp.StatusCode == HttpStatusCode.Unauthorized ||
            resp.StatusCode == HttpStatusCode.Forbidden)
            throw new YandexAuthException("Yandex token rejected (401/403).");

        if (!resp.IsSuccessStatusCode)
            throw new HttpRequestException(
                $"Yandex {req.Method} {req.RequestUri?.PathAndQuery}: {(int)resp.StatusCode} {resp.ReasonPhrase}");

        return JObject.Parse(body);
    }
}
