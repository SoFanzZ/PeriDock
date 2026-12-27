using System.Text;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel
{
    internal IUsbSearch? UsbSearch { get; set; }
    private IReadOnlySet<string>? usbMatches;
    private IReadOnlySet<string>? connectionMatches;
    public bool CheckingConnection => connectionMatches != null;
    public bool CanCheckConnections => UsbSearch != null && CanMerge &&
        (CheckingConnection || Others.Any(o => o.Card.Channels.Any(c =>
            c.Device.Link is LinkKind.Cable or LinkKind.Receiver or LinkKind.NearLink or LinkKind.Usb)));
    public string ConnectionCheckButton => CheckingConnection ? "结束核对" : "拔插核对";
    public string ConnectionCheckText => connectionMatches?.Count switch
    {
        0 => "只拔插要核对的 USB 线或接收器。等列表更新后，在下方选择刚插入的一项。",
        1 when Others.FirstOrDefault(o => o.Reconnected) is { } other =>
            $"刚插入 · {other.Title}（{other.Link}）。请在列表中手动选择。",
        1 => "变化的连接不在候选中。请检查是否已绑定。",
        > 1 => "有多项发生变化。请结束核对，重新只拔插一只接收器。",
        _ => ""
    };

    internal void ToggleConnectionCheck()
    {
        if (!Details || !CanCheckConnections) return;
        if (CheckingConnection) EndConnectionCheck();
        else
        {
            if (!CanRefresh || UsbSearch?.BeginUsbSearch() != true)
            {
                Message("暂时无法核对 USB。请等刷新结束后重试。");
                return;
            }
            MergeId = null;
            connectionMatches = new HashSet<string>();
            Raise(nameof(CheckingConnection)); Raise(nameof(ConnectionCheckButton));
        }
        UpdateConnections();
    }

    private void EndConnectionCheck()
    {
        if (!CheckingConnection) return;
        UsbSearch?.EndUsbSearch();
        connectionMatches = null;
        Raise(nameof(CheckingConnection)); Raise(nameof(ConnectionCheckButton)); Raise(nameof(ConnectionCheckText));
    }
    internal bool FindingUsb => usbMatches != null;
    public string UsbButtonLabel => FindingUsb ? "结束查找" : "查找 USB";
    public string UsbButtonHint => FindingUsb ? "显示全部设备 (Esc)" : "通过插拔数据线或接收器查找对应卡片";
    public bool CanFindUsb => Home && Manage && !Searching && renaming == null &&
                              (FindingUsb || CanRefresh && UsbSearch != null);

    internal void ToggleUsbSearch()
    {
        if (ShowDiscoveryActions && CanRefresh && UsbSearch != null) Navigate(manage: true);
        if (!CanFindUsb) return;
        if (FindingUsb) { EndUsbSearch(); return; }
        if (UsbSearch?.BeginUsbSearch() != true)
        {
            Message("暂时无法查找 USB。请等刷新结束后重试。");
            return;
        }
        usbMatches = new HashSet<string>();
        Message("");
        RaiseUsbSearch();
        UpdateRows();
    }

    internal void EndUsbSearch()
    {
        if (CheckingConnection)
        {
            EndConnectionCheck();
            UpdateConnections();
        }
        if (!FindingUsb) return;
        UsbSearch?.EndUsbSearch();
        usbMatches = null;
        RaiseUsbSearch();
        UpdateRows();
    }

    private void RaiseUsbSearch()
    {
        Raise(nameof(UsbButtonLabel)); Raise(nameof(UsbButtonHint)); Raise(nameof(CanFindUsb));
    }

    private string searchText = "";
    private string[] terms = [];
    public bool Searching { get; private set; }
    public bool ShowHeading => !Searching;
    public bool ShowSearchButton => Home && !Searching && renaming == null;
    public bool Grouped => !Manage && !Searching;
    public bool HasSearchText => searchText.Length != 0;
    public string SearchText
    {
        get => searchText;
        set
        {
            if (!Searching || searchText == value) return;
            searchText = value;
            terms = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(SearchTerm).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            Raise();
            Raise(nameof(HasSearchText));
            UpdateRows();
        }
    }

    internal bool BeginSearch()
    {
        if (!Home || renaming != null || reordering != null) return false;
        EndUsbSearch();
        if (!Searching)
        {
            Searching = true;
            UpdateRows();
            RaiseSearch();
        }
        return true;
    }

    internal void EndSearch()
    {
        if (!Searching || !CanLeaveRename()) return;
        ResetSearch();
        UpdateRows();
        RaiseSearch();
    }

    private void ResetSearch()
    {
        Searching = false;
        searchText = "";
        terms = [];
    }

    private void RaiseSearch()
    {
        Raise(nameof(Searching)); Raise(nameof(ShowHeading)); Raise(nameof(ShowSearchButton));
        Raise(nameof(Grouped)); Raise(nameof(Sections)); Raise(nameof(SearchText)); Raise(nameof(HasSearchText));
    }

    private static void AppendCompact(StringBuilder result, string value)
    {
        foreach (var c in value)
        {
            var normalized = c is >= '！' and <= '～' ? (char)(c - 0xFEE0) : c;
            if (normalized is '-' or '_' or '·' or '|' || char.IsWhiteSpace(c)) continue;
            result.Append(normalized);
        }
    }

    // Accept a hardware ID from Device Manager, including the optional revision.
    // Never expand a device instance path or use a serial number as a search key.
    private static string SearchTerm(string value)
    {
        var result = new StringBuilder(value.Length);
        AppendCompact(result, value);
        string compact = result.ToString();
        var id = compact.AsSpan();
        if (id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase) ||
            id.StartsWith(@"HID\", StringComparison.OrdinalIgnoreCase)) id = id[4..];
        // Compact removed underscores, leaving VIDhhhh&PIDhhhh followed by
        // optional &REV_ or collection qualifiers.
        if (id.Length >= 15 && (id.Length == 15 || id[15] == '&') && !id.Contains('\\') &&
            id.StartsWith("VID", StringComparison.OrdinalIgnoreCase) &&
            id[7..].StartsWith("&PID", StringComparison.OrdinalIgnoreCase) &&
            IsHex(id[3..7]) && IsHex(id[11..15]))
            return $"{id[3..7]}:{id[11..15]}";
        return compact;

        static bool IsHex(ReadOnlySpan<char> digits)
        {
            foreach (char c in digits)
                if (!char.IsAsciiHexDigit(c)) return false;
            return true;
        }
    }

    // Filter the existing snapshot only. No scan, matching against private IDs or
    // automatic association by product.
    private bool MatchesSearch(DeviceRow row)
    {
        if (terms.Length == 0 || row == renaming) return true;
        var card = row.Card;
        var text = new StringBuilder(120);
        void Field(string? s)
        {
            if (!string.IsNullOrWhiteSpace(s)) AppendCompact(text.Append('|'), s);
        }
        void Link(LinkKind link)
        {
            Field(DeviceRow.LinkName(link));
            Field(link switch
            {
                LinkKind.BluetoothLE => "BLE Bluetooth",
                LinkKind.Bluetooth => "Bluetooth",
                LinkKind.Cable or LinkKind.GamepadWired => "USB",
                LinkKind.Receiver => "接收器",
                _ => null
            });
        }
        Field(row.Title);
        Field(row.Kind);
        if (card.Device.Kind != DeviceKind.Other) Field(card.Device.Kind.ToString());
        if (card.Options.Icon != DeviceIcon.Automatic) Field(row.IconLabel);
        Field(row.Status);
        Field(row.Paused ? "已暂停" : row.Online ? "在线 已连接" :
            row.Unconfirmed ? "待确认 状态未知" : "离线 未连接");
        if (card.PanelGroup == PanelGroup.Hidden) Field("隐藏");
        // The caption describes the lowest cell. A different ear may need
        // attention even while that cell is charging.
        if (row.IsLow) Field("低电量");
        if (row.IsCritical) Field("电量紧急");
        if (row.AnyCharging) Field("充电中");
        for (int i = 0; i < row.Parts.Count; i++)
        {
            var part = row.Parts[i];
            Field(part.Name);
            Field(part.Charge);
        }
        if (row.ShowOnTaskbar) Field("任务栏");
        foreach (var channel in card.Channels)
        {
            Field(channel.Device.Name);
            Field(channel.Device.Label);
            if (channel.Device.Vendor != Vendor.Other) Field(channel.Device.Vendor.ToString());
            if (DeviceRow.UsbModel(channel.Device) is { } product)
                text.Append('|').Append(product).Append("|VID").Append(product, 0, 4).Append("|PID").Append(product, 5, 4);
            Link(channel.Device.Link);
        }
        foreach (var missing in card.MissingLinks) Link(missing);
        // The binding list already exposes these catalogue labels. Keep the
        // same search terms after a restart without indexing private IDs.
        foreach (var member in card.BoundConnections) Field(member.Model);
        var index = text.ToString();
        return terms.All(t => index.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
}
