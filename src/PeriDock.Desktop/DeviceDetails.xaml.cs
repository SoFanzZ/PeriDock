namespace PeriDock.Desktop;

public partial class DeviceDetails : System.Windows.Controls.UserControl
{
    public DeviceDetails()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) DetailsScroll.ScrollToHome(); };
        Loaded += (_, _) =>
        {
            if (DataContext is not ViewModels.PanelViewModel { FocusDriver: true }) return;
            DriverEditor.Focus();
            DriverSection.BringIntoView();
        };
    }
}
