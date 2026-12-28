using System.Collections.ObjectModel;
using System.ComponentModel;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

// Keep remembered connections out of the live device list and every battery display.
public sealed class ConnectionChoice : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Id { get; }
    public string Title { get; private set; } = "";
    public string Link { get; private set; } = "";
    public string Kind { get; private set; } = "";
    public string Status { get; private set; } = "";
    public string Hint { get; private set; } = "";
    public bool HasHint => Hint.Length > 0;
    public bool Reconnected { get; private set; }

    internal void SetHint(AssociationReason reason, string? duplicate, bool matched)
    {
        string explanation = reason switch
        {
            AssociationReason.PhysicalIdentity => "设备标识相同",
            AssociationReason.KnownModel => "已知型号相同",
            AssociationReason.Model => "型号名称相符",
            AssociationReason.SystemHint => "系统关联线索",
            AssociationReason.SimilarTitle => "显示名称相似",
            AssociationReason.DifferentKind => "类型不同",
            AssociationReason.DifferentBrand => "品牌不同",
            _ => ""
        };
        var hint = string.Join(" · ", new[] { matched ? "刚插入" : null, duplicate, explanation }
            .Where(value => !string.IsNullOrEmpty(value)));
        if (Hint == hint && Reconnected == matched) return;
        (Hint, Reconnected) = (hint, matched);
        PropertyChanged?.Invoke(this, new(string.Empty));
    }
    internal DeviceCard Card { get; private set; }
    internal void RefreshReadings(DeviceCard card) => Card = card;
    internal DeviceSettings Options => Card.Options;
    internal bool Combined => Card.CanSplit;

    internal ConnectionChoice(DeviceCard card, bool remembered)
    {
        Id = card.Id;
        Card = card;
        Update(card, remembered);
    }

    internal void Update(DeviceCard card, bool remembered)
    {
        string state = remembered ? "未连接 · 历史记录" :
            card.Options.Paused ? "已暂停" : DeviceRow.ChannelStatus(card.Active) ?? "已连接";
        if (card.Options.Hidden) state += " · 已隐藏";
        if (card.CanSplit)
        {
            var modes = card.BoundConnections.Select(c => DeviceRow.LinkName(c.Link)).Distinct().ToArray();
            state += modes.Length > 1 ? " · " + string.Join(" / ", modes) :
                $" · 共 {card.Channels.Count + card.UndiscoveredChannels} 条连接";
        }
        string link = DeviceRow.LinkName(card.Device.Link);
        string kind = card.Device.Kind == DeviceKind.Other ? "" : DeviceRow.KindName(card.Device.Kind);
        Card = card;
        if (Title == card.Title && Link == link && Kind == kind && Status == state) return;
        (Title, Link, Kind, Status) = (card.Title, link, kind, state);
        PropertyChanged?.Invoke(this, new(string.Empty));
    }

    public string Caption => (Kind.Length == 0 ? $"{Title} · {Link} · {Status}" : $"{Title} · {Kind} · {Link} · {Status}") +
        (HasHint ? " · " + Hint : "");
    public override string ToString() => Caption;
}

// A mode remains detachable when its dongle is unplugged. It never inherits another mode's reading.
public sealed record BoundModeRow(string Id, string Name, string Model, string Status, bool Current, bool CanDetach, LinkKind Link)
{
    public string DetachLabel => $"解除{Name}（{Model}）的绑定，保留其他连接";

