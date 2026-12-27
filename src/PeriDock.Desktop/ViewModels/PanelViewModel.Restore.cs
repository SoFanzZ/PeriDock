using PeriDock.Application.Storage;

namespace PeriDock.Desktop.ViewModels;

public sealed partial class PanelViewModel
{
    internal LocalRestore? LocalPreview { get; private set; }
    internal bool PreviousPoint { get; private set; }
    public bool ShowLocalPreview { get; private set; }
    public string LocalHeading => LocalPreview == null ? "保存本机恢复点" : PreviousPoint ? "回到恢复前" : "恢复本机设置";
    public string LocalAction => LocalPreview == null ? "确认创建" : PreviousPoint ? "确认回退" : "确认恢复";
    public string? LocalSummary { get; private set; }

    internal void ReviewPoint(LocalRestore? point = null, bool previous = false)
    {
        CloseOld();
        RestorePreview = null;
        LocalPreview = point;
        PreviousPoint = previous;
        ShowLocalPreview = true;
        if (point == null)
        {
            LocalSummary = "使用当前保存的设置替换上一次创建的恢复点。包含别名、分组、提醒、驱动网址和显示选项。";
        }
        else
        {
            var names = point.Groups.Select(g => $"{g.Label}  ·  {string.Join(" / ", g.Modes.Select(DeviceRow.LinkName))}");
            LocalSummary = $"{point.Created.ToLocalTime():yyyy-MM-dd HH:mm}  ·  {ThemePalette.For(point.Theme).Name}\n" +
                $"设备偏好 {point.DeviceCount} 项，网址 {point.DriverLinks} 个，暂停监控 {point.Paused} 项。\n" +
                $"替换设备设置。绑定 {point.ReplacedGroups} 组 → {point.Groups.Count} 组。\n" +
                string.Concat(names.Select(x => x + "\n")) +
                "保留电量历史、采集开关和本机读取偏好。结束临时试读，清除临时静音。\n" +
                (previous ? "回退会覆盖之后的设置修改。" : "覆盖前会保存一份回退副本。");
        }
        Raise(nameof(ShowLocalPreview)); Raise(nameof(LocalHeading)); Raise(nameof(LocalAction));
        Raise(nameof(LocalSummary));
    }

    internal void DismissPoint()
    {
        LocalPreview = null;
        LocalSummary = null;
        ShowLocalPreview = PreviousPoint = false;
        Raise(nameof(ShowLocalPreview)); Raise(nameof(LocalSummary));
    }
}
