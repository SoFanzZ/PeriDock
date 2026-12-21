namespace PeriDock.Desktop;

public partial class DeviceDetails : System.Windows.Controls.UserControl
{
    public DeviceDetails()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) DetailsScroll.ScrollToHome(); };
    }
}
