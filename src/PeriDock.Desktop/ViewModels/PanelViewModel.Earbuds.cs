using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel
{
    private void RefreshEarbudEstimates()
    {
        foreach (var row in all)
        {
            if (row.Card.Active.NearbyEarbuds == null && !row.HasNearbyEstimate) continue;
            var candidate = row.Card.Active.NearbyEarbuds;
            // Include hidden devices and inactive siblings. A nearby radio
            // could correspond to one of them, even if its own battery works.
            if (candidate != null && (MonitoringPaused || all.Any(peer => peer.Card.Channels.Any(c =>
                    c.Discovered && candidate.HasOtherTarget(row.Card.Device, c.Device)))))
                candidate = null;
            row.UpdateNearbyEstimate(candidate);
        }
    }

    // Short-lived, display-only scan. No card, setting, history point or live
    // measurement can be created from the contents of this preview.
    private sealed record EarbudPreview(string Id, ChannelView Channel, CancellationTokenSource Stop);
    private EarbudPreview? earbudPreview;
    public string EarbudResult { get; private set; } = "";
    public bool ShowingEarbuds => EarbudResult.Length > 0;
    public string EarbudAction => earbudPreview == null ? "查看附近广播" : "收起";

    private void PublishEarbuds(string message)
    {
        EarbudResult = message;
        Raise(nameof(EarbudResult));
        Raise(nameof(ShowingEarbuds));
        Raise(nameof(EarbudAction));
    }

    private void CheckEarbudSelection()
    {
        if (earbudPreview is { } current && (Selected is not { CanInspectEarbuds: true } row ||
            row.Id != current.Id || !row.Card.Active.SameConnection(current.Channel) ||
            !row.Card.Device.SameHardware(current.Channel.Device)))
            CloseEarbudPreview();
    }

    internal void CloseEarbudPreview()
    {
        if (earbudPreview is not { } current) return;
        earbudPreview = null;
        current.Stop.Cancel();
        PublishEarbuds("");
    }

    internal async Task InspectEarbudsAsync(DeviceCard card,
        Func<Endpoint, CancellationToken, Task<IReadOnlyList<EarbudSignal>>> inspect, Func<bool>? stillCurrent = null)
    {
        if (earbudPreview != null) { CloseEarbudPreview(); return; }
        if (Selected is not { CanInspectEarbuds: true } row || row.Id != card.Id || !card.Online ||
            !card.Active.SameConnection(row.Card.Active) || !card.Device.SameHardware(row.Card.Device)) return;
        using var stop = new CancellationTokenSource();
        var request = new EarbudPreview(card.Id, card.Active, stop);
        earbudPreview = request;
        PublishEarbuds("正在监听附近的耳机广播，约需 3 秒…");
        try
        {
            string result;
            bool observed = false;
            try
            {
                var readings = await inspect(card.Device, stop.Token);
                result = DescribeEarbuds(readings);
                observed = true;
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                result = DeviceErrors.From(e) switch
                {
                    Failure.Busy => "上次监听刚刚结束，请稍后再试。",
                    Failure.AccessDenied => "Windows 未允许监听。请检查蓝牙及设备访问权限。",
                    _ => "暂时无法监听。请确认蓝牙已开启，稍后再试。"
                };
            }
            CheckEarbudSelection();
            if (!ReferenceEquals(earbudPreview, request) || stillCurrent?.Invoke() == false) return;
            if (observed) Selected?.UpdateNearbyEstimate(null);
            PublishEarbuds(result);
            await Task.Delay(TimeSpan.FromSeconds(20), stop.Token);
        }
        catch (Exception) when (stop.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(earbudPreview, request))
            {
                earbudPreview = null;
                PublishEarbuds("");
            }
        }
    }

    internal static string DescribeEarbuds(IReadOnlyList<EarbudSignal> reports)
    {
        var lines = new List<string>();
        foreach (var item in reports.Take(8))
        {
            var parts = item.Cells.Where(c => c is { Source: Origin.BluetoothAdvert, Percent: >= 0 and <= 100, IsValid: true })
                .Select(c =>
                {
                    string part = c.Position is BatteryPosition.Left or BatteryPosition.Right or BatteryPosition.Case
                        ? DeviceRow.HeadsetName(c.Position) : "电量";
                    string charge = c.Charge == ChargeState.Charging ? " 充电中" : "";
                    return $"{part} {(item.Approximate ? "约" : "")}{c.Percent}%{charge}";
                }).ToArray();
            if (parts.Length == 0) continue;
            lines.Add($"{item.Model} · {(item.Verified ? "地址相符" : "归属未核实")}\n{string.Join("  ·  ", parts)}");
        }
        return lines.Count == 0 ? "未收到有效广播。可把耳机靠近电脑，打开充电盒再试。" :
            string.Join("\n\n", lines) + "\n\n仅供核对，20 秒后清除，不记入历史。";
    }
}
