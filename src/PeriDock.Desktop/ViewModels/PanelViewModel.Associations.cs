using System.Windows.Input;
using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

// Each action belongs to the pair the user saw. A stale button must never
// accept or dismiss a replacement suggestion after an inventory change.
public sealed class AssociationOffer
{
    internal string Owner { get; }
    internal string Peer { get; }
    internal string Key { get; }
    public string First { get; }
    public string Second { get; }
    public string Reason { get; }
    public ICommand Review { get; }
    public ICommand Later { get; }
    public ICommand Dismiss { get; }

    internal AssociationOffer(DeviceCard owner, DeviceCard peer, AssociationReason reason,
        Action<AssociationOffer> review, Action<AssociationOffer> later, Action<AssociationOffer> dismiss)
    {
        Owner = owner.Id;
        Peer = peer.Id;
        Key = DeviceAssociations.SuggestionKey(Owner, Peer);
        First = Describe(owner);
        Second = Describe(peer);
        Reason = Explain(reason);
        Review = new ActionCommand(_ => review(this));
        Later = new ActionCommand(_ => later(this));
        Dismiss = new ActionCommand(_ => dismiss(this));
    }

    internal static string Explain(AssociationReason reason) => reason switch
    {
        AssociationReason.PhysicalIdentity => "设备标识相同",
        AssociationReason.KnownModel => "已知型号相同",
        AssociationReason.Model => "同型号刚切换连接",
        _ => "系统关联信息相同"
    };

    internal static string Describe(DeviceCard card)
    {
        var links = card.Channels.Select(c => c.Device.Link).Concat(card.MissingLinks)
            .Concat(card.BoundConnections.Select(c => c.Link))
            .Select(DeviceRow.LinkName).Distinct();
        return string.Join(" / ", links) + "  ·  " + card.Title;
    }
}

public sealed partial class PanelViewModel
{
    public AssociationOffer? HomeAssociation { get; private set; }
    public bool HasHomeAssociation => HomeAssociation != null;
    private Dictionary<string, DeviceCard>? promptSnapshot;
    private IReadOnlyList<DeviceCard> promptHistory = [];

    private static bool Recent(DeviceCard card) => card.Channels.Any(c => c.Device.RecentTransition);

    private void UpdateHomeAssociation()
    {
        // Ordinary battery and clock updates must not wake up the history picker.
        if (!Home || !Grouped || MonitoringPaused || renaming != null ||
            !all.Any(row => Recent(row.Card) && !row.Card.Options.Hidden && !row.Card.Paused))
        {
            ClearHomeAssociation();
            return;
        }
        if (promptSnapshot is { } previous && previous.Count == all.Count &&
            all.All(row => previous.TryGetValue(row.Id, out var before) && SameCandidate(before, row.Card)) &&
            promptHistory.SequenceEqual(rememberedConnections)) return;

        var live = all.ToDictionary(row => row.Id, row => row.Card, StringComparer.Ordinal);
        promptSnapshot = live;
        promptHistory = rememberedConnections;
        var history = ReadRememberedConnections?.Invoke() ?? rememberedConnections;
        var cards = live.Values.Concat(history).DistinctBy(c => c.Id).ToArray();
        foreach (var owner in live.Values.Where(Recent).OrderByDescending(c => c.Online)
                     .ThenBy(c => c.Id, StringComparer.Ordinal))
        {
            if (DeviceAssociations.Suggest(owner, cards, out var reason) is not { } peer ||
                offeredPairs.Contains(DeviceAssociations.SuggestionKey(owner.Id, peer.Id))) continue;
            HomeAssociation = new(owner, peer, reason, ReviewAssociation, DeferAssociation, DismissAssociation);
            Raise(nameof(HomeAssociation));
            Raise(nameof(HasHomeAssociation));
            return;
        }
        HideHomeAssociation();
    }

    private void ClearHomeAssociation()
    {
        promptSnapshot = null;
        promptHistory = [];
        HideHomeAssociation();
    }

    private void HideHomeAssociation()
    {
        if (HomeAssociation == null) return;
        HomeAssociation = null;
        Raise(nameof(HomeAssociation));
        Raise(nameof(HasHomeAssociation));
    }

    private void ReviewAssociation(AssociationOffer offer)
    {
        if (HomeAssociation != offer) return;
        // Open reloads remembered connections. A new duplicate or missing mode
        // must stop preselection even before the monitor checks the final bind.
        Open(offer.Owner, connections: true);
        if (Selected?.Id != offer.Owner || SuggestedPeer != offer.Peer || !SelectSuggestedConnection())
            Message("连接已变化，请重新核对。");
    }

    private void DeferAssociation(AssociationOffer offer)
    {
        if (HomeAssociation != offer) return;
        offeredPairs.Add(offer.Key);
        HideHomeAssociation();
    }

    private void DismissAssociation(AssociationOffer offer)
    {
        if (HomeAssociation == offer) Requested?.Invoke("dismiss-association", offer.Owner);
    }
}
