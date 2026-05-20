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
    // Pseudo-waveform (bar heights 0..1) for the fullscreen seek bar,
    // generated deterministically per track so it's stable across seeks.
    [ObservableProperty] private double[] _waveform = GenerateWaveform(null);

    partial void OnCurrentTrackChanged(Track? value) => Waveform = GenerateWaveform(value);

    private static double[] GenerateWaveform(Track? track)
    {
        const int bars = 90;
        var result = new double[bars];
        var seed = track?.Id is { Length: > 0 } id ? id.GetHashCode() : 12345;
        var rnd = new Random(seed);
        double level = 0.5;
        for (var i = 0; i < bars; i++)
        {
            // Smooth random walk + a gentle arch so it reads like a real track.
            level += (rnd.NextDouble() - 0.5) * 0.5;
            level = Math.Clamp(level, 0.12, 1.0);
            var arch = Math.Sin(Math.PI * i / bars) * 0.35 + 0.55;
            result[i] = Math.Clamp((level * 0.6 + arch * 0.6) * (0.75 + rnd.NextDouble() * 0.4), 0.1, 1.0);
        }
        return result;
    }
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _currentTimeText = "0:00";
    [ObservableProperty] private string _durationText = "0:00";
    [ObservableProperty] private double _volume = 0.7;
    [ObservableProperty] private bool _isBuffering;
    [ObservableProperty] private string _toastMessage = string.Empty;
    [ObservableProperty] private bool _toastVisible;

    // When a SoundCloud track is DRM-protected we can't stream it ourselves,
    // so we play it through the embedded official SoundCloud web player.
    [ObservableProperty] private bool _isWebPlayback;
    [ObservableProperty] private string _webPlaybackUrl = string.Empty;

    // Smoothed live audio level (0..1) for the audio-reactive background.
    [ObservableProperty] private double _audioLevel;
    [ObservableProperty] private bool _isAnalyzing;

    private readonly TrackAnalysisService _analyzer = new();
    private CancellationTokenSource? _analysisCts;
    private float[]? _analysis;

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
        _player.LevelChanged += OnLevelChanged;
    }

    // Classic onset detector: when a fast follower of the signal jumps above
    // a slow follower (the running average), that's a beat. Loud masters
    // saturate the raw peak, so we work with the *difference* between trackers
    // — that spikes on every kick / snare regardless of overall loudness.
    private double _avgFast, _avgSlow;

    private void OnLevelChanged(float peak)
    {
        double lvl = peak;
        _avgFast += (lvl - _avgFast) * 0.32;
        _avgSlow += (lvl - _avgSlow) * 0.012;

        var transient = Math.Max(0, _avgFast - _avgSlow);
        var reactive = Math.Clamp(transient * 6.5, 0, 1);

        Application.Current?.Dispatcher.BeginInvoke(() => AudioLevel = reactive);
    }

    // Returns the precomputed envelope level at the current playback position,
    // or -1 if no analysis is available (track not yet analysed / web playback).
    public double GetAnalysisLevel()
    {
        var env = _analysis;
        if (env == null || env.Length == 0) return -1;
        var pos = _player.CurrentPosition;
        var idx = (int)Math.Round(pos * _analyzer.FramesPerSecond);
        if (idx < 0) idx = 0;
        if (idx >= env.Length) idx = env.Length - 1;
        return env[idx];
    }

    private void StartAnalysis(string uri)
    {
        _analysisCts?.Cancel();
        var cts = new CancellationTokenSource();
        _analysisCts = cts;
        _analysis = null;
        IsAnalyzing = true;

        _ = Task.Run(async () =>
        {
            try
            {
                var env = await _analyzer.AnalyzeAsync(uri, cts.Token);
                if (!cts.IsCancellationRequested && env.Length > 0)
                    _analysis = env;
            }
            catch { /* offline analysis failed → live meter is still used */ }
            finally
            {
                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (!cts.IsCancellationRequested) IsAnalyzing = false;
                });
            }
        });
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
            // Leaving any previous web-player session.
            IsWebPlayback = false;
            WebPlaybackUrl = string.Empty;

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

            // Decode the stream in parallel to build an exact beat envelope
            // for the visualisation (independent of audio-output latency).
            StartAnalysis(streamUrl);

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
        catch (DrmProtectedException ex)
        {
            // Can't stream it ourselves — hand off to SoundCloud's official
            // embedded player, which legitimately handles the DRM.
            _player.Stop();
            _analysisCts?.Cancel();
            _analysis = null;
            IsAnalyzing = false;
            IsPlaying = false;
            IsBuffering = false;
            CurrentTrack = track;

            WebPlaybackUrl = string.IsNullOrEmpty(track.SourceUrl)
                ? $"https://soundcloud.com/tracks/{track.Id}"
                : track.SourceUrl;
            IsWebPlayback = true;

            ShowToast(ex.Message);
            try { await _db.RecordPlayAsync(track); } catch { }
            TrackChanged?.Invoke(track);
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
    private void CloseWebPlayback()
    {
        IsWebPlayback = false;
        WebPlaybackUrl = string.Empty;
    }

    // Raised so the host can drive the hidden SoundCloud web player.
    // Payloads: "playpause" | "seek:<0..1>" | "volume:<0..1>".
    public event Action<string>? WebControl;
    private double _webDurationSec;

    [RelayCommand]
    private async Task PlayPauseAsync()
    {
        if (IsWebPlayback)
        {
            WebControl?.Invoke("playpause");
            return;
        }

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
        if (!IsWebPlayback && _player.CurrentPosition > 3)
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
        if (IsWebPlayback)
        {
            WebControl?.Invoke($"seek:{progress.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            return;
        }
        if (_player.Duration <= 0) return;
        _player.Seek(progress * _player.Duration);
    }

    partial void OnVolumeChanged(double value)
    {
        _player.Volume = (float)value;
        if (IsWebPlayback)
            WebControl?.Invoke($"volume:{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    partial void OnProgressChanged(double value)
    {
        if (_updatingFromTimer) return;
        if (IsWebPlayback)
        {
            WebControl?.Invoke($"seek:{value.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            return;
        }
        if (_player.Duration <= 0) return;
        _player.Seek(value * _player.Duration);
    }

    // Called by the host when the hidden SoundCloud widget reports state.
    public void UpdateWebState(bool isPlaying, double positionSec, double durationSec)
    {
        if (durationSec > 0) _webDurationSec = durationSec;
        IsPlaying = isPlaying;
        IsBuffering = false;
        UpdateTimeDisplay(positionSec, _webDurationSec);
        if (_webDurationSec > 0)
        {
            _updatingFromTimer = true;
            Progress = Math.Clamp(positionSec / _webDurationSec, 0, 1);
            _updatingFromTimer = false;
        }
    }

    public void WebTrackEnded() => OnTrackEnded();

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
