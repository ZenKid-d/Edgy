using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Edgy.Models;
using Edgy.Services;

namespace Edgy.ViewModels;

public partial class SearchViewModel : ObservableObject
{
    private readonly YtDlpService _ytDlp;
    private readonly DatabaseService _db;

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isLoadingMore;
    [ObservableProperty] private bool _hasNoResults;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private MusicSource _source = MusicSource.YouTube;

    // Snapshot of the query/source that produced the current list, plus
    // whether the last page came back full (so more may exist).
    private string _activeQuery = string.Empty;
    private MusicSource _activeSource = MusicSource.YouTube;
    private bool _canLoadMore;

    public ObservableCollection<Track> SearchResults { get; } = [];

    public event Action<Track>? TrackSelected;

    public SearchViewModel(YtDlpService ytDlp, DatabaseService db)
    {
        _ytDlp = ytDlp;
        _db = db;
    }

    partial void OnSourceChanged(MusicSource value) =>
        _ = _db.SaveSettingAsync("SearchSource", value.ToString());

    [RelayCommand]
    private async Task SearchAsync()
    {
        if (string.IsNullOrWhiteSpace(SearchQuery)) return;

        IsLoading = true;
        HasNoResults = false;
        ErrorMessage = string.Empty;
        SearchResults.Clear();
        _canLoadMore = false;
        _activeQuery = SearchQuery;
        _activeSource = Source;

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(135));
            var results = await _ytDlp.SearchAsync(_activeQuery, _activeSource, cts.Token);

            foreach (var t in results)
                SearchResults.Add(t);

            HasNoResults = SearchResults.Count == 0;
            _canLoadMore = results.Count >= YtDlpService.PageSize;
        }
        catch (OperationCanceledException)
        {
            ErrorMessage = "Search timed out. Please try again.";
        }
        catch (Exception ex)
        {
            ErrorMessage = $"Search failed: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    // Called when the results list is scrolled near the bottom.
    [RelayCommand]
    private async Task LoadMoreAsync()
    {
        if (IsLoading || IsLoadingMore || !_canLoadMore) return;
        if (string.IsNullOrWhiteSpace(_activeQuery)) return;

        IsLoadingMore = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(135));
            var more = await _ytDlp.SearchAsync(
                _activeQuery, _activeSource, SearchResults.Count, YtDlpService.PageSize, cts.Token);

            var added = 0;
            foreach (var t in more)
            {
                if (SearchResults.Any(x => x.Id == t.Id && x.Source == t.Source)) continue;
                SearchResults.Add(t);
                added++;
            }

            // Stop paging once a page returns nothing new / less than a full page.
            _canLoadMore = more.Count >= YtDlpService.PageSize && added > 0;
        }
        catch (OperationCanceledException) { }
        catch { /* keep the existing results; a failed page is non-fatal */ }
        finally
        {
            IsLoadingMore = false;
        }
    }

    [RelayCommand]
    private void SelectTrack(Track track) => TrackSelected?.Invoke(track);
}