    internal static BoundModeRow[] For(DeviceCard card)
    {
        if (!card.CanSplit) return [];
        var channels = card.Channels.ToDictionary(c => c.Device.Id, StringComparer.Ordinal);
        var multiple = card.BoundConnections.Count > 2;
        var rows = new List<BoundModeRow>(card.BoundConnections.Count);
        // Keep each action in place as the active connection changes.
        foreach (var group in card.BoundConnections.OrderBy(c => c.Link).ThenBy(c => c.Id, StringComparer.Ordinal)
            .GroupBy(c => DeviceRow.LinkName(c.Link)))
        {
            int i = 0;
            foreach (var mode in group)
            {
                string name = group.Count() > 1 ? $"{group.Key} {++i}" : group.Key;
                var channel = channels.GetValueOrDefault(mode.Id);
                bool current = mode.Active && mode.Discovered &&
                    channel is { State: LinkState.Online, Error: Failure.None, BusReleased: false, Paused: false, Current.Count: > 0 };
                string status = channel == null || !mode.Discovered ? "未连接" :
                    DeviceRow.ChannelStatus(channel, inModeList: true) ?? (current ? "当前使用" : "已连接");
                // The group title may be an alias or another channel's model. Identify this mode independently.
                string model = !string.IsNullOrWhiteSpace(mode.Model) ? mode.Model :
                    mode.Kind == DeviceKind.Other ? "未记录名称" : DeviceRow.KindName(mode.Kind);
                rows.Add(new(mode.Id, name, model, status, current, multiple && mode.CanDetach, mode.Link));
            }
        }
        return rows.ToArray();
    }
}

public sealed partial class PanelViewModel
{
    private static bool IsReceiverGuard(DeviceRow? row) => row?.Card is
        { CanSplit: false, Device: { Link: LinkKind.Receiver, Label: null,
            UsbMatch: UsbMatch.LayoutMismatch or UsbMatch.Ambiguous } };

    // A bound USB path or single receiver can become more specific mid-edit.
    // Reuse a row only after the monitor has kept the same group and settings.
    private DeviceRow? ResolvedConnectionRow(Dictionary<string, DeviceRow> previous, DeviceCard card,
        IReadOnlyList<DeviceCard> cards)
    {
        if ((!card.CanSplit && !card.Active.ResolvedPlaceholder) || !ChannelKey.TryParse(card.Id, out var owner) ||
            card.Channels.FirstOrDefault(c => c.Device.Key == owner)?.Device is not
            { ReceiverSlots: 0, FixedReceiverRoles: false, ConfirmedIdentity: null } device) return null;
        string address;
        if (device is { Link: LinkKind.Receiver, Key.Child: not null, UsbMatch: UsbMatch.VerifiedPath, PreviewProtocol: false })
            address = (owner with { Child = null }).Id;
        else if (device is { Link: LinkKind.Cable or LinkKind.Receiver, Key.Child: null, Label: not null, Interfaces.Count: > 0 })
            address = new ChannelKey(device.BusId, LinkKind.Usb).Id;
        else return null;
        if (!previous.TryGetValue(address, out var row) || cards.Any(c => c.Id == address) ||
            row.Card.CanSplit != card.CanSplit || row.Card.Options != card.Options ||
            row.Card.Channels.Any(c => c.Device.Id == address && c.Last.Count != 0)) return null;
        if (!card.CanSplit)
            return row.Card.Device is { Link: LinkKind.Receiver, UsbMatch: UsbMatch.VerifiedPath,
                Key.Child: null, ReceiverSlots: 0 } ? row : null;
        if (row.Card.BoundConnections.Count != card.BoundConnections.Count ||
            !row.Card.BoundConnections.Any(c => c.Id == address) ||
            !row.Card.BoundConnections.All(old => old.Id == address || card.BoundConnections.Any(c => c.Id == old.Id))) return null;
        if (LastBoundId == address) OfferUndo(card.Id);
        return row;
    }

    private IReadOnlyList<DeviceCard> rememberedConnections = [];
    internal BindingReview? BindingConfirmation { get; private set; }
    internal string? LastBoundId { get; private set; }
    public bool CanUndoBinding => LastBoundId != null;
    public string UndoLabel => BindingConfirmation == null ? "撤销绑定" : "确认撤销";
    public string BindingNotice { get; private set; } = "";

