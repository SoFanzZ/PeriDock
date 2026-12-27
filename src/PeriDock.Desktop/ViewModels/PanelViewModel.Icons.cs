using PeriDock.Application;

namespace PeriDock.Desktop.ViewModels;

public sealed record IconOption(DeviceIcon Value)
{
    public static IReadOnlyList<IconOption> All { get; } = Enum.GetValues<DeviceIcon>().Select(icon => new IconOption(icon)).ToArray();
    public string Glyph => DeviceRow.GlyphFor(Value);
    public string Label => LabelFor(Value);
    public override string ToString() => Label;

    internal static string LabelFor(DeviceIcon icon) => icon switch
    {
        DeviceIcon.Mouse => "鼠标",
        DeviceIcon.Keyboard => "键盘",
        DeviceIcon.Headset => "头戴耳机",
        DeviceIcon.Earbuds => "入耳耳机",
        DeviceIcon.Gamepad => "手柄",
        DeviceIcon.Speaker => "音箱",
        DeviceIcon.Receiver => "接收器",
        _ => "自动图标"
    };
}

public sealed partial class PanelViewModel
{
    internal event Action<string, DeviceIcon>? IconChanged;
    internal void RejectCapacity(string? id)
    {
        all.FirstOrDefault(r => r.Id == id)?.RestoreAppearance();
        Raise(nameof(SelectedIcon));
        Message("设备设置或绑定数量已达上限，本次修改未保存。已有设置仍可修改。");
    }

    public DeviceIcon? SelectedIcon
    {
        get => Selected?.Card.Options.Icon;
        set
        {
            if (value is { } icon && Enum.IsDefined(icon) && Selected is { } row && icon != row.Card.Options.Icon)
                IconChanged?.Invoke(row.Id, icon);
        }
    }
}
