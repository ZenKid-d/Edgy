using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public partial class PlayerViewModel : ObservableObject
{
    private readonly AudioPlayerService _player;
    private readonly YtDlpService _ytDlp;
    private readonly DatabaseService _db;
    private bool _updatingFromTimer;

    private readonly SemaphoreSlim _playLock = new(1, 1);
    private CancellationTokenSource? _playCts;

    [ObservableProperty] private Track? _currentTrack;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _currentTimeText = "0:00";
    [ObservableProperty] private string _durationText = "0:00";
    [ObservableProperty] private double _volume = 0.7;
    [ObservableProperty] private bool _isBuffering;
    [ObservableProperty] private string _toastMessage = string.Empty;
    [ObservableProperty] private bool _toastVisible;

    public event Action<Track>? TrackChanged;
    public event Func<Track?>? NextRequested;
    public event Func<Track?>? PreviousRequested;

    public PlayerViewModel(AudioPlayerService player, YtDlpService ytDlp, DatabaseService db)
    {
        _player = player;
        _ytDlp = ytDlp;
        _db = db;

        _player.PositionChanged += OnPositionChanged;
        _player.StateChanged += OnStateChanged;
        _player.TrackEnded += OnTrackEnded;
    }

    public async Task PlayTrackAsync(Track track)
    {
        // Cancel any in-flight playback request so only the latest selection wins.
        _playCts?.Cancel();
        var cts = new CancellationTokenSource();
        _playCts = cts;
        var token = cts.Token;

        await _playLock.WaitAsync();
        try
        {
            if (token.IsCancellationRequested) return;

            IsBuffering = true;
            IsPlaying = false;
            _player.Stop();

            string streamUrl;
            if (!string.IsNullOrEmpty(track.StreamUrl))
            {
                streamUrl = track.StreamUrl;
            }
            else
            {
                streamUrl = await _ytDlp.ResolvePlaybackAsync(track, token);
                if (string.IsNullOrEmpty(streamUrl))
                    throw new Exception("Could not resolve playback source.");
                track.StreamUrl = streamUrl;
            }

            if (token.IsCancellationRequested) return;

            CurrentTrack = track;
            await _player.PlayAsync(streamUrl);

            // A newer request arrived while we were starting — stop this one so they don't overlap.
            if (token.IsCancellationRequested)
            {
                _player.Stop();
                return;
            }

            _player.Volume = (float)Volume;

            await _db.RecordPlayAsync(track);
            TrackChanged?.Invoke(track);

            UpdateTimeDisplay(_player.CurrentPosition, _player.Duration);
        }
        catch (OperationCanceledException)
        {
            IsBuffering = false;
        }
        catch (Exception ex)
        {
            ShowToast($"Playback failed: {ex.Message}");
            IsBuffering = false;
        }
        finally
        {
            _playLock.Release();
        }
    }

    [RelayCommand]
    private async Task PlayPauseAsync()
    {
        if (CurrentTrack == null) return;

        if (_player.State == PlayerState.Playing)
            _player.Pause();
        else if (_player.State == PlayerState.Paused)
            _player.Resume();
    }

    [RelayCommand]
    private async Task NextAsync()
    {
        var next = NextRequested?.Invoke();
        if (next != null) await PlayTrackAsync(next);
    }

    [RelayCommand]
    private async Task PreviousAsync()
    {
        if (_player.CurrentPosition > 3)
        {
            _player.Seek(0);
            return;
        }
        var prev = PreviousRequested?.Invoke();
        if (prev != null) await PlayTrackAsync(prev);
    }

    [RelayCommand]
    private void Seek(double progress)
    {
        if (_player.Duration <= 0) return;
        _player.Seek(progress * _player.Duration);
    }

    partial void OnVolumeChanged(double value)
    {
        _player.Volume = (float)value;
    }

    partial void OnProgressChanged(double value)
    {
        if (_updatingFromTimer || _player.Duration <= 0) return;
        _player.Seek(value * _player.Duration);
    }

    private void OnPositionChanged(double pos)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            UpdateTimeDisplay(pos, _player.Duration);
            if (_player.Duration > 0)
            {
                _updatingFromTimer = true;
                Progress = pos / _player.Duration;
                _updatingFromTimer = false;
            }
            IsBuffering = false;
        });
    }

    private void OnStateChanged(PlayerState state)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            IsPlaying = state == PlayerState.Playing;
            if (state != PlayerState.Stopped) IsBuffering = false;
        });
    }

    private void OnTrackEnded()
    {
        Application.Current?.Dispatcher.Invoke(async () =>
        {
            var next = NextRequested?.Invoke();
            if (next != null) await PlayTrackAsync(next);
        });
    }

    private void UpdateTimeDisplay(double pos, double dur)
    {
        CurrentTimeText = FormatTime(pos);
        DurationText = FormatTime(dur);
    }

    private static string FormatTime(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(0, seconds))
            .ToString(seconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss");

    private async void ShowToast(string message)
    {
        ToastMessage = message;
        ToastVisible = true;
        await Task.Delay(3000);
        ToastVisible = false;
    }
}
