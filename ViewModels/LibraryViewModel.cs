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
