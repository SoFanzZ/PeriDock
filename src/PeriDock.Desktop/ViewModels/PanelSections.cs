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
    public string Name { get; private set; } = name;
    public bool HasHeader => Group != null;
    private readonly ObservableCollection<DeviceRow> members = [];
    internal IReadOnlyList<DeviceRow> Members => members;
    public int Count => Members.Count;
    private int unsupported;
    public string SupportHint => unsupported == 0 ? "" : $"{unsupported} 台暂未适配";
    public string Header => $"{Name}，{Count} 台设备" + (unsupported == 0 ? "" : $"，{SupportHint}");
    public bool Expanded
    {
        get;
        set
        {
            if (field == value || !value && members.Any(row => row.Rename != null)) return;
            field = value;
            Raise(nameof(Expanded));
            Raise(nameof(Rows));
        }
    } = expanded;
    public IReadOnlyList<DeviceRow> Rows => Expanded ? Members : [];

    internal void Update(IReadOnlyList<DeviceRow> rows, DeviceRow? renaming)
    {
        if (Group == PanelGroup.Disconnected)
        {
            int uncertain = rows.Count(r => r.Unconfirmed);
            string title = uncertain == 0 ? "未连接" : uncertain == rows.Count ? "待确认" : "未连接与待确认";
            if (Name != title)
            {
                Name = title;
                Raise(nameof(Name));
                if (Count == rows.Count) Raise(nameof(Header));
            }
        }
        // A row may gain support or return to a generic USB identity in-place.
        // Do not expose a device name or battery value when its group is folded.
        if (Group == PanelGroup.Hidden)
        {
            int pending = rows.Count(r => r.Unadapted);
            if (pending != unsupported)
            {
                unsupported = pending;
                Raise(nameof(SupportHint));
                if (Count == rows.Count) Raise(nameof(Header));
            }
        }
        if (Members.SequenceEqual(rows)) return;
        if (renaming != null && Members.Contains(renaming) && rows.Contains(renaming))
        {
            // Even Move can destroy a WPF item container. Keep the surviving
            // controls in order and append newcomers while a name is being typed.
            var wanted = rows.ToHashSet();
            var existing = Members.ToHashSet();
            if (existing.SetEquals(wanted)) return;
            rows = Members.Where(wanted.Contains).Concat(rows.Where(r => !existing.Contains(r))).ToArray();
        }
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
    public IReadOnlyList<DeviceSection> Sections => Grouped ? sections : management;
    public bool ShowHiddenGuide => Grouped && Rows.Count == 0 && all.Count > 0 && !sections[2].Expanded;
    public string HiddenGuide => MonitoringPaused ? "监控已暂停，恢复后会重新检查设备连接。" :
        all.All(r => r.Hidden) ? "设备已全部隐藏。需要重新显示时，可在管理设备中取消隐藏。" :
        "未适配的设备会自动收起。展开“隐藏”，点击设备卡片查看各连接的读取情况。";
    internal event Action<PanelGroup, IReadOnlyList<string>>? PanelOrderChanged;
    internal event Action<PanelExpansion>? PanelExpansionChanged;

    internal void RestoreSections(PanelExpansion expansion)
    {
        // A restore is not a user toggle. Only permanent home sections are observed,
        // never the ungrouped search and management results.
        foreach (var section in sections) section.PropertyChanged -= OnSectionChanged;
        sections[0].Expanded = expansion.Connected;
        sections[1].Expanded = expansion.Disconnected;
        sections[2].Expanded = expansion.Hidden;
        foreach (var section in sections) section.PropertyChanged += OnSectionChanged;
        Raise(nameof(ShowHiddenGuide));
    }

    private void OnSectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(DeviceSection.Expanded)) return;
        if (sender == sections[2]) Raise(nameof(ShowHiddenGuide));
        PanelExpansionChanged?.Invoke(new(sections[0].Expanded, sections[1].Expanded, sections[2].Expanded));
    }

    private sealed record Reorder(DeviceSection Section, DeviceRow Source);
    private Reorder? reordering;

    private IEnumerable<DeviceRow> SectionRows(DeviceSection section)
    {
        // The snapshot already has battery or default order. A saved drag rank
        // takes precedence only inside its own group in custom mode.
        // A disconnect changes telemetry immediately. Defer reparenting the
        // live TextBox (and losing IME composition) until save or cancel.
        var rows = all.Where(r => DisplayGroup(r) == section.Group);
        return CustomOrder ? rows.OrderBy(r => r.Card.PanelRank ?? int.MaxValue) : rows;
    }

    private PanelGroup DisplayGroup(DeviceRow row) =>
        row == renaming && renameSection?.Group is { } group ? group : row.Card.PanelGroup;

    private DeviceRow[] VisibleRows()
    {
        if (Grouped) return all.Where(r => DisplayGroup(r) != PanelGroup.Hidden).ToArray();

        // Management and search flatten the same live groups, even when their
        // home sections are folded or have not been refreshed since navigation.
        var rows = sections.SelectMany(SectionRows);
        if (Searching) rows = rows.Where(MatchesSearch);
        else if (usbMatches is { } matches) rows = rows.Where(r => matches.Contains(r.Id));
        return rows.ToArray();
    }

    private void UpdateSections()
    {
        if (!Grouped)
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
        foreach (var section in sections) section.Update(SectionRows(section).ToArray(), renaming);
    }

    internal bool BeginReorder(DeviceRow source)
    {
        if (!Home || !Grouped || renaming != null || reordering != null) return false;
        var section = sections.FirstOrDefault(s => s.Group == source.Card.PanelGroup);
        if (section is not { Expanded: true, Count: > 1 } || !section.Members.Contains(source)) return false;
        reordering = new(section, source);
        return true;
    }

    internal void FinishReorder(DeviceRow? target, bool after)
    {
        if (reordering is not { } drag) return;
        reordering = null;
        if (Home && Grouped && drag.Section.Expanded && target != null && target != drag.Source &&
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
