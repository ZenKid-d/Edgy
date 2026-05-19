namespace Edgy.Models;

// Persisted (encrypted) user library: liked tracks + playlists.
public class LibraryData
{
    public List<Track> Liked { get; set; } = [];
    public List<Playlist> Playlists { get; set; } = [];
    public int NextPlaylistId { get; set; } = 1;
}
