using System.Globalization;
using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

public sealed class OldConnectionChoice
{
    internal OldConnection Connection { get; }
    public string Title { get; }
    public string Detail { get; }
    internal bool Ambiguous { get; set; }

    internal OldConnectionChoice(OldConnection connection)
    {
        Connection = connection;
        Title = DeviceRow.LinkName(connection.Link) + " · " + connection.Name;
        string time = connection.LastReading?.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture)
            ?? "没有读数时间";
        Detail = (connection.HasPreferences ? "有设置" : "仅记录") + " · " + time;
    }

    public override string ToString() => Title + "，" + Detail;
}

public sealed partial class PanelViewModel
{
    public IReadOnlyList<OldConnectionChoice> OldChoices { get; private set; } = [];
    public bool ShowOldConnections => OldChoices.Count > 0;
    public string MaintenanceLabel => ShowOldConnections ? "收起旧连接" : "整理旧连接";
    public OldConnectionChoice? OldChoice
    {
        get;
        set
        {
            if (field == value || value != null && !OldChoices.Contains(value)) return;
            field = value;
            RemovalChecked = false;
            Raise();
            Raise(nameof(ReviewEnabled));
            Raise(nameof(RemovalHint));
        }
    }
    public bool ReviewEnabled => OldChoice is { Ambiguous: false };
    public string RemovalHint => OldChoice switch
    {
        { Ambiguous: true } => "这些记录的名称、连接和时间相同，无法区分，已停用移除。",
        { Title.Length: > 13 } row => $"将移除“{row.Title}”的设置、读取选择、网址和缓存。保留系统配对与电量历史。",
        _ => "移除所选连接的设置、读取选择、网址和缓存。保留系统配对与电量历史。"
    };
    public bool RemovalChecked
    {
        get;
        set
        {
            field = value && ReviewEnabled;
            Raise();
            Raise(nameof(CanRemoveOld));
        }
    }
    public bool CanRemoveOld => RemovalChecked && ReviewEnabled;

    internal void ShowOld(IReadOnlyList<OldConnection> connections)
    {
        RestorePreview = null;
        DismissPoint();
        var rows = connections.Select(c => new OldConnectionChoice(c)).ToArray();
        foreach (var group in rows.GroupBy(r => (r.Title, r.Detail)).Where(g => g.Count() > 1))
            foreach (var row in group) row.Ambiguous = true;
        SetOldChoices(rows);
    }

    internal void CloseOld() => SetOldChoices([]);

    private void SetOldChoices(IReadOnlyList<OldConnectionChoice> choices)
    {
        OldChoice = null;
        OldChoices = choices;
        Raise(nameof(OldChoices));
        Raise(nameof(ShowOldConnections));
        Raise(nameof(MaintenanceLabel));
    }
}
