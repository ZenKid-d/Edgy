using Edgy.Models;

namespace Edgy.Models;

// Lightweight DTOs for Яндекс Музыка → Edgy import. They mirror only the
// fields we actually use; the rest of the JSON is ignored.

public sealed record YaTrackRef(long Id, long? AlbumId);

public sealed record YaTrack(
    long Id,
    string Title,
    string Artist,
    int DurationSec,
    string? CoverUrl);

public sealed record YaPlaylist(
    long Kind,
    string Title,
    int TrackCount);

public sealed record YaPlaylistFull(
    YaPlaylist Meta,
    IReadOnlyList<YaTrack> Tracks);

// Used by the import view-model to bind the picker list.
public class YandexImportItem
{
    public bool IsSelected { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Count { get; set; }
    public bool IsLikes { get; set; }
    public long? Kind { get; set; }
}

// Result of resolving a single Yandex track against YT Music / SoundCloud.
public sealed record MatchResult(
    YaTrack Source,
    Track? Match);

public class YandexAuthException : Exception
{
    public YandexAuthException(string message) : base(message) { }
}