    internal void OfferUndo(string? id, BindingReview? review = null)
    {
        LastBoundId = id;
        BindingConfirmation = review;
        if (review == null)
            BindingNotice = id == null ? "" : "已绑定，共用一套设置。";
        else
        {
            var changes = DescribeDifferences(review.Original, review.Current);
            if (review.Moved) changes += (changes.Length == 0 ? "" : " · ") + "列表位置";
            BindingNotice = "绑定后有修改。撤销将恢复" + (changes.Length == 0 ? "原设置" : changes) + "。";
        }
        Raise(nameof(CanUndoBinding)); Raise(nameof(UndoLabel)); Raise(nameof(BindingNotice));
    }
    internal Func<IReadOnlyList<DeviceCard>>? ReadRememberedConnections { get; set; }
    public IReadOnlyList<BoundModeRow> BoundModes { get; private set; } = [];
    public string ConnectionHeading => BoundModes.Count > 1 ? $"已绑定 {BoundModes.Count} 条连接" : "绑定连接";
    public string AddConnectionLabel => fromSuggestion ? "确认绑定" : Selected?.Combined == true ? "继续添加" : "绑定";
    public string SplitLabel => BoundModes.Count > 2 ? "全部解除" : "解除绑定";
    public bool MixedKinds => Selected?.Combined == true && DeviceAssociations.KnownKinds(Selected.Card).Count > 1;
    public string ConnectionHelp => Selected switch
    {
        { Card.NeedsReceiverIdentity: true } => "请先在“诊断”中试读对应的接收器，确认配对设备后再绑定。",
        { Card.AllowsBinding: false } => "此接收器按固定角色区分外设，无法确认独立身份，暂不支持绑定。",
        { Combined: true } => "所有连接共享设置，切换模式后仍生效。",
        _ when pendingReceiver => "未确认的接收器暂不列出。请先打开接收器，在“诊断”中试读对应设备。",
        _ => "先让软件分别识别各连接，无需同时在线。"
    };
    private bool pendingReceiver;
    private readonly ObservableCollection<ConnectionChoice> choices = [];
    public IReadOnlyList<ConnectionChoice> Others => choices;
    public bool CanMerge => Others.Count > 0;
    public bool ShowBindShortcut => !HasSuggestion && CanMerge && Selected is { Combined: false, Card.Active.Error: Failure.Unsupported };
    public bool HasMergeTarget => MergeId != null;
    public ConnectionChoice? Target
    {
        get => MergeId is { } id ? Others.FirstOrDefault(c => c.Id == id) : null;
        // WPF can clear the selection after an ItemsSource change. Only expire the ID
        // when UpdateConnections confirms that neither live nor saved rows contain it.
        set { if (value != null) MergeId = value.Id; }
    }
    public string? MergeId
    {
        get;
        set
        {
            if (field == value) return;
            var other = Others.FirstOrDefault(c => c.Id == value);
            field = other?.Id;
            if (fromSuggestion)
            {
                fromSuggestion = false;
                Raise(nameof(AddConnectionLabel));
            }
            if (field != null) ClearSuggestion();
            KindConfirmed = false;
            UpdateConflict();
            UseOtherSettings = other is { Options.Hidden: false, Options.Paused: false } &&
                !HasKindConflict && Selected is { Combined: false } && Selected.Card.Options == new DeviceSettings(Low: defaults.Low, Critical: defaults.Critical) && CanChooseSettings;
            Raise();
            Raise(nameof(Target));
            Raise(nameof(HasMergeTarget));
            Raise(nameof(CanChooseSettings));
            Raise(nameof(CanBind));
            Raise(nameof(BindingNote));
        }
    }

    public bool CanChooseSettings => Target is { } target && !HasDraft && Selected?.Card.Options != target.Options;
    public bool UseCurrentSettings
    {
        get => !UseOtherSettings;
        set { if (value) UseOtherSettings = false; }
    }
    public bool UseOtherSettings
    {
        get;
        set
        {
            bool use = value && CanChooseSettings;
            if (field == use) return;
            field = use;
            Raise();
            Raise(nameof(UseCurrentSettings));
            Raise(nameof(BindingNote));
        }
    }

