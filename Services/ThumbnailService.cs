using System.Net.Http;
using System.Windows.Media.Imaging;

namespace Edgy.Services;

public class ThumbnailService
{
    private readonly HttpClient _http = new();
    private readonly Dictionary<string, BitmapImage> _cache = [];

    public async Task<BitmapImage> GetAsync(string url)
    {
        if (string.IsNullOrEmpty(url)) return Placeholder();
        if (_cache.TryGetValue(url, out var cached)) return cached;

        try
        {
            var bytes = await _http.GetByteArrayAsync(url);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.StreamSource = new System.IO.MemoryStream(bytes);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();
            _cache[url] = bmp;
            return bmp;
        }
        catch
        {
            return Placeholder();
        }
    }

    private static BitmapImage Placeholder()
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        // 1x1 dark grey pixel as fallback
        bmp.UriSource = null;
        bmp.EndInit();
        return bmp;
    }
}
