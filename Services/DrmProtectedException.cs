namespace Edgy.Services;

// Thrown when a SoundCloud track can't be streamed by yt-dlp because it is
// DRM-protected (only the official SoundCloud player can decrypt it). The
// app falls back to playing it via the embedded official SoundCloud player.
public class DrmProtectedException : Exception
{
    public DrmProtectedException(string message) : base(message) { }
}
