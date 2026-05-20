using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public enum RepeatMode { Off, All, One }

public partial class QueueViewModel : ObservableObject
{
    private readonly DatabaseService _db;
    private static readonly Random _rng = new();

    [ObservableProperty] private int _currentIndex = -1;
    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private RepeatMode _repeat = RepeatMode.Off;

    public ObservableCollection<Track> Queue { get; } = [];

    public event Action<Track>? PlayRequested;

    public QueueViewModel(DatabaseService db) => _db = db;

    public Track? CurrentTrack => CurrentIndex >= 0 && CurrentIndex < Queue.Count
        ? Queue[CurrentIndex] : null;

    public bool HasNext => Repeat != RepeatMode.Off || Shuffle || CurrentIndex < Queue.Count - 1;
    public bool HasPrevious => Repeat != RepeatMode.Off || Shuffle || CurrentIndex > 0;

    partial void OnShuffleChanged(bool value)
    {
        _ = _db.SaveSettingAsync("Shuffle", value ? "1" : "0");
        RefreshNavigationState();
    }

    partial void OnRepeatChanged(RepeatMode value)
    {
        _ = _db.SaveSettingAsync("Repeat", value.ToString());
        RefreshNavigationState();
    }

    // Replace the queue with a list (e.g. all search results / a playlist)
    // and start playing one of its tracks, so Next/Previous traverse it.
    public void SetQueue(IEnumerable<Track> tracks, Track start)
    {
        Queue.Clear();
        foreach (var t in tracks) Queue.Add(t);

        var idx = Queue.IndexOf(start);
        if (idx < 0)
        {
            Queue.Insert(0, start);
            idx = 0;
        }
        CurrentIndex = idx;
        RefreshNavigationState();
        PlayRequested?.Invoke(start);
    }

    public void Enqueue(Track track, bool playNow = true)
    {
        if (playNow)
        {
            Queue.Insert(0, track);
            CurrentIndex = 0;
            PlayRequested?.Invoke(track);
        }
        else
        {
            Queue.Add(track);
        }
        RefreshNavigationState();
    }

    public Track? MoveNext()
    {
        if (Queue.Count == 0) return null;

        // Repeat-one: replay the same track.
        if (Repeat == RepeatMode.One && CurrentTrack != null)
            return CurrentTrack;

        if (Shuffle)
        {
            CurrentIndex = RandomIndex();
            RefreshNavigationState();
            return CurrentTrack;
        }

        if (CurrentIndex < Queue.Count - 1)
            CurrentIndex++;
        else if (Repeat == RepeatMode.All)
            CurrentIndex = 0;          // wrap to start
        else
            return null;               // end of queue

        RefreshNavigationState();
        return CurrentTrack;
    }

    public Track? MovePrevious()
    {
        if (Queue.Count == 0) return null;

        if (Repeat == RepeatMode.One && CurrentTrack != null)
            return CurrentTrack;

        if (Shuffle)
        {
            CurrentIndex = RandomIndex();
            RefreshNavigationState();
            return CurrentTrack;
        }

        if (CurrentIndex > 0)
            CurrentIndex--;
        else if (Repeat == RepeatMode.All)
            CurrentIndex = Queue.Count - 1;   // wrap to end
        else
            return null;

        RefreshNavigationState();
        return CurrentTrack;
    }

    // A random index other than the current one (when possible).
    private int RandomIndex()
    {
        if (Queue.Count <= 1) return 0;
        int idx;
        do { idx = _rng.Next(Queue.Count); } while (idx == CurrentIndex);
        return idx;
    }

    [RelayCommand]
    private void ToggleShuffle() => Shuffle = !Shuffle;

    [RelayCommand]
    private void CycleRepeat() =>
        Repeat = Repeat switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };

    [RelayCommand]
    private void PlayTrack(Track track)
    {
        var idx = Queue.IndexOf(track);
        if (idx >= 0) CurrentIndex = idx;
        PlayRequested?.Invoke(track);
        RefreshNavigationState();
    }

    [RelayCommand]
    private void RemoveTrack(Track track)
    {
        var idx = Queue.IndexOf(track);
        Queue.Remove(track);
        if (idx <= CurrentIndex && CurrentIndex > 0) CurrentIndex--;
        RefreshNavigationState();
    }

    [RelayCommand]
    private void ClearQueue()
    {
        Queue.Clear();
        CurrentIndex = -1;
        RefreshNavigationState();
    }

    private void RefreshNavigationState()
    {
        OnPropertyChanged(nameof(CurrentTrack));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(HasPrevious));
    }
}
