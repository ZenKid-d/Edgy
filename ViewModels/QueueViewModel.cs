using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;

namespace Edgy.ViewModels;

public partial class QueueViewModel : ObservableObject
{
    [ObservableProperty] private int _currentIndex = -1;

    public ObservableCollection<Track> Queue { get; } = [];

    public event Action<Track>? PlayRequested;

    public Track? CurrentTrack => CurrentIndex >= 0 && CurrentIndex < Queue.Count
        ? Queue[CurrentIndex] : null;

    public bool HasNext => CurrentIndex < Queue.Count - 1;
    public bool HasPrevious => CurrentIndex > 0;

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
        if (!HasNext) return null;
        CurrentIndex++;
        RefreshNavigationState();
        return CurrentTrack;
    }

    public Track? MovePrevious()
    {
        if (!HasPrevious) return null;
        CurrentIndex--;
        RefreshNavigationState();
        return CurrentTrack;
    }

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
