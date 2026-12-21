using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using PeriDock.Desktop.ViewModels;
using Forms = System.Windows.Forms;

namespace PeriDock.Desktop;

public partial class MainWindow : Window
{
    private readonly PanelViewModel viewModel;
    public bool AllowClose { get; set; }
    public DateTimeOffset LastHidden { get; private set; }
    public MainWindow(PanelViewModel model)
    {
        InitializeComponent();
        viewModel = model;
        DataContext = model;
    }

    public void Reveal()
    {
        var screen = Forms.Screen.FromPoint(Forms.Cursor.Position);
        var area = screen.WorkingArea;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var transform = HwndSource.FromHwnd(handle)?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
        var start = transform.Transform(new Point(area.Left, area.Top));
        var end = transform.Transform(new Point(area.Right, area.Bottom));
        Width = Math.Min(430, end.X - start.X);
        Height = Math.Min(570, end.Y - start.Y);
        Left = Math.Max(start.X, end.X - Width - 2);
        Top = Math.Max(start.Y, end.Y - Height - 2);
        Show();
        Activate();
    }

    public void Dismiss()
    {
        LastHidden = DateTimeOffset.UtcNow;
        Hide();
    }

    private void DragPanel(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (viewModel.Home && !AllowClose) Dismiss();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (AllowClose) return;
        e.Cancel = true;
        Dismiss();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) viewModel.Do.Execute("refresh");
        if (e.Key != Key.Escape) return;
        if (viewModel.Home) Dismiss();
        else viewModel.Navigate();
    }
}
