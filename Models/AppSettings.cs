namespace Edgy.Models;

public class AppSettings
{
    public string AccentColor { get; set; } = "#FFFFFF";
    public float Volume { get; set; } = 0.7f;

    public string BackgroundTheme { get; set; } = "Midnight";
    public bool DynamicBackground { get; set; } = true;
    public double DynamicIntensity { get; set; } = 0.55;
    public double GlassStrength { get; set; } = 0.5;
    public double UiRadius { get; set; } = 16;

    public string SearchSource { get; set; } = "YouTube";
}
