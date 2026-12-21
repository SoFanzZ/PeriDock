using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using PeriDock.Application;
using PeriDock.Core;

namespace PeriDock.Desktop.ViewModels;

public sealed class ActionCommand(Action<object?> execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute(parameter);
}

public sealed class PanelViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string, string?>? Requested;
    public ICommand Do { get; }
    public ICommand SelectDevice { get; }
    public PanelViewModel()
    {
        Do = new ActionCommand(o => Requested?.Invoke(o as string ?? "", Selected?.Id));
        SelectDevice = new ActionCommand(o => { if (o is DeviceRow row) Open(row.Id); });
    }

    private IReadOnlyList<DeviceRow> all = [];
    public IReadOnlyList<DeviceRow> Rows { get; private set; } = [];
    public IReadOnlyList<DeviceRow> Others => all.Where(r => r.Id != Selected?.Id).ToList();
    public DeviceRow? Selected { get; private set; }
    public bool Home => Selected is null && !SettingsOpen;
    public bool Details => Selected is not null;
    public bool SettingsOpen { get; private set; }
    public bool Manage { get; private set; }
    public bool Empty => Rows.Count == 0 && !Busy;
    public bool Starting => Rows.Count == 0 && Busy;
    public bool Busy { get; private set; } = true;
    public bool Startup { get; set; }
    public bool CustomOrder { get; set; }
    public string SortLabel => CustomOrder ? "自定义顺序" : "电量优先";
    public string Heading => Manage ? "管理设备" : "我的外设";
    public string ManageLabel => Manage ? "返回面板" : "管理设备";
    public string Summary { get; private set; } = "正在检查连接…";
    public string Notice { get; private set; } = "";
    public bool HasNotice => Notice.Length > 0;
    public string Alias { get; set; } = "";
    public string Low { get; set; } = "";
    public string Critical { get; set; } = "";
    public string Order { get; set; } = "";
    public bool Muted { get; set; }
    public bool CanMerge => Others.Count > 0;
    public string? MergeId { get; set; }
    private BatteryHistory? history;
    private DateTimeOffset renderedAt;
    private int partIndex;
    private bool week;
    public bool HistoryEnabled { get; private set; }
    public bool AllowWeek { get; private set; } = true;
    public string RetentionLabel => AllowWeek ? "保留 7 天" : "保留 24 小时";
    public Trend? Chart { get; private set; }
    public bool ShowHistory => Chart != null;
    public string DiagnosticPreview { get; private set; } = "";
    public bool PreviewVisible => DiagnosticPreview.Length > 0;

    public void SetDiagnostic(string value)
    {
        DiagnosticPreview = value;
        Raise(nameof(DiagnosticPreview)); Raise(nameof(PreviewVisible));
    }

    public void SetHistory(BatteryHistory? book, bool enabled, int days)
    {
        history = book;
        HistoryEnabled = enabled;
        AllowWeek = days == 7;
        if (!AllowWeek) week = false;
        Raise(nameof(HistoryEnabled)); Raise(nameof(AllowWeek)); Raise(nameof(RetentionLabel));
        DrawHistory();
    }

    public void ChangeTrend(bool changePart)
    {
        if (changePart) partIndex++;
        else week = AllowWeek && !week;
        DrawHistory();
    }

    private void DrawHistory()
    {
        Chart = HistoryEnabled && Selected != null && history != null
            ? Trend.Create(history, Selected, renderedAt, partIndex, week) : null;
        Raise(nameof(Chart)); Raise(nameof(ShowHistory));
    }

    public string Version { get; } = typeof(PanelViewModel).Assembly.GetName().Version?.ToString(3) ?? "";

    public void Display(IReadOnlyList<DeviceCard> cards, DateTimeOffset now, bool custom)
    {
        renderedAt = now;
        CustomOrder = custom;
        all = cards.Select(c => new DeviceRow(c, now)).ToList();
        if (Selected is { } old) Selected = all.FirstOrDefault(r => r.Id == old.Id);
        UpdateRows();
        DrawHistory();
        Raise(nameof(Selected)); Raise(nameof(CustomOrder)); Raise(nameof(SortLabel));
        Raise(nameof(Home)); Raise(nameof(Details));
    }

    public void Working(bool value)
    {
        Busy = value;
        Raise(nameof(Busy)); Raise(nameof(Empty)); Raise(nameof(Starting));
    }

    private void UpdateRows()
    {
        Rows = Manage ? all : all.Where(r => !r.Hidden &&
            (r.Card.Device.Link != LinkKind.Usb || r.Card.Device.Kind != DeviceKind.Other || r.Card.Options.Alias is not null)).ToArray();
        int connected = Rows.Count(x => x.Online);
        int low = Rows.Count(x => x.IsLow);
        Summary = Manage ? $"共 {Rows.Count} 台  ·  含隐藏及未适配的 USB 设备" :
            $"{Rows.Count} 台设备  ·  {connected} 台已连接" + (low > 0 ? $"  ·  {low} 台低电量" : "");
        Raise(nameof(Rows)); Raise(nameof(Summary)); Raise(nameof(Empty)); Raise(nameof(Starting));
    }

    public void Message(string message)
    {
        Notice = message;
        Raise(nameof(Notice)); Raise(nameof(HasNotice));
    }

    public void Open(string id)
    {
        if (all.FirstOrDefault(r => r.Id == id) is not { } selected) return;
        Selected = selected;
        partIndex = 0;
        SetDiagnostic("");
        DrawHistory();
        SettingsOpen = false;
        var settings = selected.Card.Options;
        Alias = settings.Alias ?? "";
        Low = settings.Low.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Critical = settings.Critical.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Order = settings.Order.ToString(System.Globalization.CultureInfo.CurrentCulture);
        Muted = settings.Muted;
        MergeId = null;
        Message("");
        RaiseAll();
    }

    public bool TryEdit(out DeviceSettings result)
    {
        result = Selected?.Card.Options ?? new();
        if (!int.TryParse(Low, out int low) || !int.TryParse(Critical, out int critical) ||
            !int.TryParse(Order, out int order)) return false;
        result = result with { Low = low, Critical = critical, Order = order, Muted = Muted,
            Alias = string.IsNullOrWhiteSpace(Alias) ? null : Alias.Trim() };
        return result.IsValid;
    }

    public void Navigate(bool settings = false, bool? manage = null)
    {
        Selected = null;
        Chart = null;
        SetDiagnostic("");
        SettingsOpen = settings;
        Manage = manage ?? Manage;
        Message("");
        UpdateRows();
        RaiseAll();
    }

    private void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void RaiseAll() => Raise(string.Empty);
}
