using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace PeriDock.Desktop;

public partial class MainWindow
{
    private double beforeSearch;
    private void OnFindUsb(object sender, RoutedEventArgs e)
    {
        viewModel.ToggleUsbSearch();
        DeviceScroll.ScrollToHome();
    }
    private void OnFind(object sender, RoutedEventArgs e) => Find();
    private void OnEndSearch(object sender, RoutedEventArgs e) => EndSearch();
    private void OnClearSearch(object sender, RoutedEventArgs e) => ClearSearch();
    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        if (viewModel is { Searching: true }) DeviceScroll.ScrollToHome();
    }

    private void Find()
    {
        if (!viewModel.Searching) beforeSearch = DeviceScroll.VerticalOffset;
        if (!viewModel.BeginSearch()) return;
        DeviceScroll.ScrollToHome();
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive || !viewModel.Home || !viewModel.Searching || viewModel.Renaming != null) return;
            FindBox.Focus();
            FindBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    internal void ClearSearch()
    {
        viewModel.SearchText = "";
        if (IsActive && viewModel.Searching && viewModel.Home) FindBox.Focus();
    }

    private void EndSearch()
    {
        viewModel.EndSearch();
        if (viewModel.Searching) return;
        DeviceScroll.ScrollToVerticalOffset(beforeSearch);
        if (IsActive) FindButton.Focus();
    }
}
