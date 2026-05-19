using System.Collections.ObjectModel;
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
    [ObservableProperty] private bool _hasNoResults;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private MusicSource _source = MusicSource.YouTube;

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

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(135));
            var results = await _ytDlp.SearchAsync(SearchQuery, Source, cts.Token);

            foreach (var t in results)
                SearchResults.Add(t);

            HasNoResults = SearchResults.Count == 0;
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

    [RelayCommand]
    private void SelectTrack(Track track) => TrackSelected?.Invoke(track);
}