    private bool KeepTarget(DeviceCard current, ConnectionChoice other) =>
        UseOtherSettings && CanChooseSettings ||
        !HasDraft && current.Options == other.Options &&
        (!current.CanSplit && other.Combined || fromSuggestion && PreferPeer(current, other.Card) == true);

    public string BindingNote
    {
        get
        {
            if (Selected is not { } row || Target is not { } other) return "";
            bool takeOther = KeepTarget(row.Card, other);
            var source = takeOther ? other.Card : row.Card;
            var keep = source.Options;
            if (!takeOther && HasDraft && CheckDraft(source.Options, out keep) is { } issue)
                return "绑定会保存本页修改。请先检查输入。" + issue.Hint;
            string title = source.Title;
            string link = DeviceRow.LinkName(source.Device.Link);
            var differences = DescribeDifferences(keep, takeOther ? row.Card.Options : other.Options);
            return (HasDraft ? "绑定会一并保存本页修改。\n" : "") +
                $"绑定后共用「{title}」（{link}）的设置。" +
                (differences.Length > 0 ? "\n" + differences + "。" : "") +
                (keep.Hidden && (row.Card.Pinned || other.Card.Pinned) ? "\n隐藏后将取消托盘固定。" : "") +
                "\n电量和历史仍按连接分别记录。";
        }
    }

    private string DescribeDifferences(DeviceSettings keep, DeviceSettings other)
    {
        List<string> details = [];
        if (keep.Alias != other.Alias) details.Add(keep.Alias == null ? "默认名称" : $"别名「{keep.Alias}」");
        if (keep.Hidden != other.Hidden) details.Add(keep.Hidden ? "隐藏设备" : "显示设备");
        if (keep.Paused != other.Paused) details.Add(keep.Paused ? "暂停监控" : "开启监控");
        if (keep.Muted != other.Muted) details.Add(keep.Muted ? "静音" : "不静音");
        if (keep.QuietDischarge != other.QuietDischarge) details.Add(keep.QuietDischarge != null ? "本轮低电静音" : "取消本轮静音");
        if (keep.Low != other.Low) details.Add($"低电 {keep.Low}%");
        if (keep.Critical != other.Critical) details.Add($"紧急 {keep.Critical}%");
        if (keep.ChargeTarget != other.ChargeTarget) details.Add(keep.ChargeTarget switch
        {
            0 => "关闭充电提醒", 100 => "充满提醒", _ => $"充电至 {keep.ChargeTarget}% 提醒"
        });
        if (keep.ShowOnTaskbar != other.ShowOnTaskbar) details.Add(keep.ShowOnTaskbar ? "任务栏显示" : "任务栏不显示");
        if (keep.TaskbarColor != other.TaskbarColor)
            details.Add(keep.TaskbarColor is int rgb ? $"图标 #{rgb:X6}" : "图标自动配色");
        if (keep.Icon != other.Icon) details.Add("图标 " + IconOption.LabelFor(keep.Icon));
        if (keep.DriverUrl != other.DriverUrl) details.Add(keep.DriverUrl == null ? "默认驱动链接" : "自定义驱动链接");
        if (keep.Order != other.Order) details.Add($"顺序 {keep.Order}");
        if (keep.TaskbarRank != other.TaskbarRank) details.Add(keep.TaskbarRank is int index ? $"任务栏顺序 {index + 1}" : "任务栏默认顺序");
        if (keep.SnoozeUntil != other.SnoozeUntil && (keep.SnoozeUntil > renderedAt || other.SnoozeUntil > renderedAt))
            details.Add(keep.SnoozeUntil is { } end && end > renderedAt ? $"延后至 {end.ToLocalTime():HH:mm}" : "不延后提醒");
        return string.Join(" · ", details);
    }

