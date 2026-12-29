using System.Globalization;
using System.Text;
using System.Text.Json;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

// The report intentionally has no product string. This tool can explain interface candidates,
// never authenticate a device or produce a route for a transport.
internal static class ReportInspector
{
    internal const int Limit = 128 * 1024;
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16, AllowDuplicateProperties = false };

    internal static string? Inspect(Stream input)
    {
        try
        {
            var buffer = new byte[Limit + 1];
            int length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length == 0 || length > Limit) return null;
            int offset = buffer.AsSpan(0, length).StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            using var document = JsonDocument.Parse(buffer.AsMemory(offset, length - offset), Options);
            var root = document.RootElement;
            if (root.GetProperty("schema").GetInt32() != 1) return null;
            var link = Only(Only(root, "devices"), "connections");
            var hardware = Only(link, "hardware");
            if (hardware.TryGetProperty("truncated", out var cut) && cut.GetBoolean()) return null;
            var product = hardware.GetProperty("usb").GetString();
            if (product is not { Length: 9 } || product[4] != ':') return null;
            ushort vid = Hex(product[..4]), pid = Hex(product[5..]);
            ushort revision = Hex(hardware.GetProperty("revision").GetString());
            var ports = hardware.GetProperty("collections");
            if (ports.GetArrayLength() is < 1 or > 32) return null;
            var all = new List<HidInterface>(ports.GetArrayLength());
            bool standard = false;
            foreach (var item in ports.EnumerateArray())
            {
                int number = item.TryGetProperty("number", out var mi) ? mi.GetByte() : -1;
                all.Add(new(all.Count.ToString(CultureInfo.InvariantCulture), vid, pid, revision, number,
                    Hex(item.GetProperty("page").GetString()), Hex(item.GetProperty("usage").GetString()),
                    item.GetProperty("inputBytes").GetUInt16(), item.GetProperty("outputBytes").GetUInt16(),
                    item.GetProperty("featureBytes").GetUInt16())
                    { DedicatedReport = item.TryGetProperty("reportId", out var id) ? id.GetByte() : null });
                standard |= item.GetProperty("batteryField").GetBoolean();
            }
            var output = new StringBuilder();
            output.AppendLine(CultureInfo.InvariantCulture, $"USB {vid:X4}:{pid:X4} · REV {revision:X4} · {all.Count} 个集合");
            output.AppendLine(Describe(all, link, standard));
            if (link.TryGetProperty("adapterConflict", out var conflict) && conflict.GetBoolean())
                output.AppendLine("多个同级候选无法区分，已停止冲突查询。");
            if (link.TryGetProperty("readStage", out var stage))
                switch (stage.GetString())
                {
                    case "Selection": output.AppendLine("未找到唯一可用的读取方式。"); break;
                    case "InterfacePath": output.AppendLine("状态接口不匹配，未发出查询。"); break;
                    case "ReportLayout": output.AppendLine("报告布局不匹配，未发出查询。"); break;
                    case "Open": output.AppendLine("未能打开状态接口。"); break;
                    case "Send": output.AppendLine("发送状态查询时失败。"); break;
                    case "Receive": output.AppendLine("读取状态回复时失败。"); break;
                    case "Echo": output.AppendLine("收到查询回显，不能据此判断电量。"); break;
                    case "Decode": output.AppendLine("未通过回复格式或读数校验。"); break;
                    case "Subscription": output.AppendLine("监听期间未取得有效更新。"); break;
                    case "Complete": output.AppendLine("曾接收有效读数，时效请另行核对。"); break;
                }
            if (link.TryGetProperty("batteryMethod", out var method))
                switch (method.GetString())
                {
                    case nameof(BatteryMethod.StandardFeature): output.AppendLine("电池字段独立读取，档位保留原有精度。"); break;
                    case nameof(BatteryMethod.StatusReport): output.AppendLine("支持单次状态查询，仍需核对授权。"); break;
                    case nameof(BatteryMethod.StatusSequence): output.AppendLine("使用专用会话或分步查询，具体步骤由协议决定。"); break;
                    case nameof(BatteryMethod.PassiveReport): output.AppendLine("仅监听专用状态报告，不发送查询。"); break;
                }
            if (standard) output.AppendLine("报告含标准电池字段。仍需检查集合限制、字段范围及实际读数。");
            if (link.TryGetProperty("usbProperty", out var property))
                switch (property.GetString())
                {
                    case "Available": output.AppendLine("报告中 Windows 电池属性可用，请先核对系统读数。"); break;
                    case "Conflicting": output.AppendLine("报告中 Windows 电池属性冲突，不能合并数值。"); break;
                    case "Invalid": output.AppendLine("报告中 Windows 电池属性无效。"); break;
                }
            if (link.TryGetProperty("usbMatch", out var match))
                switch (match.GetString())
                {
                    case "LayoutMismatch": output.AppendLine("导出时未匹配。请另外核对公开的 USB 产品名称和软件版本。"); break;
                    case "Ambiguous": output.AppendLine("导出时存在冲突，请勿尝试其他接口。"); break;
                    case "Preview": output.AppendLine("导出时属于预览适配，请在设备诊断页核对试读权限和结果。"); break;
                }
            return output.Append("离线分析仅比对规格，报告不含产品名称，不能确认真实型号或电量。").ToString();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or
            FormatException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static JsonElement Only(JsonElement element, string name)
    {
        var array = element.GetProperty(name);
        return array.GetArrayLength() == 1 ? array[0] : throw new InvalidDataException();
    }

    private static ushort Hex(string? value) =>
        value?.Length == 4 && ushort.TryParse(value, NumberStyles.AllowHexSpecifier,
            CultureInfo.InvariantCulture, out ushort number) && value.All(char.IsAsciiHexDigit)
            ? number : throw new InvalidDataException();

    private static string Describe(List<HidInterface> ports, JsonElement link, bool standard)
    {
        var first = ports[0];
        if (first is { Vid: 0x19f5, Pid: 0x2620 })
            return first.Revision == 0x0043 && NuPhyReceiver.CompleteLayout(ports)
                ? "NuPhy U1 多款键盘共用此布局。若产品名为 Node 75 LP Dongle，同修订实物查询返回 FF，仅识别接收器。可用蓝牙查看电量。"
                : "NuPhy U1 共享编号。部分型号仅识别接收器。请另行核对产品名及蓝牙读数。";
        if (first is { Vid: 0x19f5, Pid: 0x3247 })
            return "NuPhy 多款接收器共用此编号。已知布局和产品名称可用于识别和手动绑定，不能直接读取键盘电量。请核对蓝牙模式。";
        if (first is { Vid: 0x19f5, Pid: 0x1030 })
            return first.Revision == 0x0028
                ? "若产品名为 Node 75 LP，同修订有线实物未返回电量。请另行核对系统属性和蓝牙读数。"
                : "请核对 NuPhy 有线键盘的型号与修订。不能用接收器的测试结果推断有线电量。";
        var candidates = HidCatalog.Profiles.Where(p => p.Vid == first.Vid && p.Pid == first.Pid).ToArray();
        if (candidates.Length == 0)
        {
            const string unknown = "厂商协议目录未收录此编号。";
            const string next = "请补充品牌、型号及连接方式。";
            bool Flag(string key) => link.TryGetProperty(key, out var value) && value.GetBoolean();
            bool HasCode<T>(string key, out T code) where T : struct, Enum
            {
                code = default;
                return link.TryGetProperty(key, out var value) && Enum.TryParse(value.GetString(), out code) &&
                    Enum.IsDefined(code) && code.ToString() == value.GetString();
            }
            // Exported flags can suppress a hint but never identify a protocol.
            // Prefer a standard battery field or a Windows property if present.
            if (standard || Flag("adapterConflict") || Flag("candidate") || Flag("listenOnly") ||
                Flag("standardBatteryFeature") || Flag("enabled") ||
                link.TryGetProperty("usbProperty", out var property) && property.GetString() is not ("NotUsed" or "Missing") ||
                link.TryGetProperty("usbMatch", out var state) && state.GetString() != "Unknown" ||
                link.TryGetProperty("slotCount", out _) || link.TryGetProperty("slot", out _) ||
                link.TryGetProperty("batteryMethod", out _) || !HasCode("vendor", out Vendor vendor) ||
                !HasCode("category", out DeviceKind kind) || !HasCode("transport", out LinkKind route) ||
                route is not (LinkKind.Usb or LinkKind.Receiver or LinkKind.Cable or LinkKind.NearLink))
                return unknown + next;
            var summary = HidCatalog.CompareUnlisted(ports, kind, route, vendor);
            return unknown + (summary switch
            {
                { Families: > 1 } => $"接口布局与 {summary.Families} 个协议族重叠，不能确定协议。" +
                    (summary.MissingReport ? "部分规则还缺少专属报告编号。" : "") + "请勿尝试其他接口。",
                { MissingReport: true } => "缺少专属报告编号，无法进一步比对。请核对完整的接口描述符。",
                { Label: { } label } => $"同一 VID 下有相似布局（{label}），仅供开发者核对。请确认设备处于正常工作模式。" + next,
                { Families: 1 } => "存在相似布局，但无法确认厂商或设备功能。请核对是否处于固件升级模式。" + next,
                _ => next
            });
        }
        var revisions = candidates.Where(p => p.Revision == null || p.Revision == first.Revision).ToArray();
        if (revisions.Length == 0) return "编号已收录，硬件修订不同。需独立核对固件和接口。";

        // Reuse the exact matcher with compiled public names, not with text from the report.
        var labels = new SortedSet<string>(StringComparer.Ordinal);
        bool conflict = false;
        foreach (var profile in revisions)
        {
            var example = new Endpoint(new("offline", LinkKind.Usb), profile.Products[0],
                DeviceKind.Other, LinkState.Unknown, Interfaces: ports);
            var target = HidCatalog.Match(example, out var match);
            conflict |= match == UsbMatch.Ambiguous;
            if (target != null) labels.Add($"{target.Model} ({target.Protocol})");
        }
        if (labels.Count == 0)
            return conflict ? "接口冲突，无法唯一定位厂商集合。" : "编号存在，接口布局或报告长度不匹配。";
        return "布局候选（仍需核对产品名） · " + string.Join(" / ", labels) +
            (conflict ? "。部分规则存在接口冲突。" : "");
    }
}
