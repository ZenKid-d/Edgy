using System.Collections.ObjectModel;

namespace Edgy.Models;

public class Playlist
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public ObservableCollection<Track> Tracks { get; set; } = [];
}
