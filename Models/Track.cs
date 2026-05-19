namespace Edgy.Models;

public class Track
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string ThumbnailUrl { get; set; } = string.Empty;
    public string StreamUrl { get; set; } = string.Empty;
    public int DurationSeconds { get; set; }

    public MusicSource Source { get; set; } = MusicSource.YouTube;
    public string SourceUrl { get; set; } = string.Empty;

    public string DurationText => DurationSeconds > 0
        ? TimeSpan.FromSeconds(DurationSeconds).ToString(DurationSeconds >= 3600 ? @"h\:mm\:ss" : @"m\:ss")
        : "--:--";
}