    private BindingConflict? conflict;
    public string KindWarning => conflict == null ? "" :
        $"设备类型不一致。当前为{Kinds(conflict.First)}，所选为{Kinds(conflict.Second)}。请核对型号。";
    private static string Kinds(IReadOnlySet<DeviceKind> kinds) => string.Join("、", kinds.Order().Select(DeviceRow.KindName));
    public bool HasKindConflict => conflict != null;
    public bool CanBind => HasMergeTarget && (!HasKindConflict || KindConfirmed);
    public bool KindConfirmed
    {
        get;
        set
        {
            bool confirmed = value && HasKindConflict;
            if (field == confirmed) return;
            field = confirmed;
            Raise();
            Raise(nameof(CanBind));
        }
    }

    private void UpdateConflict()
    {
        var next = Selected != null && Target is { } target ? DeviceAssociations.GetConflict(Selected.Card, target.Card) : null;
        if (next == null ? conflict == null : next.Matches(conflict)) return;
        conflict = next;
        KindConfirmed = false;
        if (conflict != null) UseOtherSettings = false;
        Raise(nameof(KindWarning));
        Raise(nameof(HasKindConflict));
        Raise(nameof(CanBind));
    }

    private readonly HashSet<string> offeredPairs = new(StringComparer.Ordinal);
    private readonly HashSet<string> existingModes = new(StringComparer.Ordinal);
    private DeviceCard? suggestion;
    private string? suggestedOwner;
    private bool fromSuggestion;

    // Only take this baseline before discovery. Refreshing a dismissal later
    // should not turn every newly discovered mode into a known mode.
    internal void InitializeAssociationPrompts(Preferences settings)
    {
        existingModes.UnionWith(settings.KnownConnections.Keys);
        existingModes.UnionWith(settings.Groups.Keys);
        RefreshAssociationPrompts(settings);
    }

    internal void RefreshAssociationPrompts(Preferences settings)
    {
        offeredPairs.UnionWith(settings.DismissedAssociations);
        if (suggestedOwner != null && suggestion != null &&
            settings.DismissedAssociations.Contains(DeviceAssociations.SuggestionKey(suggestedOwner, suggestion.Id)))
            ClearSuggestion();
        if (HomeAssociation is { } offer && offeredPairs.Contains(offer.Key)) ClearHomeAssociation();
    }

    internal string? SuggestedPeer => Home ? HomeAssociation?.Peer : suggestion?.Id;
    public bool HasSuggestion => suggestion != null;
    public string AssociationHint => suggestion is not { } other ? "" :
        $"{suggestionReason}，可能是同一台外设。\n{AssociationOffer.Describe(other)}";
    private string suggestionReason = "";

    internal bool SelectSuggestedConnection()
    {
        if (suggestion is not { } peer || Selected is not { } selected || suggestedOwner != selected.Id ||
            !Others.Any(choice => choice.Id == peer.Id)) return false;
        MergeId = peer.Id;
        fromSuggestion = true;
        if (CanChooseSettings && !HasKindConflict && PreferPeer(selected.Card, peer) is { } prefer)
            UseOtherSettings = prefer;
        Raise(nameof(BindingNote));
        Raise(nameof(AddConnectionLabel));
        return true;
    }

    private bool? PreferPeer(DeviceCard owner, DeviceCard peer)
    {
        if (owner.CanSplit != peer.CanSplit) return peer.CanSplit;
        bool saved = existingModes.Contains(peer.Id);
        if (saved != existingModes.Contains(owner.Id)) return saved;
        if (owner.Options != peer.Options)
        {
            var standard = new DeviceSettings(Low: defaults.Low, Critical: defaults.Critical);
            if (owner.Options == standard || peer.Options == standard) return owner.Options == standard;
        }
        if (owner.Online != peer.Online) return owner.Online;
        return null;
    }

    internal void ClearSuggestion()
    {
        if (suggestion == null) return;
        suggestion = null;
        suggestedOwner = null;
        Raise(nameof(HasSuggestion)); Raise(nameof(AssociationHint)); Raise(nameof(ShowBindShortcut));
    }

