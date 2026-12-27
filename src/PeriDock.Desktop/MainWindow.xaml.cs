using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using PeriDock.Desktop.ViewModels;
using PeriDock.Windows.Shell;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop;

// Use the measured card width in DIPs so the fallback also covers a narrow work area at high DPI.
public sealed class CompactCardWidth : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        value is double width && width is > 0 and < 330;

    public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}

public partial class MainWindow : Window
{
    private readonly PanelViewModel viewModel;
    private readonly ResourceDictionary colors = new();
    public bool AllowClose { get; set; }
    private long? hiddenAt;
    private readonly TimeProvider time;
    internal bool CanReopen => hiddenAt is not long stamp || time.GetElapsedTime(stamp) >= TimeSpan.FromMilliseconds(300);
    public MainWindow(PanelViewModel model) : this(model, TimeProvider.System) { }

    internal MainWindow(PanelViewModel model, TimeProvider time)
    {
        this.time = time;
        InitializeComponent();
        viewModel = model;
        colors.MergedDictionaries.Add(model.DisplayTheme.CreateResources());
        Resources.MergedDictionaries.Add(colors);
        viewModel.DisplayThemeChanged += ApplyTheme;
        Closed += (_, _) => viewModel.DisplayThemeChanged -= ApplyTheme;
        DataContext = model;
        InitializeReorder();
    }

    private void ApplyTheme(ThemePalette theme) => colors.MergedDictionaries[0] = theme.CreateResources();

