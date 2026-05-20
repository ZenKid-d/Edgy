using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Edgy.Services;

// Decodes the audio stream up front and produces a per-frame beat envelope
// (0..1) so the visualisation can read the *exact* level at the playhead,
// independent of audio-output latency / buffering.
public class TrackAnalysisService
{
    public int FramesPerSecond { get; } = 30;

    public async Task<float[]> AnalyzeAsync(string uri, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            using var reader = new MediaFoundationReader(uri);
            ISampleProvider sample = reader.ToSampleProvider();
            if (sample.WaveFormat.Channels == 2)
                sample = new StereoToMonoSampleProvider(sample);

            int sr = sample.WaveFormat.SampleRate;
            int frame = Math.Max(1, sr / FramesPerSecond);
            var buf = new float[frame];

            // First pass: per-frame peak (matches what MeteringSampleProvider
            // reports during playback, so the offline curve is comparable).
            var peaks = new List<float>(4096);
            int read;
            while ((read = sample.Read(buf, 0, frame)) > 0)
            {
                if (ct.IsCancellationRequested) break;
                float peak = 0f;
                for (int i = 0; i < read; i++)
                {
                    var v = Math.Abs(buf[i]);
                    if (v > peak) peak = v;
                }
                peaks.Add(peak);
            }
            if (ct.IsCancellationRequested) return Array.Empty<float>();

            // Second pass: classic onset detector — when the fast follower
            // of the signal jumps above the slow follower, that's a beat.
            var env = new float[peaks.Count];
            double fast = 0, slow = 0;
            for (int i = 0; i < peaks.Count; i++)
            {
                double v = peaks[i];
                fast += (v - fast) * 0.32;
                slow += (v - slow) * 0.012;
                var t = Math.Max(0, fast - slow) * 6.5;
                env[i] = (float)Math.Clamp(t, 0, 1);
            }
            return env;
        }, ct);
    }
}
