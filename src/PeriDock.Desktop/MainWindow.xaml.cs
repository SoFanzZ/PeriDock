using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop;

public partial class MainWindow : Window
{
    private readonly PanelViewModel viewModel;
    private readonly ResourceDictionary colors = new();
    public bool AllowClose { get; set; }
    private long? hiddenAt;
    internal bool CanReopen => hiddenAt is not long stamp || Stopwatch.GetElapsedTime(stamp) >= TimeSpan.FromMilliseconds(300);
    public MainWindow(PanelViewModel model)
    {
        InitializeComponent();
        viewModel = model;
        colors.MergedDictionaries.Add(model.Theme.CreateResources());
        Resources.MergedDictionaries.Add(colors);
        viewModel.ThemeChanged += ApplyTheme;
        Closed += (_, _) => viewModel.ThemeChanged -= ApplyTheme;
        DataContext = model;
    }

    private void ApplyTheme(ThemePalette theme) => colors.MergedDictionaries[0] = theme.CreateResources();

    public void Reveal()
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var area = screen.WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        if (!PanelPlacement.TryPlace(handle, new PixelRect(area.X, area.Y, area.Width, area.Height), 430, 570))
        {
            var primary = SystemParameters.WorkArea;
            Width = Math.Min(430, primary.Width);
            Height = Math.Min(570, primary.Height);
            Left = Math.Max(primary.Left, primary.Right - Width - 2);
            Top = Math.Max(primary.Top, primary.Bottom - Height - 2);
        }
        Show();
        Activate();
    }

    public void Dismiss()
    {
        viewModel.Updates.Cancel(checksOnly: true);
        viewModel.CancelRename();
        hiddenAt = Stopwatch.GetTimestamp();
        Hide();
    }

    private void DragPanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { /* The button may have been released while processing a drag. */ }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (viewModel.Home && viewModel.Renaming == null && !AllowClose) Dismiss();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (AllowClose) return;
        e.Cancel = true;
        Dismiss();
    }

    private void OnRenameLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { DataContext: DeviceRename draft } box) return;
        box.Focus();
        if (draft.Text == draft.Original) box.SelectAll();
        else box.CaretIndex = box.Text.Length;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (TryHandleShortcut(Keyboard.Modifiers, e.Key, e.IsRepeat, e.OriginalSource)) e.Handled = true;
    }

    private void RestoreCardFocus(DeviceRow row)
    {
        if (!IsActive || viewModel.Renaming != null) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (IsActive && viewModel.Home && viewModel.Renaming == null &&
                DeviceList.ItemContainerGenerator.ContainerFromItem(row) is UIElement tile)
                tile.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    internal bool TryHandleShortcut(ModifierKeys modifiers, Key key, bool isRepeat = false, object? source = null)
    {
        if (isRepeat) return false;
        switch (modifiers, key)
        {
            case (ModifierKeys.None, Key.F2) when source is Button { DataContext: DeviceRow row } button &&
                (button.Command == viewModel.SelectDevice || button.Command == viewModel.BeginRename):
                viewModel.BeginRename.Execute(row.Id);
                break;
            // Leave ImeProcessed alone so confirming an IME candidate doesn't submit the draft.
            case (ModifierKeys.None, Key.Enter) when source is TextBox { DataContext: DeviceRename draft } &&
                viewModel.Renaming is { } editing && editing.Rename == draft:
                draft.Save.Execute(null);
                RestoreCardFocus(editing);
                break;
            case (ModifierKeys.None, Key.Escape) when viewModel.Renaming is { } cancelling:
                viewModel.CancelRename();
                RestoreCardFocus(cancelling);
                break;
            case (ModifierKeys.None, Key.F5) when viewModel.CanRefresh:
                viewModel.Do.Execute("refresh");
                break;
            case (ModifierKeys.Control, Key.M) when viewModel.Home:
                viewModel.Do.Execute("manage");
                break;
            case (ModifierKeys.Control, Key.OemComma) when viewModel.Home:
                viewModel.Do.Execute("settings");
                break;
            case (ModifierKeys.None, Key.Escape):
                if (!viewModel.Home) viewModel.Navigate();
                else if (viewModel.Manage) viewModel.Navigate(manage: false);
                else Dismiss();
                break;
            default: return false;
        }
        return true;
    }
}
