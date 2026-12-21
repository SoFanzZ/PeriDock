namespace PeriDock.Desktop;

public partial class SettingsView : System.Windows.Controls.UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) SettingsScroll.ScrollToHome(); };
    }
}
