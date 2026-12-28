using System.Windows.Input;

namespace PeriDock.Desktop.ViewModels;

// Kept apart from telemetry so refreshing a row never replaces the user's draft.
public sealed class DeviceRename
{
    internal DeviceRename(DeviceRow row, Action save, Action cancel)
    {
        Original = Text = row.Title;
        OriginalAlias = row.Card.Options.Alias;
        Save = new ActionCommand(_ => { if (row.Rename == this) save(); });
        Cancel = new ActionCommand(_ => { if (row.Rename == this) cancel(); });
    }

    internal string Original { get; }
    internal string? OriginalAlias { get; }
    public string Text { get; set; }
    public ICommand Save { get; }
    public ICommand Cancel { get; }
}
