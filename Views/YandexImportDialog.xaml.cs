using System.Windows;
using Edgy.ViewModels;

namespace Edgy.Views;

public partial class YandexImportDialog : Window
{
    private readonly YandexImportViewModel _vm;

    public YandexImportDialog(YandexImportViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
        _vm = vm;
        _vm.RequestSignIn += OnRequestSignIn;
        _vm.RequestClose += () => Dispatcher.Invoke(Close);
        Loaded += async (_, _) =>
        {
            if (_vm.IsAuthenticated) await _vm.LoadCatalogCommand.ExecuteAsync(null);
        };
        Closing += (_, _) => _vm.CancelCommand.Execute(null);
    }

    private async void OnRequestSignIn(string? _)
    {
        var auth = new YandexAuthWindow { Owner = this };
        var ok = auth.ShowDialog() == true;
        if (ok && !string.IsNullOrEmpty(auth.Token))
            await _vm.OnTokenReceivedAsync(auth.Token);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
