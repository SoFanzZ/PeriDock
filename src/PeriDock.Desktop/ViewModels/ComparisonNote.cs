using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

// A separate, opt-in text note. No access to live values, settings or history.
public sealed class ComparisonNote(LinkKind link) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string First { get; set => Change(ref field, value); } = "";
    public string Second { get; set => Change(ref field, value); } = "";
    public string OfficialFirst { get; set => Change(ref field, value); } = "";
    public string OfficialSecond { get; set => Change(ref field, value); } = "";
    public string Recovery { get; set => Change(ref field, value); } = "";
    public int Official
    {
        get;
        set
        {
            if (value is < 0 or > 2 || value == field) return;
            field = value;
            if (value == 2) OfficialFirst = OfficialSecond = "";
            Raise();
            Raise(nameof(CanCompare));
            Update();
        }
    }

    public bool CanCompare => Official != 2;
    public string Preview { get; private set; } = "";
    public string Error { get; private set; } = "";
    public bool HasPreview => Preview.Length > 0;
    public bool HasError => Error.Length > 0;

    private void Change(ref string field, string value, [CallerMemberName] string? name = null)
    {
        if (field == value) return;
        field = value ?? "";
        Raise(name);
        Update();
    }

    private void Update()
    {
        Error = "";
        Preview = "";
        var lines = new List<string>();
        if (Official != 0) lines.Add(Official == 1 ? "官方工具可读" : "官方工具不可读");
        if (!Pair("第一次", First, OfficialFirst) || !Pair("第二次", Second, OfficialSecond))
            Error = "电量请填写 0 到 100 的整数，未读到请留空。";
        else if (Recovery.Length > 0)
        {
            if (Number(Recovery, 3600, out int seconds)) lines.Add($"恢复用时约 {seconds} 秒");
            else Error = "恢复用时请填 0 到 3600 秒的整数。";
        }
        if (!HasError && lines.Count > 0)
            Preview = $"手工对照 · {DeviceRow.LinkName(link)}\n" + string.Join("\n", lines);
        Raise(nameof(Error)); Raise(nameof(HasError)); Raise(nameof(Preview)); Raise(nameof(HasPreview));

        bool Pair(string title, string app, string reference)
        {
            if (app.Length == 0 && reference.Length == 0) return true;
            if (!Number(app, 100, out int a) || !Number(reference, 100, out int b)) return false;
            string actual = app.Length == 0 ? "未记录" : $"{a}%";
            string other = reference.Length == 0 ? "未记录" : $"{b}%";
            lines.Add($"{title} · PeriDock {actual}，官方 {other}");
            return true;
        }
    }

    private static bool Number(string text, int limit, out int value)
    {
        value = 0;
        return text.Length == 0 || text.Length <= 4 && text.All(char.IsAsciiDigit) &&
            int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value <= limit;
    }

    private void Raise([CallerMemberName] string? property = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

public sealed partial class PanelViewModel
{
    public ComparisonNote? Comparison { get; private set; }
    public bool Comparing
    {
        get => Comparison != null;
        set
        {
            if (value == Comparing || value && (!InspectDevice || Selected == null)) return;
            Comparison = value ? new(Selected!.Card.Device.Link) : null;
            Raise(nameof(Comparison));
            Raise();
        }
    }

    internal string? VerifiedComparison(DeviceCard current) =>
        InspectDevice && Selected?.SameDiagnosticScope(current) == true && Comparison is { HasPreview: true } note
            ? note.Preview : null;
}
