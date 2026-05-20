using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Edgy.Services;

public enum PlayerState { Stopped, Playing, Paused }

public class AudioPlayerService : IDisposable
{
    private WaveOutEvent? _waveOut;
    private MediaFoundationReader? _reader;
    private System.Timers.Timer? _positionTimer;
    private bool _disposed;
    private volatile bool _intentionalStop;

    public event Action<double>? PositionChanged;
    public event Action<PlayerState>? StateChanged;
    public event Action? TrackEnded;
    // Live audio peak level (0..1) for the audio-reactive visuals.
    public event Action<float>? LevelChanged;

    public PlayerState State { get; private set; } = PlayerState.Stopped;
    public double Duration => _reader?.TotalTime.TotalSeconds ?? 0;
    public double CurrentPosition => _reader?.CurrentTime.TotalSeconds ?? 0;

    private float _volume = 0.7f;
    public float Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0f, 1f);
            if (_waveOut != null) _waveOut.Volume = _volume;
        }
    }

    public async Task PlayAsync(string url)
    {
        await Task.Run(() =>
        {
            _intentionalStop = true;
            StopInternal();
            _intentionalStop = false;

            _reader = new MediaFoundationReader(url);

            // Tap the stream for live peak metering (drives the fullscreen
            // audio-reactive background) while passing audio through unchanged.
            var sample = _reader.ToSampleProvider();
            var notify = Math.Max(256, sample.WaveFormat.SampleRate / 30);
            var meter = new MeteringSampleProvider(sample, notify);
            meter.StreamVolume += (_, e) =>
            {
                float lvl = 0f;
                foreach (var v in e.MaxSampleValues) lvl = Math.Max(lvl, v);
                LevelChanged?.Invoke(lvl);
            };

            _waveOut = new WaveOutEvent();
            _waveOut.Volume = _volume;
            _waveOut.Init(meter);
            _waveOut.PlaybackStopped += OnPlaybackStopped;
            _waveOut.Play();
        });

        SetState(PlayerState.Playing);
        StartTimer();
    }

    public void Pause()
    {
        if (State != PlayerState.Playing) return;
        _intentionalStop = true;
        _waveOut?.Pause();
        _intentionalStop = false;
        SetState(PlayerState.Paused);
        StopTimer();
    }

    public void Resume()
    {
        if (State != PlayerState.Paused) return;
        _waveOut?.Play();
        SetState(PlayerState.Playing);
        StartTimer();
    }

    public void Stop()
    {
        _intentionalStop = true;
        StopInternal();
        _intentionalStop = false;
        SetState(PlayerState.Stopped);
    }

    public void Seek(double seconds)
    {
        if (_reader == null) return;
        _reader.CurrentTime = TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Duration));
        PositionChanged?.Invoke(CurrentPosition);
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_intentionalStop) return;
        if (State == PlayerState.Playing)
        {
            SetState(PlayerState.Stopped);
            StopTimer();
            TrackEnded?.Invoke();
        }
    }

    private void StopInternal()
    {
        StopTimer();
        _waveOut?.Stop();
        _waveOut?.Dispose();
        _waveOut = null;
        _reader?.Dispose();
        _reader = null;
        LevelChanged?.Invoke(0f);
    }

    private void StartTimer()
    {
        _positionTimer = new System.Timers.Timer(500);
        _positionTimer.Elapsed += (_, _) => PositionChanged?.Invoke(CurrentPosition);
        _positionTimer.Start();
    }

    private void StopTimer()
    {
        _positionTimer?.Stop();
        _positionTimer?.Dispose();
        _positionTimer = null;
    }

    private void SetState(PlayerState state)
    {
        State = state;
        StateChanged?.Invoke(state);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopInternal();
    }
}
