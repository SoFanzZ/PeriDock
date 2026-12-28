using System.Text.Json;
using System.Text.Json.Serialization;
using PeriDock.Application;
using PeriDock.Application.Services.Extensions;
using PeriDock.Core;

// Developer-only, synthetic frames. No Windows discovery or data directory.
internal static class WidgetSample
{
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    internal static int Run(TextWriter output)
    {
        var clock = TimeProvider.System;
        var now = clock.GetUtcNow();
        var device = new Endpoint(new("fixture-only", LinkKind.BluetoothLE), "Synthetic keyboard",
            DeviceKind.Keyboard, LinkState.Online);
        var sample = new RecordedCell(new(Cell.Main, 64, null, Origin.Gatt, now, now, ChargeState.Discharging), now);
        var channel = new ChannelView(device, LinkState.Online, Failure.None, [sample], [sample], false)
            { TransportSession = 1, PreviewSession = 2 };
        var card = DeviceLayout.Cards([channel], new()).Single();
        var identity = new WidgetIdentity("example-lab", "sample-gauge", 1, 1, 1);
        var grant = new WidgetGrant(identity, WidgetFields.Level | WidgetFields.Charge,
            TimeSpan.FromMinutes(1), card, clock);
        using var subscription = WidgetSubscription.Open(identity, grant, card);
        if (subscription == null) return 2;
        subscription.Publish(1, new(now, [card], ListOrder.Custom, 7));
        if (!subscription.TryTake(out var first)) return 2;
        output.WriteLine(JsonSerializer.Serialize(first, Format));
        subscription.DeliveryCompleted(first, true);
        subscription.Publish(2, new(now, [], ListOrder.Custom, 7));
        if (!subscription.TryTake(out var last)) return 2;
        output.WriteLine(JsonSerializer.Serialize(last, Format));
        return 0;
    }
}
