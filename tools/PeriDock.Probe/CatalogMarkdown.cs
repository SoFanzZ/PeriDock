using System.Globalization;
using System.Text;
using PeriDock.Adapters.Hid;
using PeriDock.Core;

internal static class CatalogMarkdown
{
    internal static string Generate()
    {
        var rules = HidCatalog.Profiles;
        int direct = rules.Count(p => !p.Preview);
        int automatic = rules.Count(p => p.AutoReadCandidate);
        int listeners = rules.Count(p => p.AutoReadCandidate && HidCatalog.IsListenOnly(p.Protocol));
        int pushes = rules.Count(p => p.AutoReadCandidate && AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Push);
        int activity = rules.Count(p => p.AutoReadCandidate && AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Activity);
        int compX = rules.Count(p => p.AutoReadCandidate && p.Protocol is HidProtocol.CompX or HidProtocol.CompXPower && p.Link == LinkKind.Cable);
        int asus = rules.Count(p => p.AutoReadCandidate && p.Protocol == HidProtocol.RogDirect && p.Link == LinkKind.Cable);
        int radios = rules.Count(p => p.AutoReadCandidate && p.Protocol == HidProtocol.RogDirect &&
            p.Link == LinkKind.Receiver && AutomaticHidPolicy.Trigger(p) == AutomaticReadTrigger.Poll);
        int ninja = rules.Count(p => p.AutoReadCandidate && p.Protocol == HidProtocol.NinjaStatus);
        var builder = new StringBuilder();
        void Line(string value = "") => builder.Append(value).Append('\n');
        Line("# 外设专用 HID 规则");
        Line();
        Line("由 PeriDock.Probe --catalog 离线生成。修改规则后请用 eng/Update-HidCatalog.ps1 更新，不要手工修改本页。");
        Line();
        Line(FormattableString.Invariant($"共 {rules.Count} 条匹配规则，其中 A 级默认读取 {direct} 条，B 级自动读取候选 {automatic} 条，C 级需确认 {rules.Count - direct - automatic} 条。"));
        Line();
        Line(FormattableString.Invariant($"- B 级可关闭。{listeners + pushes} 条可自动监听，其中 {pushes} 条保留手动主动试读。监听时不发送厂商查询。Keychron 3434:D028 仅限明确标为 Keychron M6 8K、单一鼠标且无键盘和手柄的布局。"));
        Line(FormattableString.Invariant($"- {activity} 条无线规则只在对应鼠标或键盘有新活动后查询。来源不明、监控暂停或已使用绑定的有线连接时不会触发。"));
        Line("- 同协议匹配允许不同商品名。无线键鼠需要唯一的对应输入来源。表外的部分 CompX、Bitmouse、Raigor、Semico、VAXEE 与罗技 G 系列候选还需额外证据，不计入表中。");
        Line("- 表格列出代表性接口。部分固件的报告长度、顶层用途或编号不同。厂商通道含多种报告时，只使用能独立核实编号和长度的电量报告。");
        Line("- RapooVt 列出 19 字节主布局，部分固件有 13 或 16 字节只监听布局，13 字节仅限指定型号。");
        Line("- 雷蛇鼠标自动读取只查电量。仅在核实主指针和独立的 91 字节无编号 Feature 后启用。MI00 一般需要 9 字节输入，007A 另支持 14 字节。已核实的 MI01 辅助指针不能触发读取。");
        Line("- 罗技 HID++ 需同时核实短、长报告（10 和 11）。通用 LIGHTSPEED 先询问接收器容量及槽 1 的类型，确认单槽鼠标后才访问外设，读数前后复核身份。Bolt、Unifying 和 Nano 不自动查槽。");
        Line("- 赛睿 Nova 系列仅在独立的 FF00 事件口监听。VGN V98Pro V4 接收器只收电量推送，静默、断开或重连时不补发电量命令。");
        Line("- 新增有线规则需核对独立的状态报告或 Feature。检测到已知的厂商配置进程会暂缓查询。HyperX Haste 2 首次读数和明显跳变需间隔复核。");
        Line(FormattableString.Invariant($"- {compX} 条有线 CompX（报告 ID 08）和 {asus} 条华硕有线键鼠（无编号报告）只发送固定电量请求。迈从 A7 V3 Pro 核对 MI02 Col02 和报告 4D，八位堂 Retro 87 X 分别核对输出 81 和输入 02。"));
        Line(FormattableString.Invariant($"- {radios} 条华硕独立鼠标接收器规则允许自动查询。共享接收器不沿用此权限，只报告档位的鼠标不换算百分比。"));
        Line(FormattableString.Invariant($"- {ninja} 条 NinjaStatus 自动规则仅通过 Feature 05 查询电量，包括部分 Sora V2 8K。表中 Feature 长度为整个集合的最大值，报告 04 仅核对描述符，不读写配置。"));
        Line("- B 级要求名称和接口匹配、Windows 设备容器有效、单一连接且热插拔监听正常。有线候选优先使用有效 Windows 电量。同用途集合有歧义、缺少必要的报告信息或系统属性冲突时不自动启用。");
        Line("- 对注明允许并存的 B 级规则，两个同用途接口还须分别声明不同的独立报告编号。只使用指定长度的电量接口。");
        Line("- C 级由用户确认后尝试，多槽位接收器仅限本次。D 级只识别连接，禁止厂商电量查询，单列在末尾。");
        Line();
        Line("同一个型号可能有多条规则，多个型号也可能共用一条。此处不统计标准蓝牙、系统电量、Windows 手柄电池接口、标准 HID 字段或只识别连接的设备。");
        Line("分级说明桌面端如何开始读取。实际能否读到准确电量取决于固件、接口和连接状态。详见[实测台账](compatibility.md)与[协议依据](protocol-sources.md)。");
        Line();
        Line("**如何理解诊断中的读取方式**");
        Line();
        Line("仅在勾选硬件详情时提供 batteryMethod。以下按连接方式分类，同一协议的有线与接收器路径可能不同。字段表示接口能力，实际读取还需要授权和会话检查。");
        Line();
        var standard = BatteryProtocols.Standard;
        Line($"- `{standard.Method}`（{standard.Name}）只读独立电池字段。档位保留原精度。");
        foreach (var method in rules.GroupBy(p => BatteryProtocols.MethodOf(p.Protocol, p.Link))
            .Where(group => group.Key != BatteryMethod.Unspecified).OrderBy(group => group.Key))
        {
            string paths = string.Join("、", method.Select(p => p.Protocol.ToString()).Distinct().Order(StringComparer.Ordinal));
            string action = method.Key switch
            {
                BatteryMethod.PassiveReport => "监听专用状态报告，不发送查询",
                BatteryMethod.StatusReport => "按已审查的状态报告查询一次",
                BatteryMethod.StatusSequence => "按协议完成必要的身份确认、分步查询或专用会话",
                _ => throw new InvalidOperationException()
            };
            Line($"- `{method.Key}`（{paths}）{action}。");
        }
        Line();
        Line("若硬件详情显示 adapterConflict，多个同级候选无法区分，程序已停止冲突查询。");
        Line();
        Line("**按设备类型统计**");
        Line();
        Line(FormattableString.Invariant($"按 USB VID/PID 去重后共有 {rules.Select(p => (p.Vid, p.Pid)).Distinct().Count()} 组编号。可按 Ctrl+F 查型号或编号。下表按规则计数，同一接收器下的配对槽位不单独计数，不能由此推算硬件覆盖率。"));
        Line();
        Line("| 设备类型 | 有线 | 2.4G | 星闪 | A 默认 | B 自动候选 | C 需确认 | 合计 |");
        Line("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        void Summarize(string name, IEnumerable<HidProfile> items)
        {
            var rows = items.ToArray();
            int wired = rows.Count(p => p.Link == LinkKind.Cable);
            int radio = rows.Count(p => p.Link == LinkKind.Receiver);
            int near = rows.Count(p => p.Link == LinkKind.NearLink);
            int enabled = rows.Count(p => !p.Preview);
            int candidates = rows.Count(p => p.AutoReadCandidate);
            int manual = rows.Length - enabled - candidates;
            Line(FormattableString.Invariant($"| {name} | {wired} | {radio} | {near} | {enabled} | {candidates} | {manual} | {rows.Length} |"));
        }
        foreach (var kind in rules.GroupBy(p => p.Kind).OrderBy(g => g.Key))
            Summarize(kind.Key switch
            {
                DeviceKind.Mouse => "鼠标", DeviceKind.Keyboard => "键盘", DeviceKind.Headset => "耳机",
                DeviceKind.Receiver => "通用接收器", DeviceKind.Gamepad => "手柄", _ => "其他"
            }, kind);
        Summarize("全部规则", rules);
        Line();
        Line("接口按用途页、用途、输入/输出/特征字节数、接口号排列。星号表示该字段不限，0 表示必须没有该方向。加号后列出必须同时存在的辅助集合。多个产品名称满足其中之一即可，匹配不区分大小写。");
        foreach (var group in rules.GroupBy(p => p.Protocol).OrderBy(g => g.Key.ToString(), StringComparer.Ordinal))
        {
            Line();
            Line(FormattableString.Invariant($"## {group.Key}（{group.Count()}）"));
            Line();
            Line("| 型号或系列 | 方式 | VID:PID · 修订 | 产品名称 | 接口条件 | 启用 | 来源 |");
            Line("| --- | --- | --- | --- | --- | --- | --- |");
            foreach (var p in group.OrderBy(v => v.Vid).ThenBy(v => v.Pid).ThenBy(v => v.Model, StringComparer.Ordinal))
            {
                var mode = p.Link switch
                {
                    LinkKind.Cable => "有线", LinkKind.Receiver => "2.4G", LinkKind.NearLink => "星闪",
                    _ => p.Link.ToString()
                };
                if (p.Slots > 1) mode += FormattableString.Invariant($" · {p.Slots} 槽");
                string id = FormattableString.Invariant($"{p.Vid:X4}:{p.Pid:X4}");
                if (p.Revision.HasValue) id += FormattableString.Invariant($" · {p.Revision:X4}");
                var layout = Shape(p.Channel);
                if (p.Protocol is HidProtocol.QuantumUsb or HidProtocol.QuantumRadio) layout += " Feature 88 → IN 86";
                if (p.Protocol == HidProtocol.QuantumLegacy) layout = $"MI{p.Channel.Interface:D2} · GET Feature 68 → 49";
                if (p.Protocol == HidProtocol.CloudFlight) layout = "FF53 或 FF90:0303 · 20/20 · 仅电压";
                else if (p.Protocol == HidProtocol.HoltekMouse) layout += " Feature 00 → IN 00";
                else if (p.Protocol == HidProtocol.Telink) layout += " Feature 51 · 21 字节";
                else if (p.Reports is { } pair) layout += $" OUT {pair.Output:X2} → IN {pair.Input:X2}";
                if (p.Companion != null) layout += " + " + Shape(p.Companion.Value);
                if (p.SecondRole is { } other) layout += " + " + Shape(other);
                var trigger = AutomaticHidPolicy.Trigger(p);
                if (p.AutoReadCandidate && p.Protocol == HidProtocol.HidPlus)
                    layout += p.Link == LinkKind.Cable ? " · 双向 11 和 10" : " · 双向 11 和 10 · 仅单槽鼠标";
                if (p.AutoReadCandidate && p.Protocol == HidProtocol.RazerFeature)
                    layout += " · Feature 00 · 自动仅查电量";
                if (p.AutoReadCandidate && p.Link == LinkKind.Cable)
                    layout += p.Protocol switch
                    {
                        HidProtocol.NuPhy => " · 仅 NuPhy WH80 完整名称及 7 个集合",
                        HidProtocol.VgnBoard when p.Model == "VGN V98 PRO" => " · 自动仅限 VGN V98pro，带空格的旧名称需确认",
                        HidProtocol.VgnBoard or HidProtocol.CounterBoard or HidProtocol.ByV4 => " · 必须同时匹配键盘接口",
                        HidProtocol.Evision => " · 仅 ATK X1 ULTIMATE 或 X1 ULTIMATE，Feature 长度为 0",
                        HidProtocol.Aurora => " · Feature 00 独占 65 字节",
                        HidProtocol.NinjaPower => " · Feature 06 自动仅查电量",
                        HidProtocol.RazerAudio => " · 自动仅查电量，USB 直连",
                        HidProtocol.Haste2 or HidProtocol.Keychron8K or HidProtocol.VgnKc2 => " · 两个方向均须独占报告号",
                        _ => ""
                    };
                if (p.Protocol == HidProtocol.DriverCore) layout += " · 单鼠标，Feature 00 独占 65 字节";
                if (p.AutoReadCandidate && NovaPush.UsesSyncPort(p.Protocol)) layout += " · 仅监听独立 FF00 事件接口";
                if (p.AutoReadCandidate && trigger == AutomaticReadTrigger.Activity)
                    layout += p.Kind == DeviceKind.Keyboard ? " · 键盘 · 仅活动后查询" : " · 仅活动后查询";
                if (p.AutoReadCandidate && trigger == AutomaticReadTrigger.Push)
                    layout += p.Protocol == HidProtocol.Keychron8K ? " · 仅 M6 8K 单鼠标监听" : " · 自动只监听";
                string level = !p.Preview ? "A 默认读取" : !p.AutoReadCandidate ? "C 需确认" :
                    HidCatalog.IsListenOnly(p.Protocol) || trigger == AutomaticReadTrigger.Push ? "B 自动监听" : "B 自动查询";
                var source = p.Source switch
                {
                    "taskbar-family" => "[Taskbar](https://github.com/ferloom/Wireless-Device-Battery-Monitor/tree/v3.1/src/drivers)",
                    "batteryhub-115" => "[BatteryHub](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/tree/v1.1.5/src/drivers)",
                    "halo-211" => "[HaloBattery](https://github.com/HeyOkay/HaloBattery/tree/v2.1.1/src/HaloBattery.Core/Providers)",
                    "drivercore-family" => "[DriverCore](drivercore-beta9.md)",
                    "lunafury" => "[LunaFury](https://mouse.lunafury.games/)",
                    "r5-cable" => "[BatteryHub #14](https://github.com/champion3k/batteryhub-rust/issues/14)",
                    "akitsu" => "[OpenMouse](https://github.com/OpenMouse-Project/mouse-protocol/blob/main/docs/vancer-akitsu.md)",
                    "halo-618" => "[HaloBattery #618](https://github.com/HeyOkay/HaloBattery/issues/618)",
                    "ninja-status" when p.Model == "Sprime PM1" => "[Sprime](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/sprime.cpp)",
                    "ninja-status" => "[Ninjutso](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/v3.1/src/drivers/ninjutso.rs#L191-L251)",
                    "ninja-power" => "[Ninjutso](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/v1.1.5/src/drivers/ninjutso.cpp)",
                "rog-direct" => "[BatteryTray](https://github.com/qu1ncky/BatteryTray/blob/6df64dd78ea3ed1946df2b3115587c4d0e889b13/src/providers/devices/asus.rs#L107-L207)",
                "vigil-pulsar" or "vigil-inphic" or "vigil-hecate" or "vigil-ganss" =>
                    $"[VigilWatt](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/{p.Source[6..]}.md)",
                "vigil-atk" or "vigil-atk-10" => "[VigilWatt ATK](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/atk.md)",
                "vigil-vgn-1" => "[VigilWatt VGN](https://github.com/evren-oct/vigil-watt/blob/299047fa98cc7d48cd32ef05d30d2f36a3e87516/docs/hardware/brands/vgn.md)",
                    _ when p.Source.StartsWith("wdm-", StringComparison.Ordinal) =>
                        $"[#{p.Source[4..]}](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/{p.Source[4..]})",
                    _ => Escape(p.Source)
                };
                string names = p.FamilyMatch || RadioHeadsets.Supports(p.Protocol)
                    ? "同协议匹配" : string.Join(" / ", p.Products.Select(Escape));
                Line($"| {Escape(p.Model)} | {mode} | {id} | {names} | {layout} | {level} | {source} |");
            }
        }
        Line();
        Line("## NuPhy U1 接收器 · 只识别连接");
        Line();
        Line("D 级。19F5:2620 由多个键盘共用。以下名称可用于手动绑定，不代表键盘在线，不能查询电量，也不计入上方规则总数。");
        Line("新增条目要求完整匹配六个接口集合。原 Node 75 LP 保留按名称和设备编号识别的行为。");
        Line();
        Line("| 产品名称 | 显示名称 | 接口记录 |");
        Line("| --- | --- | --- |");
        void Names(IReadOnlyList<NuPhyReceiver.Identity> items)
        {
            foreach (var item in items)
                Line($"| {Escape(item.Product)} | {Escape(item.Model)} | [#{item.Issue}](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/{item.Issue}) |");
        }
        Names(NuPhyReceiver.Known);
        Line();
        Line("## NuPhy 3247 接收器 · 只识别连接");
        Line();
        Line("D 级。19F5:3247 要求完整匹配产品名称和六个接口集合。只用于手动绑定，不读取任何报告。");
        Line();
        Line("| 产品名称 | 显示名称 | 接口记录 |");
        Line("| --- | --- | --- |");
        Names(NuPhyReceiver.Qmk);
        return builder.ToString();
    }

    private static string Escape(string name) => name.Replace("|", "&#124;", StringComparison.Ordinal);
    private static string Size(int? bytes) => bytes?.ToString(CultureInfo.InvariantCulture) ?? "＊";
    private static string Shape(HidShape s) =>
        FormattableString.Invariant($"{s.Page:X4}:{s.Usage:X4} {Size(s.Input)}/{Size(s.Output)}/{Size(s.Feature)} MI{Size(s.Interface)}") +
        (s.AlternateInterface is int mi ? FormattableString.Invariant($" 或 MI{mi}") : "") +
        (s.SiblingBytes is int n ? FormattableString.Invariant($"（允许并存 {n} 字节）") : "") +
        (s.DedicatedReport is byte id ? FormattableString.Invariant($" · 报告 ID {id:X2}") : "");
}
