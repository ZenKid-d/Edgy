using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Edgy.Models;
using Edgy.ViewModels;

namespace Edgy;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PreviewKeyDown += MainWindow_PreviewKeyDown;
        _ = InitWebPlayerAsync();
    }

    private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm is { IsFullscreen: true })
        {
            _vm.IsFullscreen = false;
            e.Handled = true;
        }
    }

    private void Wave_Mouse(object sender, MouseEventArgs e)
    {
        if (_vm?.PlayerVM == null || e.LeftButton != MouseButtonState.Pressed) return;
        var w = WaveArea.ActualWidth;
        if (w <= 0) return;
        var frac = Math.Clamp(e.GetPosition(WaveArea).X / w, 0, 1);
        _vm.PlayerVM.Progress = frac;
    }

    private SolidColorBrush? _dotBrush;
    private System.Windows.Threading.DispatcherTimer? _fsTimer;
    private double _pulseCur;
    private double _webPhase;

    private void ApplyFullscreenBg()
    {
        if (_vm == null) return;

        // Tear down any previous composition.
        _fsTimer?.Stop();
        _fsTimer = null;
        _dotBrush = null;
        FsAnimBg.Child = null;

        if (!_vm.IsFullscreen || _vm.FullscreenBackground != "Animated")
            return;

        // Pitch-black backdrop; the dot grid sits on top of it.
        FsAnimBg.Background = new SolidColorBrush(Hex("#050507"));

        // Tiled dot grid: one small ellipse repeated every PITCH px in both
        // axes via a DrawingBrush. Each dot's colour is a single shared
        // SolidColorBrush we recolour each tick (black → white on the beat).
        const double pitch = 26;
        const double radius = 1.8;
        _dotBrush = new SolidColorBrush(Colors.Black);

        var dot = new GeometryDrawing(
            _dotBrush, null,
            new EllipseGeometry(new System.Windows.Point(pitch / 2, pitch / 2), radius, radius));

        var tile = new DrawingBrush(dot)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.None,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = new System.Windows.Rect(0, 0, pitch, pitch),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new System.Windows.Rect(0, 0, pitch, pitch)
        };

        FsAnimBg.Child = new System.Windows.Shapes.Rectangle { Fill = tile };

        _pulseCur = 0;
        _fsTimer = new System.Windows.Threading.DispatcherTimer
        { Interval = TimeSpan.FromMilliseconds(40) };
        _fsTimer.Tick += FsPulseTick;
        _fsTimer.Start();

        // Reflect the current play/pause state immediately.
        SetFsPaused(!_vm.PlayerVM.IsPlaying);
    }

    private void SetFsPaused(bool paused)
    {
        if (paused)
        {
            _fsTimer?.Stop();
            _pulseCur = 0;
            if (_dotBrush != null) _dotBrush.Color = Colors.Black;
        }
        else _fsTimer?.Start();
    }

    private void FsPulseTick(object? sender, EventArgs e)
    {
        if (_vm == null || _dotBrush == null) return;
        var pvm = _vm.PlayerVM;

        double level;
        if (pvm.IsWebPlayback)
        {
            // No audio samples from the web player → synthesise a ~2 Hz beat.
            if (pvm.IsPlaying)
            {
                _webPhase += 0.10;
                var beat = Math.Pow(Math.Max(0, Math.Sin(_webPhase)), 8); // sharp pulse
                level = 0.15 + beat * 0.85;
            }
            else level = 0;
        }
        else
        {
            // Prefer the precomputed envelope (exact beats, no output-latency
            // jitter); fall back to the live meter until analysis is ready.
            var precomp = pvm.GetAnalysisLevel();
            level = precomp >= 0 ? precomp : pvm.AudioLevel;
        }

        // Snap-to-peak on the beat, smooth decay between → flashes, not flicker.
        var k = level > _pulseCur ? 0.85 : 0.07;
        _pulseCur += (level - _pulseCur) * k;

        var b = (byte)Math.Round(Math.Clamp(_pulseCur, 0, 1) * 255);
        _dotBrush.Color = Color.FromRgb(b, b, b);
    }

    private bool _webReady;
    private static readonly string _webDir =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Edgy", "web");

    private async Task InitWebPlayerAsync()
    {
        try
        {
            // Allow the SoundCloud widget to start playing without a click.
            var env = await CoreWebView2Environment.CreateAsync(null, null,
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            await WebPlayer.EnsureCoreWebView2Async(env);
            WebPlayer.CoreWebView2.Settings.AreDevToolsEnabled = false;
            WebPlayer.CoreWebView2.Settings.IsStatusBarEnabled = false;
            WebPlayer.CoreWebView2.WebMessageReceived += OnWebMessage;

            // Serve the host page from a real https:// origin (a virtual host
            // mapped to a temp folder). SoundCloud's widget + autoplay refuse
            // to work from the null origin that NavigateToString produces.
            System.IO.Directory.CreateDirectory(_webDir);
            WebPlayer.CoreWebView2.SetVirtualHostNameToFolderMapping(
                "edgy.player", _webDir,
                CoreWebView2HostResourceAccessKind.Allow);

            _webReady = true;
            ApplyWebPlayback();
        }
        catch
        {
            // WebView2 runtime missing — DRM tracks just won't play here.
        }
    }

    // Host page: embeds SoundCloud's official widget and bridges its API to
    // the native player bar via window.chrome.webview.postMessage.
    private static string BuildWebPlayerHtml(string trackPageUrl, double volume)
    {
        var widget = "https://w.soundcloud.com/player/?url=" +
                     Uri.EscapeDataString(trackPageUrl) +
                     "&auto_play=true&visual=false&hide_related=true&show_comments=false";
        var vol = ((int)Math.Round(Math.Clamp(volume, 0, 1) * 100))
                  .ToString(System.Globalization.CultureInfo.InvariantCulture);
        return $@"<!DOCTYPE html><html><head><meta charset='utf-8'>
<style>html,body,iframe{{margin:0;border:0;width:100%;height:100%;background:#000}}</style></head>
<body>
<iframe id='w' allow='autoplay; encrypted-media' src='{widget}'></iframe>
<script src='https://w.soundcloud.com/player/api.js'></script>
<script>
var dur=0, w=SC.Widget(document.getElementById('w'));
function post(o){{ try{{ window.chrome.webview.postMessage(JSON.stringify(o)); }}catch(e){{}} }}
w.bind(SC.Widget.Events.READY, function(){{
  w.setVolume({vol});
  w.getDuration(function(d){{ dur=d/1000; }});
  w.play();
  // Re-trigger if the first autoplay attempt didn't take.
  setTimeout(function(){{ w.isPaused(function(p){{ if(p) w.play(); }}); }}, 1200);
}});
w.bind(SC.Widget.Events.PLAY,  function(){{ w.getDuration(function(d){{dur=d/1000;}}); post({{t:'s',p:true}}); }});
w.bind(SC.Widget.Events.PAUSE, function(){{ post({{t:'s',p:false}}); }});
w.bind(SC.Widget.Events.FINISH,function(){{ post({{t:'f'}}); }});
w.bind(SC.Widget.Events.PLAY_PROGRESS, function(e){{ post({{t:'p',pos:e.currentPosition/1000,dur:dur}}); }});
function jsToggle(){{ w.isPaused(function(p){{ p?w.play():w.pause(); }}); }}
function jsSeek(f){{ if(dur>0) w.seekTo(f*dur*1000); }}
function jsVol(v){{ w.setVolume(v*100); }}
</script></body></html>";
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_vm == null) return;
        string json;
        try { json = e.TryGetWebMessageAsString(); } catch { return; }
        try
        {
            var o = Newtonsoft.Json.Linq.JObject.Parse(json);
            switch (o["t"]?.ToString())
            {
                case "s": // play/pause state changed
                    _vm.PlayerVM.UpdateWebState(
                        o["p"]?.ToObject<bool>() ?? false,
                        _lastWebPos, _lastWebDur);
                    break;
                case "p": // progress tick
                    _lastWebPos = o["pos"]?.ToObject<double>() ?? 0;
                    _lastWebDur = o["dur"]?.ToObject<double>() ?? _lastWebDur;
                    _vm.PlayerVM.UpdateWebState(true, _lastWebPos, _lastWebDur);
                    break;
                case "f": // finished → advance the queue
                    _vm.PlayerVM.WebTrackEnded();
                    break;
            }
        }
        catch { }
    }

    private double _lastWebPos, _lastWebDur;

    private void OnPlayerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlayerViewModel.IsWebPlayback)
                            or nameof(PlayerViewModel.WebPlaybackUrl))
            ApplyWebPlayback();
        else if (e.PropertyName == nameof(PlayerViewModel.IsPlaying) && _vm != null && _dotBrush != null)
            SetFsPaused(!_vm.PlayerVM.IsPlaying);
    }

    private async void OnWebControl(string cmd)
    {
        if (!_webReady) return;
        try
        {
            if (cmd == "playpause")
                await WebPlayer.CoreWebView2.ExecuteScriptAsync("jsToggle()");
            else if (cmd.StartsWith("seek:"))
                await WebPlayer.CoreWebView2.ExecuteScriptAsync($"jsSeek({cmd[5..]})");
            else if (cmd.StartsWith("volume:"))
                await WebPlayer.CoreWebView2.ExecuteScriptAsync($"jsVol({cmd[7..]})");
        }
        catch { }
    }

    private void ApplyWebPlayback()
    {
        if (!_webReady || _vm == null) return;
        var pvm = _vm.PlayerVM;

        if (pvm.IsWebPlayback && !string.IsNullOrEmpty(pvm.WebPlaybackUrl))
        {
            _lastWebPos = 0;
            _lastWebDur = 0;
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(_webDir, "player.html"),
                    BuildWebPlayerHtml(pvm.WebPlaybackUrl, pvm.Volume));
                // Cache-bust so each track reloads the host page fresh.
                WebPlayer.CoreWebView2.Navigate(
                    $"https://edgy.player/player.html?t={Environment.TickCount}");
            }
            catch { }
        }
        else
        {
            // Stop the embedded audio when leaving web playback.
            try { WebPlayer.CoreWebView2.Navigate("about:blank"); }
            catch { }
        }
    }

    private MainViewModel? _vm;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not MainViewModel vm) return;
        _vm = vm;
        vm.PlayerVM.PropertyChanged += OnPlayerPropertyChanged;
        vm.PlayerVM.WebControl += OnWebControl;
        ApplyWebPlayback();
        vm.PropertyChanged += (_, args) =>
        {
            switch (args.PropertyName)
            {
                case nameof(MainViewModel.DominantColor):
                    AnimateBackground(vm.DominantColor);
                    break;
                case nameof(MainViewModel.BackgroundTheme):
                    ApplyBackgroundTheme(vm.BackgroundTheme);
                    break;
                case nameof(MainViewModel.GlassStrength):
                    ApplyGlassStrength(vm.GlassStrength);
                    break;
                case nameof(MainViewModel.UiRadius):
                    ApplyUiRadius(vm.UiRadius);
                    break;
                case nameof(MainViewModel.DynamicBackgroundEnabled):
                case nameof(MainViewModel.DynamicIntensity):
                    AnimateBackground(vm.DominantColor);
                    break;
                case nameof(MainViewModel.IsFullscreen):
                case nameof(MainViewModel.FullscreenBackground):
                    ApplyFullscreenBg();
                    break;
            }
        };

        // Apply current values immediately (defaults until InitializeAsync loads saved ones).
        ApplyBackgroundTheme(vm.BackgroundTheme);
        ApplyGlassStrength(vm.GlassStrength);
        ApplyUiRadius(vm.UiRadius);
    }

    private static readonly Dictionary<string, (Color a, Color b)> BackgroundThemes = new()
    {
        ["Midnight"]   = (Hex("#0B0D14"), Hex("#141826")),
        ["Pure Black"] = (Hex("#000000"), Hex("#0A0A0A")),
        ["Charcoal"]   = (Hex("#121212"), Hex("#1F1F1F")),
        ["Deep Blue"]  = (Hex("#07101F"), Hex("#0E2038")),
        ["Plum"]       = (Hex("#160B1C"), Hex("#251031")),
        ["Forest"]     = (Hex("#07140E"), Hex("#0E2418")),
    };

    private static Color Hex(string h) => (Color)ColorConverter.ConvertFromString(h)!;

    private void ApplyBackgroundTheme(string name)
    {
        if (!BackgroundThemes.TryGetValue(name, out var t)) return;
        RootBorder.Background = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(t.a, 0.0),
                new(t.b, 0.55),
                new(t.a, 1.0)
            },
            new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
    }

    private void ApplyGlassStrength(double s)
    {
        s = Math.Clamp(s, 0, 1);
        byte A(double lo, double hi) => (byte)Math.Round(lo + (hi - lo) * s);

        Application.Current.Resources["GlassBrush"] = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromArgb(A(8, 72), 255, 255, 255), 0.0),
                new(Color.FromArgb(A(3, 40), 255, 255, 255), 1.0)
            },
            new System.Windows.Point(0, 0), new System.Windows.Point(0, 1));
        Application.Current.Resources["GlassBorderBrush"] =
            new SolidColorBrush(Color.FromArgb(A(14, 84), 255, 255, 255));
        Application.Current.Resources["GlassHoverBrush"] =
            new SolidColorBrush(Color.FromArgb(A(18, 98), 255, 255, 255));
    }

    private void ApplyUiRadius(double r)
    {
        r = Math.Clamp(r, 0, 32);
        Application.Current.Resources["UiRadius"] = new CornerRadius(r);
    }

    private Color _currentBgColor = Colors.Transparent;

    private void AnimateBackground(Color targetColor)
    {
        if (_vm is { DynamicBackgroundEnabled: false })
        {
            DynamicBgBorder.Background = Brushes.Transparent;
            _currentBgColor = Colors.Transparent;
            return;
        }

        var intensity = Math.Clamp(_vm?.DynamicIntensity ?? 0.55, 0, 1);
        var innerA = (byte)(40 + intensity * 200);
        var midA   = (byte)(innerA * 0.4);

        var inner = Color.FromArgb(innerA, targetColor.R, targetColor.G, targetColor.B);
        var mid   = Color.FromArgb(midA,   targetColor.R, targetColor.G, targetColor.B);

        var brush = new RadialGradientBrush
        {
            GradientOrigin = new System.Windows.Point(0.5, 0),
            Center         = new System.Windows.Point(0.5, 0),
            RadiusX = 1.2, RadiusY = 1.0
        };
        brush.GradientStops.Add(new GradientStop(_currentBgColor,                    0.0));
        brush.GradientStops.Add(new GradientStop(
            Color.FromArgb(20, _currentBgColor.R, _currentBgColor.G, _currentBgColor.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1.0));

        DynamicBgBorder.Background = brush;

        var duration = new Duration(TimeSpan.FromMilliseconds(800));
        var easing   = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var sb = new System.Windows.Media.Animation.Storyboard();

        var a1 = new ColorAnimation(inner, duration) { EasingFunction = easing };
        System.Windows.Media.Animation.Storyboard.SetTarget(a1, DynamicBgBorder);
        System.Windows.Media.Animation.Storyboard.SetTargetProperty(a1,
            new PropertyPath("Background.GradientStops[0].Color"));
        sb.Children.Add(a1);

        var a2 = new ColorAnimation(mid, duration) { EasingFunction = easing };
        System.Windows.Media.Animation.Storyboard.SetTarget(a2, DynamicBgBorder);
        System.Windows.Media.Animation.Storyboard.SetTargetProperty(a2,
            new PropertyPath("Background.GradientStops[1].Color"));
        sb.Children.Add(a2);

        sb.Begin();
        _currentBgColor = targetColor;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        else
            DragMove();
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        SettingsPopup.IsOpen = !SettingsPopup.IsOpen;

    private async void AccentSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn &&
            btn.Tag is string color &&
            DataContext is MainViewModel vm)
        {
            await vm.SaveAccentColorCommand.ExecuteAsync(color);
            UpdateAccentResource(color);
        }
    }

    private async void ApplyCustomHex_Click(object sender, RoutedEventArgs e)
    {
        var hex = CustomHexBox.Text.Trim();
        if (!hex.StartsWith('#')) hex = '#' + hex;
        if (DataContext is MainViewModel vm)
        {
            try
            {
                ColorConverter.ConvertFromString(hex);
                await vm.SaveAccentColorCommand.ExecuteAsync(hex);
                UpdateAccentResource(hex);
            }
            catch { }
        }
    }

    private void SourceYouTube_Click(object sender, RoutedEventArgs e)
    {
        if (_vm != null) _vm.SearchVM.Source = MusicSource.YouTube;
    }

    private void SourceSoundCloud_Click(object sender, RoutedEventArgs e)
    {
        if (_vm != null) _vm.SearchVM.Source = MusicSource.SoundCloud;
    }

    private void SearchResults_ScrollChanged(object sender, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (_vm == null) return;
        // Near the bottom (within ~240px) and there's room to scroll → page in more.
        if (e.VerticalChange <= 0 && e.ExtentHeightChange == 0) return;
        if (SearchScroll.ScrollableHeight <= 0) return;
        if (SearchScroll.VerticalOffset >= SearchScroll.ScrollableHeight - 240)
        {
            if (_vm.SearchVM.LoadMoreCommand.CanExecute(null))
                _vm.SearchVM.LoadMoreCommand.Execute(null);
        }
    }

    private void BackgroundTheme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button { Tag: string name } && _vm != null)
            _vm.BackgroundTheme = name;
    }

    private void UpdateAccentResource(string colorHex)
    {
        try
        {
            var color = (Color)(ColorConverter.ConvertFromString(colorHex) ?? Colors.White);
            if (Application.Current.Resources["AccentBrush"] is SolidColorBrush brush)
                brush.Color = color;
            else
                Application.Current.Resources["AccentBrush"] = new SolidColorBrush(color);
        }
        catch { }
    }
}