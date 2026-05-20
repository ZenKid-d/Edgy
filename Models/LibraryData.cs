namespace Edgy.Models;

// Persisted (encrypted) user library: liked tracks + playlists.
public class LibraryData
{
    public List<Track> Liked { get; set; } = [];
    public List<Playlist> Playlists { get; set; } = [];
    public int NextPlaylistId { get; set; } = 1;

    // OAuth token for Яндекс Музыка import. Rides the same DPAPI envelope
    // as the rest of the library, so it's encrypted on disk.
    public string? YandexToken { get; set; }
}
