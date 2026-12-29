using PeriDock.Application;
using PeriDock.Application.Services;
using PeriDock.Core;
using PeriDock.Windows;

namespace PeriDock.Desktop.ViewModels;

// Display-only. No matching or driver decision may depend on the sample ledger.
public sealed record ConnectionCheck(string Link, string Model, string State, string Battery,
    string Charging, string Evidence, string? Hardware)
{
    public string Support { get; init; } = "待重连";

    internal static IReadOnlyList<ConnectionCheck> For(DeviceCard card)
    {
        if (card.BoundConnections.Count == 0)
            return card.Channels.Select(c => Describe(c, DeviceRow.LinkName(c.Device.Link),
                c.Device.Label ?? c.Device.Name)).ToArray();

        var channels = card.Channels.ToDictionary(c => c.Device.Id, StringComparer.Ordinal);
        var members = card.BoundConnections.ToDictionary(c => c.Id, StringComparer.Ordinal);
        return BoundModeRow.For(card).Select(mode => channels.TryGetValue(mode.Id, out var c)
            ? Describe(c, mode.Name, mode.Model)
            : new ConnectionCheck(mode.Name, mode.Model, "未发现", "待重新连接", "未知",
                members[mode.Id].PreviouslyRead ? "本机曾读到电量" : "仅有绑定记录", null)).ToArray();
    }

    private static ConnectionCheck Describe(ChannelView channel, string link, string model)
    {
        var device = channel.Device;
        bool offline = channel.State == LinkState.Offline || channel.Error == Failure.Disconnected;
        bool ready = channel is { Discovered: true, Paused: false, BusReleased: false, State: LinkState.Online, Error: Failure.None };
        var current = ready ? channel.Current.Where(c => c is { EvidenceAt: not null, Value.IsValid: true }).ToArray() : [];
        string state = channel switch
        {
            { BusReleased: true } => "已让出接口",
            { Paused: true } => "已暂停",
            _ when offline => "未连接",
            { Discovered: false } => "未发现",
            { ActivityProblem: not ActivityIssue.None, Current.Count: 0 } => DeviceRow.ChannelStatus(channel) ?? "待确认",
            { WaitingForActivity: true } => "等待活动",
            { ExpiredReceiver: true } => "状态待确认",
            { Error: Failure.Busy, ReadStage: ReadStage.SoftwareConflict } => "软件冲突",
            { Error: Failure.Busy } => "接口被占用",
            { State: LinkState.Online } => "已连接",
            { Device.Link: LinkKind.Receiver, Error: Failure.Unsupported } => "仅识别接收器",
            _ => "待确认"
        };
        string battery = current.Any(c => c.Value.Percent != null) ? "已读到百分比" :
            current.Any(c => c.Value.Tier != null) ? "仅档位" :
            current.Any(c => c.Value.ChargeOnly) ? "仅充电状态" :
            current.Length > 0 ? "仅电压" : channel switch
            {
                { Paused: true } or { BusReleased: true } => "暂停读取",
                { Error: Failure.Cached } => "等待系统更新",
                { Error: Failure.Unsupported } => "暂不可读",
                { Discovered: false } or { State: LinkState.Offline } => "待重新连接",
                { WaitingAfterCharge: true } or { Stale: true } => "等待新读数",
                { ReadingMode: ReadingMode.Protected or ReadingMode.Disabled, PreviewEnabled: false } => "已停用",
                { ReadingMode: ReadingMode.Automatic or ReadingMode.Remembered, PreviewEnabled: false } => "等待读取",
                { Device.ListenOnly: true, PreviewEnabled: true } => "等待上报",
                { Device.ListenOnly: true } => "可监听",
                { Device.PreviewProtocol: true, PreviewEnabled: false } => "可试读",
                _ => "待确认"
            };
        string charging = current.Length == 0 ? "未知" :
            current.All(c => c.Value.Charge != ChargeState.Unknown) ? "已上报" :
            current.Any(c => c.Value.Charge != ChargeState.Unknown) ? "部分上报" : "未上报";
        string? hardware = HardwareSamples.RevisionOf(device);
        var blocked = false;
        string evidence = current.Length > 0 ? DeviceRow.SourceName(current[0].Value.Source) :
            channel.Last.Any(c => c is { Value: { IsValid: true, Percent: not null }, EvidenceAt: not null })
                ? "本机曾读到电量" : SampleEvidence(device, out blocked);
        // A locally observed value never promotes a whole model to verified.
        string support = current.Length > 0 ? "当前可读" :
            blocked ? "历史样本" :
            device.UsbMatch is UsbMatch.Ambiguous or UsbMatch.LayoutMismatch ? "需核对" :
            device.UsbMatch == UsbMatch.IdentificationOnly ? "仅识别" :
            device.PreviewProtocol && (channel.ReadingMode != ReadingMode.Manual || channel.PreviewEnabled)
                ? DeviceRow.ReadingLabel(channel) :
            device.ListenOnly ? "仅监听" :
            device.PreviewProtocol ? "手动试读" :
            channel.Error == Failure.Unsupported ? "暂无协议" :
            offline || !channel.Discovered ? "待重连" : "自动读取";
        return new(link, model, state, battery, charging, evidence, hardware) { Support = support };
    }

    private static string SampleEvidence(Endpoint device, out bool blocked)
    {
        var result = WindowsPlatform.ReferenceSample(device);
        blocked = result == SampleOutcome.Blocked;
        if (blocked) return "同修订实测受阻";
        if (result == SampleOutcome.PreviouslyRead)
            return device.Link == LinkKind.Receiver ? "同修订接收器曾可读" : "同修订组合曾可读";
        return device.UsbMatch switch
        {
            UsbMatch.IdentificationOnly => "仅识别型号",
            UsbMatch.Ambiguous => "多个候选接口",
            UsbMatch.LayoutMismatch => "接口规格不符",
            UsbMatch.Preview or UsbMatch.VerifiedPath => "仅匹配规则",
            _ when device.StandardBatteryPreview => "声明标准电池字段",
            _ => "暂无读数记录"
        };
    }
}