    // Reserve enough space for the page, even on a short work area at high DPI.
    private void OnPanelSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.HeightChanged)
            NoticeScroll.MaxHeight = 17 * Math.Clamp(Math.Floor((e.NewSize.Height - 286) / 17), 2, 6);
    }

    private void OnGroupHostSizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Returning from inline rename in the flat management list can leave the
        // old extent in place even though grouped rows already have a new size.
        if (e.HeightChanged && sender is FrameworkElement { TemplatedParent: ItemsControl list } &&
            Math.Abs(list.ActualHeight - e.NewSize.Height) > 0.5)
            list.InvalidateMeasure();
    }

    private void OnNoticeChanged(object sender, DataTransferEventArgs e)
    {
        if (NoticeScroll.VerticalOffset > 0) NoticeScroll.ScrollToTop();
    }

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
        if (openMenu != null) openMenu.IsOpen = false;
        if (viewModel.CanUndoHide) viewModel.Message("");
        viewModel.TaskbarEditor.Finish(false);
        viewModel.Updates.CancelManualCheck();
        if (!viewModel.HasRenameDraft) viewModel.CancelRename();
        viewModel.EndUsbSearch();
        if (viewModel.Searching && !viewModel.HasRenameDraft) viewModel.EndSearch();
        hiddenAt = time.GetTimestamp();
        Hide();
    }

    // Called from the existing maintenance tick. Preserve any editor, scroll
    // position or dialog. A new window can rebuild a plain home view on demand.
    internal bool RetireIfIdle()
    {
        if (hiddenAt is not long start || time.GetElapsedTime(start) < TimeSpan.FromSeconds(90) ||
            AllowClose || IsVisible || IsActive || !IsEnabled || viewModel.BackupBusy || viewModel.HistoryBusy) return false;
        if (!viewModel.Home)
        {
            viewModel.ParkHistory();
            return false;
        }
        if (viewModel.Manage || viewModel.Renaming != null || viewModel.Searching ||
            viewModel.FindingUsb || DeviceScroll.VerticalOffset > 0 || openMenu != null) return false;
        AllowClose = true;
        Close();
        return true;
    }

    private void DragPanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        try { DragMove(); }
        catch (InvalidOperationException) { /* The button may have been released while processing a drag. */ }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (openMenu == null && viewModel.Home && viewModel.Renaming == null && !AllowClose) Dismiss();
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

    private void OnSectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: DeviceSection { Expanded: true, Count: > 0 } section } header) return;
        // A header near the bottom can otherwise expand entirely below the viewport.
        Dispatcher.InvokeAsync(() =>
        {
            if (!header.IsVisible || !section.Expanded || section.Rows.Count == 0 ||
                CardContainer(section, section.Rows[0]) is not { } first) return;
            double bottom = first.TranslatePoint(new Point(0, first.ActualHeight), DeviceScroll).Y;
            double top = header.TranslatePoint(new Point(), DeviceScroll).Y;
            double reveal = Math.Min(top, bottom - DeviceScroll.ViewportHeight + 4);
            if (reveal > 0) DeviceScroll.ScrollToVerticalOffset(DeviceScroll.VerticalOffset + reveal);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private FrameworkElement? CardContainer(DeviceSection section, DeviceRow row)
    {
        if (DeviceList.ItemContainerGenerator.ContainerFromItem(section) is not ContentPresenter presenter ||
            presenter.ContentTemplate?.FindName("Cards", presenter) is not ItemsControl cards) return null;
        return cards.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (TryHandleShortcut(Keyboard.Modifiers, key, e.IsRepeat, e.OriginalSource)) e.Handled = true;
    }

    private void OnBackButton(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1 && !dragging && openMenu == null)
            e.Handled = BackOneLevel(escape: false);
    }

    private bool BackOneLevel(bool escape)
    {
        if (viewModel.Renaming is { } editing)
        {
            // Only an explicit Escape cancels inline text. A mouse side button
            // must not silently throw away a new name while typing.
            if (escape)
            {
                viewModel.CancelRename();
                RestoreCardFocus(editing);
            }
        }
        else if (viewModel.Home && viewModel.Searching) EndSearch();
        else if (viewModel.Home && viewModel.FindingUsb) viewModel.EndUsbSearch();
        else if (viewModel.SettingsOpen && viewModel.TaskbarEditor.Editing)
            viewModel.TaskbarEditor.Finish(false);
        else if (!viewModel.Home)
        {
            if (!viewModel.CanLeaveDetails()) return true;
            var selected = viewModel.Selected;
            viewModel.Navigate();
            if (selected != null) RestoreCardFocus(selected);
        }
        else if (viewModel.Manage) viewModel.Navigate(manage: false);
        else if (escape) Dismiss();
        else return false;
        return true;
    }

    private void RestoreCardFocus(DeviceRow row)
    {
        if (!IsActive || viewModel.Renaming != null) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsActive || !viewModel.Home || viewModel.Renaming != null) return;
            foreach (var section in viewModel.Sections)
            {
                if (!section.Rows.Contains(row) || CardContainer(section, row) is not { } tile) continue;
                tile.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                break;
            }
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    internal bool TryHandleShortcut(ModifierKeys modifiers, Key key, bool isRepeat = false, object? source = null)
    {
        if (isRepeat) return false;
        switch (modifiers, key)
        {
            case (ModifierKeys.Control, Key.F) when viewModel.Home:
                Find();
                break;
            case (ModifierKeys.None, Key.Enter or Key.Down) when viewModel.Home && viewModel.Searching &&
                ReferenceEquals(source, FindBox) && viewModel.Rows is [var first, ..]:
                if (key == Key.Down) RestoreCardFocus(first);
                else viewModel.Open(first.Id);
                break;
            case (ModifierKeys.Alt, Key.Up or Key.Down) when source is Button { DataContext: DeviceRow moving } card &&
                card.Command == viewModel.SelectDevice && viewModel.Home && !viewModel.Manage:
                if (viewModel.MoveWithinSection(moving, key == Key.Down)) RestoreCardFocus(moving);
                break;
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
            case (ModifierKeys.None, Key.F1):
                viewModel.Do.Execute("guide");
                break;
            case (ModifierKeys.None, Key.F5) when viewModel.CanRefresh:
            case (ModifierKeys.Control, Key.R) when viewModel.CanRefresh:
                viewModel.Do.Execute("refresh");
                break;
            case (ModifierKeys.Control, Key.M) when viewModel.Home:
                viewModel.Do.Execute("manage");
                break;
            case (ModifierKeys.Control, Key.OemComma) when viewModel.Home:
                viewModel.Do.Execute("settings");
                break;
            case (ModifierKeys.Control, Key.T):
                viewModel.Do.Execute("taskbar-settings");
                break;
            case (ModifierKeys.Control, Key.S) when viewModel.Details:
                if (viewModel.HasDraft) viewModel.Do.Execute("save");
                break;
            case (ModifierKeys.Control, Key.S) when viewModel.SettingsOpen && viewModel.TaskbarEditor.Editing:
                viewModel.TaskbarEditor.Finish(true);
                break;
            case (ModifierKeys.Control, Key.S) when viewModel.SettingsOpen && viewModel.CanApplyTemplate && !viewModel.BackupBusy:
                viewModel.Do.Execute("apply-reminders");
                break;
            case (ModifierKeys.None, Key.BrowserBack):
            case (ModifierKeys.Alt, Key.Left):
                return BackOneLevel(escape: false);
            case (ModifierKeys.None, Key.Escape):
                return BackOneLevel(escape: true);
            default: return false;
        }
        return true;
    }
}
