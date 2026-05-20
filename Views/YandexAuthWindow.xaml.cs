using System.IO;
using System.Web;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Edgy.Views;

public partial class YandexAuthWindow : Window
{
    // Well-known Yandex Music OAuth client_id (the one used by the official
    // Yandex Music apps + every third-party client). Token comes back in the
    // URL fragment, no client secret required.
    private const string OAuthUrl =
        "https://oauth.yandex.ru/authorize?response_type=token" +
        "&client_id=23cabbbdc6cd418abb4b39c32c41195d";

    public string? Token { get; private set; }

    public YandexAuthWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await InitAsync();
    }

    private async Task InitAsync()
    {
        try
        {
            // Separate user-data folder so cookies never collide with the
            // hidden SoundCloud WebView2 in the main window.
            var dir = Path.Combine(Path.GetTempPath(), "Edgy", "webview2-yandex");
            Directory.CreateDirectory(dir);
            var env = await CoreWebView2Environment.CreateAsync(null, dir);
            await Web.EnsureCoreWebView2Async(env);

            Web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            Web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            Web.CoreWebView2.NavigationStarting += OnNavigationStarting;
            Web.CoreWebView2.NavigationCompleted += OnNavigationCompleted;
            Web.CoreWebView2.Navigate(OAuthUrl);
        }
        catch (Exception ex)
        {
            StatusText.Text = "WebView2 unavailable: " + ex.Message;
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // Yandex sends us back with the token in the URL fragment, e.g.
        // https://music.yandex.ru/#access_token=AQAAAA...&token_type=bearer&expires_in=...
        var uri = e.Uri ?? string.Empty;
        var hashIdx = uri.IndexOf('#');
        if (hashIdx < 0) return;

        var fragment = uri[(hashIdx + 1)..];
        var qs = HttpUtility.ParseQueryString(fragment);
        var token = qs["access_token"];
        if (!string.IsNullOrEmpty(token))
        {
            Token = token;
            e.Cancel = true; // stop the navigation, we already have what we need
            DialogResult = true;
            Close();
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            StatusText.Text = "Couldn't reach Yandex: " + e.WebErrorStatus;
        }
    }

    private void DifferentAccount_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Web.CoreWebView2.CookieManager.DeleteAllCookies();
            Web.CoreWebView2.Navigate(OAuthUrl);
            StatusText.Text = string.Empty;
        }
        catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
