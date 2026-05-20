using System.Windows;
using Edgy.Services;
using Edgy.ViewModels;

namespace Edgy;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        YtDlpService.CleanupCache();

        var db = new DatabaseService();
        var library = new LibraryService();
        var ytDlp = new YtDlpService();
        var audio = new AudioPlayerService();
        var thumbnails = new ThumbnailService();
        var colorService = new DominantColorService();

        var searchVM = new SearchViewModel(ytDlp, db);
        var playerVM = new PlayerViewModel(audio, ytDlp, db);
        var queueVM = new QueueViewModel(db);
        var libraryVM = new LibraryViewModel(library);

        var mainVM = new MainViewModel(searchVM, playerVM, queueVM, libraryVM, db, thumbnails, colorService, ytDlp);

        var window = new MainWindow { DataContext = mainVM };
        window.Show();

        _ = mainVM.InitializeAsync();
    }
}