    private void UpdateSuggestion(DeviceCard? owner, DeviceCard[] cards, HashSet<string> candidates)
    {
        var reason = AssociationReason.None;
        var peer = owner is { Options.Hidden: false, Paused: false } ? DeviceAssociations.Suggest(owner, cards, out reason) : null;
        if (peer is not { Options.Hidden: false, Paused: false } || !candidates.Contains(peer.Id)) peer = null;
        if (fromSuggestion && (peer == null || MergeId != peer.Id)) MergeId = null;
        if (owner == null || peer == null || MergeId != null ||
            existingModes.Contains(owner.Id) && existingModes.Contains(peer.Id) && !Recent(owner) && !Recent(peer) ||
            (suggestedOwner != owner.Id || suggestion?.Id != peer.Id) &&
            !offeredPairs.Add(DeviceAssociations.SuggestionKey(owner.Id, peer.Id)))
        {
            ClearSuggestion();
            return;
        }
        suggestedOwner = owner.Id;
        suggestion = peer;
        suggestionReason = AssociationOffer.Explain(reason);
        Raise(nameof(HasSuggestion)); Raise(nameof(AssociationHint));
    }

    // Retain only the last picker snapshot, scoped to the open details page.
    // A battery tick can reorder the home list without changing any match.
    // The monitor still rechecks both owners and conflicts on every bind.
    private Dictionary<string, DeviceCard>? rankedLive;
    private DeviceCard[] rankedHistory = [];
    private string? rankedOwner;

    private static bool SameCandidate(DeviceCard before, DeviceCard after)
    {
        if (ReferenceEquals(before, after)) return true;
        if (before.Id != after.Id || before.Title != after.Title || before.Options != after.Options ||
            before.UndiscoveredChannels != after.UndiscoveredChannels ||
            before.Channels.Count != after.Channels.Count || !SameMode(before.Active, after.Active) ||
            !before.BoundConnections.SequenceEqual(after.BoundConnections) ||
            !before.MissingLinks.SequenceEqual(after.MissingLinks)) return false;
        for (int i = 0; i < before.Channels.Count; i++)
        {
            if (ReferenceEquals(before.Active, before.Channels[i]) && ReferenceEquals(after.Active, after.Channels[i]))
                continue;
            if (!SameMode(before.Channels[i], after.Channels[i])) return false;
        }
        return true;

        static bool SameMode(ChannelView a, ChannelView b) =>
            (a.Last.Count == 0) == (b.Last.Count == 0) && (a.Current.Count == 0) == (b.Current.Count == 0) &&
            DeviceRow.SameChannelState(a, b);
    }

    private bool RefreshPickerReadings(DeviceCard device, IReadOnlyList<DeviceCard> history)
    {
        if (rankedLive == null || CheckingConnection || rankedOwner != device.Id ||
            rankedLive.Count != all.Count || rankedHistory.Length != history.Count) return false;
        for (int i = 0; i < history.Count; i++)
            if (!SameCandidate(rankedHistory[i], history[i])) return false;
        foreach (var row in all)
            if (!rankedLive.TryGetValue(row.Id, out var saved) || !SameCandidate(saved, row.Card)) return false;
        foreach (var row in all) rankedLive[row.Id] = row.Card;
        foreach (var choice in choices)
            if (rankedLive.TryGetValue(choice.Id, out var card)) choice.RefreshReadings(card);
        return true;
    }

