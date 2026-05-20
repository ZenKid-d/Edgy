using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public enum NavView { Search, Queue, History, Liked, Playlists }

public partial class MainViewModel : ObservableObject
{
    private readonly DatabaseService _db;
    private readonly ThumbnailService _thumbnails;
    private readonly DominantColorService _colorService;

    public SearchViewModel SearchVM { get; }
    public PlayerViewModel PlayerVM { get; }
    public QueueViewModel QueueVM { get; }
    public LibraryViewModel LibraryVM { get; }

    [ObservableProperty] private NavView _currentView = NavView.Search;
    [ObservableProperty] private bool _ytDlpMissing;
    [ObservableProperty] private Color _dominantColor = Color.FromRgb(30, 30, 30);
    [ObservableProperty] private string _accentColor = "#FFFFFF";

    [ObservableProperty] private string _backgroundTheme = "Midnight";
    [ObservableProperty] private bool _dynamicBackgroundEnabled = true;
    [ObservableProperty] private double _dynamicIntensity = 0.55;
    [ObservableProperty] private double _glassStrength = 0.5;
    [ObservableProperty] private double _uiRadius = 16;

    [ObservableProperty] private bool _isFullscreen;
    [ObservableProperty] private string _fullscreenBackground = "Animated";

    public string[] FullscreenBackgrounds { get; } = ["Animated", "BlurredCover"];

    public string[] BackgroundThemes { get; } =
        ["Midnight", "Pure Black", "Charcoal", "Deep Blue", "Plum", "Forest"];

    public ObservableCollection<Track> History { get; } = [];

    private readonly YtDlpService _ytDlp;

    public MainViewModel(
        SearchViewModel searchVM,
        PlayerViewModel playerVM,
        QueueViewModel queueVM,
        LibraryViewModel libraryVM,
        DatabaseService db,
        ThumbnailService thumbnails,
        DominantColorService colorService,
        YtDlpService ytDlp)
    {
        SearchVM = searchVM;
        PlayerVM = playerVM;
        QueueVM = queueVM;
        LibraryVM = libraryVM;
        _db = db;
        _thumbnails = thumbnails;
        _colorService = colorService;
        _ytDlp = ytDlp;

        SearchVM.TrackSelected += OnTrackSelected;
        LibraryVM.PlayRequested += OnTrackSelected;
        QueueVM.PlayRequested += async t => await PlayerVM.PlayTrackAsync(t);
        PlayerVM.NextRequested += QueueVM.MoveNext;
        PlayerVM.PreviousRequested += QueueVM.MovePrevious;
        PlayerVM.TrackChanged += OnTrackChanged;

        YtDlpMissing = !YtDlpService.IsAvailable();
    }

    public async Task InitializeAsync()
    {
        var settings = await _db.LoadSettingsAsync();
        AccentColor = settings.AccentColor;
        PlayerVM.Volume = settings.Volume;
        BackgroundTheme = settings.BackgroundTheme;
        DynamicBackgroundEnabled = settings.DynamicBackground;
        DynamicIntensity = settings.DynamicIntensity;
        GlassStrength = settings.GlassStrength;
        UiRadius = settings.UiRadius;
        FullscreenBackground = settings.FullscreenBackground;
        QueueVM.Shuffle = settings.Shuffle;
        if (Enum.TryParse<RepeatMode>(settings.Repeat, out var rep))
            QueueVM.Repeat = rep;
        if (Enum.TryParse<MusicSource>(settings.SearchSource, out var src))
            SearchVM.Source = src;
    }

    partial void OnBackgroundThemeChanged(string value) =>
        _ = _db.SaveSettingAsync("BackgroundTheme", value);

    partial void OnDynamicBackgroundEnabledChanged(bool value) =>
        _ = _db.SaveSettingAsync("DynamicBackground", value ? "1" : "0");

    partial void OnDynamicIntensityChanged(double value) =>
        _ = _db.SaveSettingAsync("DynamicIntensity", value.ToString("F3", CultureInfo.InvariantCulture));

    partial void OnGlassStrengthChanged(double value) =>
        _ = _db.SaveSettingAsync("GlassStrength", value.ToString("F3", CultureInfo.InvariantCulture));

    partial void OnUiRadiusChanged(double value) =>
        _ = _db.SaveSettingAsync("UiRadius", value.ToString("F1", CultureInfo.InvariantCulture));

    partial void OnFullscreenBackgroundChanged(string value) =>
        _ = _db.SaveSettingAsync("FullscreenBackground", value);

    [RelayCommand]
    private void ToggleFullscreen()
    {
        if (PlayerVM.CurrentTrack == null && !IsFullscreen) return;
        IsFullscreen = !IsFullscreen;
    }

    [RelayCommand]
    private void SetFullscreenBackground(string mode) => FullscreenBackground = mode;

    private void OnTrackSelected(Track track)
    {
        // Queue the whole list the track came from so Next/Previous work.
        System.Collections.Generic.IList<Track>? list =
            SearchVM.SearchResults.Contains(track) ? SearchVM.SearchResults :
            LibraryVM.Liked.Contains(track) ? LibraryVM.Liked :
            (LibraryVM.SelectedPlaylist?.Tracks.Contains(track) ?? false)
                ? LibraryVM.SelectedPlaylist!.Tracks :
            History.Contains(track) ? History :
            null;

        if (list is { Count: > 0 })
            QueueVM.SetQueue(list, track);
        else
            QueueVM.Enqueue(track, playNow: true);
    }

    private async void OnTrackChanged(Track track)
    {
        LibraryVM.SetCurrentTrack(track);
        var bmp = await _thumbnails.GetAsync(track.ThumbnailUrl);
        DominantColor = _colorService.GetDominantColor(bmp);
    }

    [RelayCommand]
    private void OpenYandexImport()
    {
        var yandex = new YandexMusicService();
        var matcher = new YandexImportMatcher(_ytDlp);
        var importVM = new YandexImportViewModel(yandex, matcher, LibraryVM);
        var dlg = new Edgy.Views.YandexImportDialog(importVM)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        dlg.ShowDialog();
    }

    [RelayCommand]
    private void Navigate(NavView view)
    {
        CurrentView = view;
        if (view == NavView.History) _ = LoadHistoryAsync();
    }

    [RelayCommand]
    private async Task SaveAccentColorAsync(string color)
    {
        AccentColor = color;
        await _db.SaveSettingAsync("AccentColor", color);
    }

    [RelayCommand]
    private async Task SaveVolumeAsync(double volume)
    {
        await _db.SaveSettingAsync("Volume", volume.ToString("F2"));
    }

    private async Task LoadHistoryAsync()
    {
        History.Clear();
        var tracks = await _db.GetHistoryAsync();
        foreach (var t in tracks) History.Add(t);
    }
}
