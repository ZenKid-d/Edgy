using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public partial class YandexImportViewModel : ObservableObject
{
    private readonly YandexMusicService _yandex;
    private readonly YandexImportMatcher _matcher;
    private readonly LibraryViewModel _library;

    private CancellationTokenSource? _cts;
    private string? _uid;

    // Caches per kind so we don't re-download a playlist if the user
    // toggles checkboxes.
    private readonly Dictionary<long, YaPlaylistFull> _playlistCache = new();
    // Resolved liked tracks (only fetched once per session).
    private List<YaTrack>? _likedTracks;

    [ObservableProperty] private bool _isAuthenticated;
    [ObservableProperty] private bool _isLoadingCatalog;
    [ObservableProperty] private bool _isImporting;
    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private string _status = string.Empty;
    [ObservableProperty] private int _progress;
    [ObservableProperty] private int _total;
    [ObservableProperty] private string _currentTrack = string.Empty;
    [ObservableProperty] private int _matchedCount;
    [ObservableProperty] private int _unmatchedCount;

    public ObservableCollection<YandexImportItem> Items { get; } = [];
    public ObservableCollection<string> UnmatchedLog { get; } = [];

    public event Action<string?>? RequestSignIn;     // raises a callback with token
    public event Action? RequestClose;

    public YandexImportViewModel(
        YandexMusicService yandex,
        YandexImportMatcher matcher,
        LibraryViewModel library)
    {
        _yandex = yandex;
        _matcher = matcher;
        _library = library;

        // Restore a persisted token (decrypted from library.dat).
        var saved = _library.YandexToken;
        if (!string.IsNullOrEmpty(saved))
        {
            _yandex.SetToken(saved);
            IsAuthenticated = true;
        }
    }

    [RelayCommand]
    private void SignIn()
    {
        RequestSignIn?.Invoke(null);
    }

    // Called by the view once the OAuth window closes successfully.
    public async Task OnTokenReceivedAsync(string token)
    {
        _yandex.SetToken(token);
        _library.YandexToken = token;
        IsAuthenticated = true;
        await LoadCatalogAsync();
    }

    [RelayCommand]
    private async Task LoadCatalogAsync()
    {
        if (!_yandex.HasToken) return;

        IsLoadingCatalog = true;
        Status = "Loading your Яндекс Музыка library…";
        Items.Clear();
        _playlistCache.Clear();
        _likedTracks = null;

        try
        {
            _uid = await _yandex.GetUidAsync();

            // Liked: lazy — fetch only the refs to know the count.
            var likedRefs = await _yandex.GetLikedTrackRefsAsync(_uid);
            Items.Add(new YandexImportItem
            {
                IsSelected = true,
                IsLikes = true,
                Name = "Liked tracks",
                Count = likedRefs.Count
            });

            var playlists = await _yandex.GetPlaylistsAsync(_uid);
            foreach (var p in playlists)
            {
                Items.Add(new YandexImportItem
                {
                    IsSelected = false,
                    IsLikes = false,
                    Kind = p.Kind,
                    Name = p.Title,
                    Count = p.TrackCount
                });
            }

            // Save liked refs so we don't fetch them twice if user proceeds.
            _likedRefsCache = likedRefs;

            Status = $"{likedRefs.Count} liked, {playlists.Count} playlists.";
        }
        catch (YandexAuthException)
        {
            _yandex.SetToken(null);
            _library.YandexToken = null;
            IsAuthenticated = false;
            Status = "Your Yandex session expired. Please sign in again.";
        }
        catch (Exception ex)
        {
            Status = "Couldn't load Yandex library: " + ex.Message;
        }
        finally
        {
            IsLoadingCatalog = false;
        }
    }

    private List<YaTrackRef>? _likedRefsCache;

    [RelayCommand]
    private async Task StartImportAsync()
    {
        if (IsImporting || _uid == null) return;
        var selected = Items.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            Status = "Select at least one playlist or Liked.";
            return;
        }

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        IsImporting = true;
        IsDone = false;
        MatchedCount = 0;
        UnmatchedCount = 0;
        UnmatchedLog.Clear();
        Progress = 0;
        CurrentTrack = string.Empty;

        try
        {
            // Build per-bucket source lists from Yandex.
            Status = "Fetching tracks from Яндекс…";

            var buckets = new List<(string Name, bool IsLikes, List<YaTrack> Source)>();
            foreach (var item in selected)
            {
                if (item.IsLikes)
                {
                    if (_likedTracks == null)
                    {
                        var refs = _likedRefsCache ?? await _yandex.GetLikedTrackRefsAsync(_uid, ct);
                        _likedTracks = await _yandex.GetTracksMetaAsync(
                            refs.Select(r => r.Id), ct);
                    }
                    buckets.Add(("Liked", true, _likedTracks));
                }
                else if (item.Kind is long kind)
                {
                    if (!_playlistCache.TryGetValue(kind, out var pl))
                    {
                        pl = await _yandex.GetPlaylistAsync(_uid, kind, ct);
                        _playlistCache[kind] = pl;
                    }
                    buckets.Add((pl.Meta.Title, false, pl.Tracks.ToList()));
                }
            }

            Total = buckets.Sum(b => b.Source.Count);
            Status = $"Matching {Total} tracks on YouTube Music / SoundCloud…";

            // Match all buckets, keeping order per bucket.
            var matchedPerBucket = new List<(string Name, bool IsLikes, Track[] Matches)>();
            foreach (var b in buckets)
                matchedPerBucket.Add((b.Name, b.IsLikes, new Track[b.Source.Count]));

            // Flatten with indices so we can write back in order.
            var jobs = new List<(int Bucket, int Idx, YaTrack Track)>();
            for (var bi = 0; bi < buckets.Count; bi++)
                for (var i = 0; i < buckets[bi].Source.Count; i++)
                    jobs.Add((bi, i, buckets[bi].Source[i]));

            await Parallel.ForEachAsync(
                jobs,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = 4,
                    CancellationToken = ct
                },
                async (job, innerCt) =>
                {
                    var (bi, idx, ya) = job;
                    var label = $"{ya.Artist} — {ya.Title}";

                    Application.Current?.Dispatcher.Invoke(() => CurrentTrack = label);

                    var result = await _matcher.MatchAsync(ya, innerCt);
                    matchedPerBucket[bi].Matches[idx] = result.Match!;

                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        Progress++;
                        if (result.Match != null) MatchedCount++;
                        else
                        {
                            UnmatchedCount++;
                            UnmatchedLog.Add(label);
                        }
                    });
                });

            if (ct.IsCancellationRequested) Status = "Import cancelled — partial results saved.";

            // Apply to the library.
            var likedTracks = matchedPerBucket
                .Where(b => b.IsLikes)
                .SelectMany(b => b.Matches.Where(t => t != null))
                .ToList();

            var playlistTuples = matchedPerBucket
                .Where(b => !b.IsLikes)
                .Select(b => (b.Name, b.Matches.Where(t => t != null).AsEnumerable()))
                .ToList();

            _library.ImportFromYandex(likedTracks, playlistTuples);

            Status = $"Imported. Matched {MatchedCount}/{Total}. {UnmatchedCount} unmatched.";
            IsDone = true;
        }
        catch (OperationCanceledException)
        {
            Status = "Import cancelled.";
        }
        catch (YandexAuthException)
        {
            _yandex.SetToken(null);
            _library.YandexToken = null;
            IsAuthenticated = false;
            Status = "Your Yandex session expired. Please sign in again.";
        }
        catch (Exception ex)
        {
            Status = "Import failed: " + ex.Message;
        }
        finally
        {
            IsImporting = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void CopyUnmatched()
    {
        if (UnmatchedLog.Count == 0) return;
        try
        {
            System.Windows.Clipboard.SetText(string.Join("\n", UnmatchedLog));
            Status = "Unmatched list copied to clipboard.";
        }
        catch { }
    }

    [RelayCommand]
    private void Close() => RequestClose?.Invoke();

    [RelayCommand]
    private void SignOut()
    {
        _yandex.SetToken(null);
        _library.YandexToken = null;
        IsAuthenticated = false;
        Items.Clear();
        _playlistCache.Clear();
        _likedTracks = null;
        _likedRefsCache = null;
        _uid = null;
        Status = string.Empty;
    }
}
