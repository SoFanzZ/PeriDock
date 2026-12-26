using System.Collections.ObjectModel;
using System.ComponentModel;
using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

// Keep header and item identities stable as telemetry changes. A collapsed section
// exposes no items to WPF, so hidden receivers need no card templates until opened.
public sealed class DeviceSection(PanelGroup? group, string name, bool expanded) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public PanelGroup? Group { get; } = group;
    public string Name { get; } = name;
    public bool HasHeader => Group != null;
    private readonly ObservableCollection<DeviceRow> members = [];
    internal IReadOnlyList<DeviceRow> Members => members;
    public int Count => Members.Count;
    public string Header => $"{Name}，{Count} 台设备";
    public bool Expanded
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Raise(nameof(Expanded));
            Raise(nameof(Rows));
            Raise(nameof(ShowEmpty));
        }
    } = expanded;
    public IReadOnlyList<DeviceRow> Rows => Expanded ? Members : [];
    public bool ShowEmpty => HasHeader && Expanded && Count == 0;
    public string EmptyText => Group == PanelGroup.Hidden ? "没有隐藏或暂未适配的设备" : $"暂无{Name}的设备";

    internal void Update(IReadOnlyList<DeviceRow> rows, DeviceRow? renaming)
    {
        if (Members.SequenceEqual(rows)) return;
        if (renaming != null && Members.Contains(renaming) && Members.Count == rows.Count &&
            Members.ToHashSet().SetEquals(rows)) return;
        bool resized = Count != rows.Count;
        // Replacing ItemsSource recreates the cards while WPF keeps the old automation
        // peers for unchanged rows. Keep each surviving row attached to its original controls.
        if (members.Count > 0)
        {
            var present = rows.ToHashSet();
            for (int i = members.Count - 1; i >= 0; i--)
                if (!present.Contains(members[i])) members.RemoveAt(i);
        }
        for (int i = 0; i < rows.Count; i++)
        {
            if (i < members.Count && rows[i] == members[i]) continue;
            int from = i < members.Count ? members.IndexOf(rows[i]) : -1;
            if (from < 0) members.Insert(i, rows[i]);
            else members.Move(from, i);
        }
        if (!resized) return;
        Raise(nameof(Count));
        Raise(nameof(Header));
        Raise(nameof(ShowEmpty));
    }

    private void Raise(string property) => PropertyChanged?.Invoke(this, new(property));
}

public sealed partial class PanelViewModel
{
    private readonly DeviceSection[] sections =
    [
        new(PanelGroup.Connected, "已连接", true),
        new(PanelGroup.Disconnected, "未连接", true),
        new(PanelGroup.Hidden, "隐藏", false)
    ];
    private readonly DeviceSection[] management = [new(null, "", true)];
    public IReadOnlyList<DeviceSection> Sections => Manage ? management : sections;
    internal event Action<PanelGroup, IReadOnlyList<string>>? PanelOrderChanged;
    private sealed record Reorder(DeviceSection Section, DeviceRow Source);
    private Reorder? reordering;

    private void UpdateSections()
    {
        if (Manage)
        {
            reordering = null;
            management[0].Update(Rows, renaming);
            return;
        }
        if (management[0].Count > 0) management[0].Update([], null);
        if (reordering != null)
        {
            // Freeze the target positions during dragging. Reject even a transient
            // disconnect instead of reinterpreting a drop in a different group.
            var section = reordering.Section;
            if (Home && section.Expanded &&
                all.Where(r => r.Card.PanelGroup == section.Group).ToHashSet().SetEquals(section.Members)) return;
            reordering = null;
        }
        foreach (var section in sections)
        {
            var rows = all.Where(r => r.Card.PanelGroup == section.Group);
            if (CustomOrder) rows = rows.OrderBy(r => r.Card.PanelRank ?? int.MaxValue);
            section.Update(rows.ToArray(), renaming);
        }
    }

    internal bool BeginReorder(DeviceRow source)
    {
        if (!Home || Manage || renaming != null || reordering != null) return false;
        var section = sections.FirstOrDefault(s => s.Group == source.Card.PanelGroup);
        if (section is not { Expanded: true, Count: > 1 } || !section.Members.Contains(source)) return false;
        reordering = new(section, source);
        return true;
    }

    internal void FinishReorder(DeviceRow? target, bool after)
    {
        if (reordering is not { } drag) return;
        reordering = null;
        if (Home && !Manage && drag.Section.Expanded && target != null && target != drag.Source &&
            drag.Section.Group is { } group && target.Card.PanelGroup == group && drag.Source.Card.PanelGroup == group)
        {
            var rows = drag.Section.Members.ToList();
            rows.Remove(drag.Source);
            int index = rows.IndexOf(target);
            if (index >= 0)
            {
                rows.Insert(after ? index + 1 : index, drag.Source);
                if (!drag.Section.Members.SequenceEqual(rows))
                    PanelOrderChanged?.Invoke(group, rows.Select(row => row.Id).ToArray());
            }
        }
        UpdateSections();
    }

    internal bool MoveWithinSection(DeviceRow source, bool down)
    {
        if (!BeginReorder(source)) return false;
        var rows = reordering!.Section.Members;
        int index = rows.ToList().IndexOf(source) + (down ? 1 : -1);
        var target = index >= 0 && index < rows.Count ? rows[index] : null;
        FinishReorder(target, down);
        return target != null;
    }
}
