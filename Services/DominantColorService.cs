using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Edgy.Services;

public class DominantColorService
{
    private const int SampleSize = 12;

    public Color GetDominantColor(BitmapImage? image)
    {
        if (image == null) return Color.FromRgb(30, 30, 30);

        try
        {
            var scaled = new TransformedBitmap(image, new ScaleTransform(
                (double)SampleSize / image.PixelWidth,
                (double)SampleSize / image.PixelHeight));

            var pixels = new byte[SampleSize * SampleSize * 4];
            scaled.CopyPixels(pixels, SampleSize * 4, 0);

            // Pick the pixel with highest saturation, skipping very dark ones
            Color best = Color.FromRgb(60, 60, 80);
            double bestSat = -1;

            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
                double brightness = (r + g + b) / 765.0;
                if (brightness < 0.08) continue; // skip near-black

                double max = Math.Max(r, Math.Max(g, b)) / 255.0;
                double min = Math.Min(r, Math.Min(g, b)) / 255.0;
                double sat = max < 0.001 ? 0 : (max - min) / max;

                // prefer bright-enough + saturated colors
                double score = sat * 0.7 + brightness * 0.3;
                if (score > bestSat)
                {
                    bestSat = score;
                    best = Color.FromRgb(r, g, b);
                }
            }

            return Boost(best);
        }
        catch
        {
            return Color.FromRgb(30, 30, 30);
        }
    }

    // Lift saturation and clamp brightness so the gradient isn't washed out
    private static Color Boost(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double lum = (max + min) / 2.0;

        if (max - min < 0.001) return Color.FromRgb(60, 60, 80);

        double sat = (max - min) / (lum < 0.5 ? max + min : 2.0 - max - min);
        double hue = 0;
        if (max == r) hue = (g - b) / (max - min);
        else if (max == g) hue = 2 + (b - r) / (max - min);
        else hue = 4 + (r - g) / (max - min);
        hue = ((hue * 60) + 360) % 360;

        // boost saturation, cap luminance for nice dark-app gradient
        sat = Math.Min(1.0, sat * 1.4);
        lum = Math.Clamp(lum, 0.25, 0.55);

        return HslToRgb(hue, sat, lum);
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        double m = l - c / 2;
        double r, g, b;

        if (h < 60)       { r = c; g = x; b = 0; }
        else if (h < 120) { r = x; g = c; b = 0; }
        else if (h < 180) { r = 0; g = c; b = x; }
        else if (h < 240) { r = 0; g = x; b = c; }
        else if (h < 300) { r = x; g = 0; b = c; }
        else              { r = c; g = 0; b = x; }

        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