    private void UpdateConnections(bool refresh = false)
    {
        var device = Selected?.Card;
        var history = device == null ? [] : ReadRememberedConnections?.Invoke() ?? rememberedConnections;
        if (refresh && device != null && RefreshPickerReadings(device, history)) return;
        rankedLive = null;
        rankedHistory = [];
        rankedOwner = null;
        if (device == null && Others.Count == 0 && BoundModes.Count == 0 && suggestion == null) return;
        var modes = device == null ? [] : BoundModeRow.For(device);
        if (!BoundModes.SequenceEqual(modes))
        {
            BoundModes = modes;
            Raise(nameof(BoundModes));
            Raise(nameof(MixedKinds));
            Raise(nameof(ConnectionHeading));
            Raise(nameof(SplitLabel));
        }
        Raise(nameof(AddConnectionLabel));
        var live = all.Select(r => r.Card).ToDictionary(c => c.Id, StringComparer.Ordinal);
        var cards = device == null ? [] : live.Values.Concat(history)
            .DistinctBy(c => c.Id).ToArray();
        pendingReceiver = cards.Any(c => c.NeedsReceiverIdentity);
        Raise(nameof(ConnectionHelp));
        // Stable order across battery-driven reorders. Keep hidden and unrecognised routes selectable.
        var sorted = device == null ? [] : DeviceAssociations.ExplainCandidates(device, cards);
        var ids = sorted.Select(c => c.Card.Id).ToHashSet(StringComparer.Ordinal);
        var duplicates = sorted.GroupBy(c => c.Card.Title, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Count() > 1)
            .SelectMany(g => g.OrderBy(c => c.Card.Id, StringComparer.Ordinal)
                .Select((c, i) => (c.Card.Id, Label: $"同名 {i + 1}/{g.Count()}")))
            .ToDictionary(c => c.Id, c => c.Label, StringComparer.Ordinal);
        if (device == null || sorted.Count == 0) EndConnectionCheck();
        string? replugged = connectionMatches?.Count == 1 ? connectionMatches.First() : null;
        for (int i = choices.Count - 1; i >= 0; i--)
            if (!ids.Contains(choices[i].Id)) choices.RemoveAt(i);
        var existing = choices.ToDictionary(c => c.Id, StringComparer.Ordinal);
        for (int i = 0; i < sorted.Count; i++)
        {
            var (entry, reason) = sorted[i];
            bool remembered = !live.ContainsKey(entry.Id);
            if (!existing.TryGetValue(entry.Id, out var choice))
                choices.Insert(i, choice = new(entry, remembered));
            else
            {
                choice.Update(entry, remembered);
                if (choices[i] != choice) choices.Move(choices.IndexOf(choice), i);
            }
            choice.SetHint(reason, duplicates.GetValueOrDefault(entry.Id), entry.Id == replugged);
        }
        Raise(nameof(CanCheckConnections)); Raise(nameof(ConnectionCheckText));
        if (Target == null) MergeId = null;
        UpdateSuggestion(device, cards, ids);
        UpdateConflict();
        if (!CanChooseSettings) UseOtherSettings = false;
        Raise(nameof(CanMerge)); Raise(nameof(Target)); Raise(nameof(CanChooseSettings));
        Raise(nameof(BindingNote));
        Raise(nameof(ShowBindShortcut));
        if (device != null && !CheckingConnection)
        {
            rankedLive = live;
            rankedHistory = history.ToArray();
            rankedOwner = device.Id;
        }
    }

    internal ConnectionBinding? PrepareBinding(DeviceCard current)
    {
        if (current.Id != Selected?.Id || Target is not { } other || !current.AllowsBinding || !other.Card.AllowsBinding)
        {
            Message("请选择同一台外设的另一种连接。");
            return null;
        }
        var check = DeviceAssociations.GetConflict(current, other.Card);
        if (check != null && (!KindConfirmed || !check.Matches(conflict)))
        {
            Message("设备类型不一致，请核对后再确认绑定。");
            return null;
        }
        // When adding a third mode from its own card, preserve an existing group's
        // identity even if both sets of options are identical and the switch is hidden.
        var shown = Selected.Card;
        if (KeepTarget(current, other))
            return new(other.Card, shown, other.Options, check, fromSuggestion);
        return TryEdit(current.Options, out var keep) ? new(shown, other.Card, keep, check, fromSuggestion) : null;
    }
}
