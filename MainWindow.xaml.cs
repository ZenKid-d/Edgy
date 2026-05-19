using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Edgy.Models;
using Edgy.ViewModels;

namespace Edgy;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private MainViewModel? _vm;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not MainViewModel vm) return;
        _vm = vm;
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