using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public partial class LibraryViewModel : ObservableObject
{
    private readonly LibraryService _store;
    private readonly LibraryData _data;
    private Track? _currentTrack;

    public ObservableCollection<Track> Liked { get; } = [];
    public ObservableCollection<Playlist> Playlists { get; } = [];

    [ObservableProperty] private Playlist? _selectedPlaylist;
    [ObservableProperty] private string _newPlaylistName = string.Empty;
    [ObservableProperty] private bool _isCurrentLiked;

    // Raised when the user picks a liked / playlist track to play.
    public event Action<Track>? PlayRequested;

    public LibraryViewModel(LibraryService store)
    {
        _store = store;
        _data = _store.Load();
        foreach (var t in _data.Liked) Liked.Add(t);
        foreach (var p in _data.Playlists) Playlists.Add(p);
        SelectedPlaylist = Playlists.FirstOrDefault();
    }

    private static bool Same(Track a, Track b) => a.Id == b.Id && a.Source == b.Source;

    public bool IsLiked(Track t) => _data.Liked.Any(x => Same(x, t));

    private void Persist() => _store.Save(_data);

    // Persisted Яндекс Музыка OAuth token. Setter writes through to the
    // encrypted library file.
    public string? YandexToken
    {
        get => _data.YandexToken;
        set
        {
            if (_data.YandexToken == value) return;
            _data.YandexToken = value;
            Persist();
        }
    }

    // Bulk-add the result of a Yandex Music import: new liked tracks at the
    // top of Liked (deduped), each Yandex playlist as a new Edgy playlist
    // (with name-collision suffixing). A single Persist() at the end keeps
    // the disk I/O down.
    public void ImportFromYandex(
        IEnumerable<Track> liked,
        IEnumerable<(string Name, IEnumerable<Track> Tracks)> playlists)
    {
        foreach (var t in liked)
        {
            if (_data.Liked.Any(x => Same(x, t))) continue;
            _data.Liked.Insert(0, t);
            Liked.Insert(0, t);
        }

        foreach (var (name, tracks) in playlists)
        {
            var finalName = MakeUniqueName(name);
            var p = new Playlist { Id = _data.NextPlaylistId++, Name = finalName };
            foreach (var t in tracks)
            {
                if (p.Tracks.Any(x => Same(x, t))) continue;
                p.Tracks.Add(t);
            }
            _data.Playlists.Add(p);
            Playlists.Add(p);
        }

        Persist();
    }

    private string MakeUniqueName(string desired)
    {
        if (!_data.Playlists.Any(p => p.Name == desired)) return desired;
        var withSuffix = $"{desired} (Yandex)";
        if (!_data.Playlists.Any(p => p.Name == withSuffix)) return withSuffix;
        for (var i = 2; i < 1000; i++)
        {
            var n = $"{desired} (Yandex {i})";
            if (!_data.Playlists.Any(p => p.Name == n)) return n;
        }
        return $"{desired} (Yandex {Guid.NewGuid():N})";
    }

    // Called by MainViewModel when the now-playing track changes so the
    // heart in the player bar reflects the right state.
    public void SetCurrentTrack(Track? track)
    {
        _currentTrack = track;
        IsCurrentLiked = track != null && IsLiked(track);
    }

    [RelayCommand]
    private void ToggleLike(Track? track)
    {
        if (track == null) return;

        var existing = _data.Liked.FirstOrDefault(x => Same(x, track));
        if (existing != null)
        {
            _data.Liked.Remove(existing);
            var ui = Liked.FirstOrDefault(x => Same(x, track));
            if (ui != null) Liked.Remove(ui);
        }
        else
        {
            _data.Liked.Insert(0, track);
            Liked.Insert(0, track);
        }

        if (_currentTrack != null && Same(_currentTrack, track))
            IsCurrentLiked = existing == null;

        Persist();
    }

    [RelayCommand]
    private void ToggleCurrentLike()
    {
        if (_currentTrack != null) ToggleLike(_currentTrack);
    }

    [RelayCommand]
    private void PlayTrack(Track track) => PlayRequested?.Invoke(track);

    [RelayCommand]
    private void CreatePlaylist()
    {
        var name = NewPlaylistName?.Trim();
        if (string.IsNullOrEmpty(name))
            name = $"Playlist {_data.Playlists.Count + 1}";

        var p = new Playlist { Id = _data.NextPlaylistId++, Name = name };
        _data.Playlists.Add(p);
        Playlists.Add(p);
        SelectedPlaylist = p;
        NewPlaylistName = string.Empty;
        Persist();
    }

    [RelayCommand]
    private void DeletePlaylist(Playlist? playlist)
    {
        if (playlist == null) return;
        _data.Playlists.RemoveAll(p => p.Id == playlist.Id);
        Playlists.Remove(playlist);
        if (SelectedPlaylist == playlist) SelectedPlaylist = Playlists.FirstOrDefault();
        Persist();
    }

    [RelayCommand]
    private void SelectPlaylist(Playlist? playlist)
    {
        if (playlist != null) SelectedPlaylist = playlist;
    }

    [RelayCommand]
    private void AddToSelectedPlaylist(Track? track)
    {
        if (track == null || SelectedPlaylist == null) return;
        if (SelectedPlaylist.Tracks.Any(x => Same(x, track))) return;
        SelectedPlaylist.Tracks.Add(track);
        Persist();
    }

    [RelayCommand]
    private void RemoveFromSelectedPlaylist(Track? track)
    {
        if (track == null || SelectedPlaylist == null) return;
        var ui = SelectedPlaylist.Tracks.FirstOrDefault(x => Same(x, track));
        if (ui != null) SelectedPlaylist.Tracks.Remove(ui);
        Persist();
    }
}
