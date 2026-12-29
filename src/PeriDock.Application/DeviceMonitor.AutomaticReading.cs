using System.Security.Cryptography;
using System.Text.Json;
using PeriDock.Core;

namespace PeriDock.Application;

public sealed partial class DeviceMonitor
{
    private bool readingInventoryReady;
    private int watchGeneration;

    // Only a reviewed single-slot mouse may request a receiver-local capacity
    // check. A slot number alone does not prove that it contains a mouse.
    private static bool SingleMouseSlot(Endpoint device) => device is
        { PreviewProtocol: true, AutoReadCandidate: true, AutomaticTrigger: AutomaticReadTrigger.Activity,
          Kind: DeviceKind.Mouse or DeviceKind.Receiver, Link: LinkKind.Receiver, Key.Slot: 1,
          BatteryProtocol: "HidPlus", ReceiverSlots: 1, FixedReceiverRoles: false, PollSensitive: false };

    // Opt-out and protection belong to the USB connection. Samples, history
    // and bindings still belong to the independently verified child.
    private static string ReadingId(Endpoint device) =>
        SingleMouseSlot(device) && device.Key.Child != null ? (device.Key with { Child = null }).Id : device.Id;

    // Permissions are scoped to one Windows connection. Display names, card ownership and
    // connection binding can never authorize a sibling. Tools without a watcher stay manual.
    private static string? Fingerprint(Endpoint device)
    {
        if (device is not { PreviewProtocol: true, BatteryProtocol.Length: > 0,
                Interfaces: { Count: > 0 } ports, FixedReceiverRoles: false,
                ContainerHint.Length: 32, SystemPercent: null } ||
            device.ReceiverSlots != 0 && !SingleMouseSlot(device) ||
            !device.ContainerHint.All(char.IsAsciiHexDigitUpper) || !ReadingChoice.ValidChannel(ReadingId(device)) ||
            (device.StandardBatteryPreview ? device.UsbMatch != UsbMatch.Unknown : device.UsbMatch != UsbMatch.Preview))
            return null;

        var first = ports[0];
        if (ports.Any(p => p.Vid != first.Vid || p.Pid != first.Pid || p.Revision != first.Revision)) return null;
        // Ignore enumeration order and handles. Include report metadata explicitly since it
        // is deliberately excluded from diagnostic JSON. Only the digest is persisted.
        var layout = ports.Select(p => JsonSerializer.Serialize(new
        {
            p.Vid, p.Pid, p.Revision, p.Interface, p.Page, p.Usage, p.InputLength,
            p.OutputLength, p.FeatureLength, p.DedicatedReport, p.BatteryFeature
        }) + (device.StandardBatteryPreview && p.BatteryProductKey != null
            ? "/product/" + p.BatteryProductKey : "") +
            (p.DirectionalReports is { } ids ? $"/reports/{ids.Output:X2}/{ids.Input:X2}" : "") +
            (p.SharedReports is { } shared ? $"/shared/{shared.Output:X2}/{shared.Input:X2}" : "") +
            (p.StatusBusKey != null ? "/status/" + p.StatusBusKey : "") +
            (p.CollectionNumber is byte collection ? $"/collection/{collection:X2}" : "") +
            (p.UnnumberedFeature ? "/feature/00" : "") +
            (p.PointerReport is byte pointer ? $"/pointer/{pointer:X2}" : "")).Order(StringComparer.Ordinal);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            Scope = device is { AutoReadCandidate: true, AutomaticTrigger: not AutomaticReadTrigger.Poll }
                ? $"PeriDock/reading/v1/{device.AutomaticTrigger}" : "PeriDock/reading/v1",
            Id = ReadingId(device), device.ContainerHint, device.Name, device.Label,
            device.BatteryProtocol, device.Vendor, device.Kind, device.ListenOnly, device.StandardBatteryPreview,
            device.AutoReadCandidate, device.ConfirmedIdentity, device.PollSensitive, Layout = layout
        });
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private bool CanRemember(Route route) => route.Present && route.ReadingFingerprint != null &&
        route.Mode is not (ReadingMode.Remembered or ReadingMode.Automatic) &&
        Preferences.HasRoom(preferences.ReadingChoices, ReadingId(route.Device));

    // The new cable paths use one battery operation and share a refresh
    // cooldown. Older cable protocols retain their existing recovery policy.
    private static bool ReviewedStatusCable(Endpoint device) =>
        device is { Link: LinkKind.Cable, AutoReadCandidate: true, ListenOnly: false, BatteryProtocol:
            "Aerox" or "RazerAudio" or "NinjaPower" or "Aurora" or "DriverCore" or "Evision" or "VgnKc2" or
            "VgnBoard" or "CounterBoard" or "ByV4" or "NuPhy" or "Keychron8K" or "Pulsefire" or "Haste2" };

    // Only reuse a choice when the entire previously visible connection matches.
    // Reconstruct the exact earlier schema, including the old audio sensitivity.
    // No previously slotted receiver could have such a grant.
    private static bool MatchesPreviousGrant(Endpoint device, string stamp)
    {
        if (device is not { AutoReadCandidate: true, ListenOnly: false, PollSensitive: false,
                ReceiverSlots: 0, FixedReceiverRoles: false, Interfaces: { } ports }) return false;
        var prior = device with { AutoReadCandidate = false };
        if (device.BatteryProtocol is "RazerFeature" or "HidPlus")
        {
            prior = prior with { Interfaces = ports.Select(p => p with
            {
                DedicatedReport = null, PointerReport = null, CollectionNumber = null, UnnumberedFeature = false
            }).ToArray() };
        }
        else if (ReviewedStatusCable(device))
        {
            prior = prior with
            {
                PollSensitive = device.BatteryProtocol == "RazerAudio",
                Interfaces = ports.Select(p => p with { DedicatedReport = null, DirectionalReports = null }).ToArray()
            };
        }
        else if (device.Link != LinkKind.Receiver) return false;
        return stamp == Fingerprint(prior);
    }

    private bool ReadingReady(Route route) => readingInventoryReady && automaticReadReady?.Invoke() == true &&
        UsbError == Failure.None && route.Device.DiscoveryError == Failure.None &&
        route.Device.Connection is LinkState.Online or LinkState.Unknown;

    private ReadingMode SavedMode(Route route)
    {
        if (route.ReadingFingerprint == null) return ReadingMode.Manual;
        if (!preferences.ReadingChoices.TryGetValue(ReadingId(route.Device), out var choice))
            return ReadingMode.Manual;
        if (choice.Protected || choice.Fingerprint != route.ReadingFingerprint) return ReadingMode.Protected;
        return choice.Enabled ? ReadingMode.Remembered : ReadingMode.Disabled;
    }

    // A catalogue upgrade can change a single HID bus from USB to cable or
    // receiver without a settings migration (e.g. when it already has history).
    // Only the exact bus is relevant. Never infer consent from another class.
    private bool ProtectPreviousClass(Endpoint device, string stamp)
    {
        var choices = preferences.ReadingChoices;
        if (choices.Count == 0) return false;
        string id = ReadingId(device);
        bool known = false;
        List<string>? retire = null;
        foreach (var (channel, choice) in choices)
        {
            if (channel == id || !channel.StartsWith(device.BusId, StringComparison.Ordinal) ||
                !ChannelKey.TryParse(channel, out var prior) || prior.Instance != device.BusId ||
                prior.Link == device.Link) continue;
            known = true;
            if (choice.Enabled) (retire ??= []).Add(channel);
        }
        if (retire != null)
            foreach (var channel in retire)
                choices[channel] = choices[channel] with { Enabled = false, Protected = true };
        if (!known || choices.ContainsKey(id) || !Preferences.HasRoom(choices, id)) return retire != null;
        choices[id] = new(stamp, false) { Protected = true };
        return true;
    }

    // Called only under sync following a successful, current inventory. Never restore an
    // authorization in response to a button, timer or resume using the old USB snapshot.
    private bool ReconcileReading(Route route, bool replaced)
    {
        var device = route.Device;
        if (automaticReadReady == null) return false;
        var previous = route.ReadingFingerprint;
        if (replaced)
        {
            route.ReadingFingerprint = Fingerprint(device);
            if (previous != route.ReadingFingerprint) route.ReadingErrors = 0;
            route.Mode = SavedMode(route);
        }
        if (!device.PreviewProtocol) return false;
        var stamp = route.ReadingFingerprint;
        bool save = false;
        if (replaced && stamp != null)
        {
            save = ProtectPreviousClass(device, stamp);
            if (save) route.Mode = SavedMode(route);
            var readingId = ReadingId(device);
            var choice = preferences.ReadingChoices.GetValueOrDefault(readingId);
            if (choice is { Protected: false } && choice.Fingerprint != stamp &&
                MatchesPreviousGrant(device, choice.Fingerprint))
            {
                choice = choice with { Fingerprint = stamp };
                preferences.ReadingChoices[readingId] = choice;
                route.Mode = SavedMode(route);
                save = true;
            }
            // Retire an obsolete grant even if the old layout later reappears.
            if ((choice?.Fingerprint ?? previous) is { } old && old != stamp &&
                (choice != null || device.AutoReadCandidate) && Preferences.HasRoom(preferences.ReadingChoices, readingId))
            {
                preferences.ReadingChoices[readingId] = new(stamp, false) { Protected = true };
                route.Mode = ReadingMode.Protected;
                save = true;
            }
        }
        if (!ReadingReady(route))
        {
            if (route.PreviewEnabled)
            {
                route.StopTrial(PreviewStop.Watcher);
                Invalidate(route, LinkState.Unknown, Failure.PreviewDisabled);
            }
            return save;
        }
        if (stamp == null || route.PreviewEnabled) return save;
        route.Mode = SavedMode(route);
        if (Paused(route) || route.Mode is ReadingMode.Disabled or ReadingMode.Protected) return save;
        if (route.Mode != ReadingMode.Remembered)
        {
            if (!preferences.AutomaticReading || !device.AutoReadCandidate ||
                !Preferences.HasRoom(preferences.ReadingChoices, ReadingId(device))) return save;
            route.Mode = ReadingMode.Automatic;
        }
        route.PreviewEnabled = true;
        route.InterruptedBy = PreviewStop.None;
        route.Session.ExpirePreview();
        route.Poll = default;
        return save;
    }

    public void SetAutomaticReading(bool value)
    {
        lock (sync)
        {
            if (disposed || preferences.AutomaticReading == value) return;
            if (value) preferences = preferences with { AutomaticReading = true };
            else StopAutomaticReading();
            Save();
        }
        PublishChange();
    }

    private void StopAutomaticReading()
    {
        preferences = preferences with { AutomaticReading = false };
        foreach (var route in routes.Values)
        {
            if (route.Mode != ReadingMode.Automatic) continue;
            route.Mode = ReadingMode.Manual;
            route.StopTrial(PreviewStop.None);
            Invalidate(route, LinkState.Unknown, Failure.PreviewDisabled);
        }
    }

    private bool ApplyReadingChoice(Route route, bool enabled, bool remember)
    {
        bool stop = !enabled && route.Mode is ReadingMode.Automatic or ReadingMode.Remembered;
        if (enabled && automaticReadReady != null && !ReadingReady(route)) return false;
        if (remember && (!enabled || !CanRemember(route))) return false;
        if (remember || stop)
        {
            if (route.ReadingFingerprint is not { } stamp) return false;
            var id = ReadingId(route.Device);
            if (Preferences.HasRoom(preferences.ReadingChoices, id))
                preferences.ReadingChoices[id] = new(stamp, enabled);
            else
                StopAutomaticReading();
        }
        if (!enabled) route.Mode = SavedMode(route);
        else if (remember) route.Mode = ReadingMode.Remembered;
        else if (route.Mode is not (ReadingMode.Remembered or ReadingMode.Automatic)) route.Mode = ReadingMode.Manual;
        route.InterruptedBy = PreviewStop.None;
        route.ReadingErrors = 0;
        if (route.PreviewEnabled == enabled && !route.PushOnly && !route.ActivityOnly &&
            !route.ReadEndpoint.AutomaticRead)
            route.Session.ExpirePreview(); // upgrading an open trial needs no second query
        else
        {
            route.PreviewEnabled = enabled;
            Invalidate(route, LinkState.Unknown, enabled ? Failure.Unavailable : Failure.PreviewDisabled);
        }
        if (remember || stop) Save();
        return true;
    }

    private void CheckReadingFailure(Route route, Failure error)
    {
        if (route.Mode is not (ReadingMode.Automatic or ReadingMode.Remembered) ||
            route.ReadingFingerprint is not { } stamp) return;
        switch (error)
        {
            case Failure.InvalidReport:
            case Failure.Unsupported:
                break;
            case Failure.AccessDenied:
                // The OS can revoke access while the vendor tool owns the HID
                // interface. Do not convert this to a saved opt-out. A device
                // change starts a fresh session, otherwise wait for the user.
                route.Poll = PollDelay.Disabled;
                route.DelaySession(new(time, TimeSpan.FromSeconds(10)));
                return;
            case Failure.Timeout when route.Session.Subscription is IStatusSubscription:
                // A quiet listening stream can remain healthy while the peripheral sleeps.
                return;
            case Failure.Timeout:
            case Failure.Unavailable:
            case Failure.SystemError:
                // Silence is not proof of an incompatible protocol. Retain
                // permission and respect backoff even on repeated refreshes.
                route.ReadingErrors = Math.Min(3, route.ReadingErrors + 1);
                if (route.ReadingErrors >= 3 && route.Poll.Scheduled && route.Session.Subscription == null)
                    route.DelaySession(route.Poll);
                return;
            case Failure.Busy:
                // Do not let repeated manual refreshes compete with a vendor application.
                route.ReadingErrors = 0;
                route.ReadCooldown = route.Poll;
                return;
            default:
                route.ReadingErrors = 0;
                return;
        }

        var id = ReadingId(route.Device);
        if (Preferences.HasRoom(preferences.ReadingChoices, id))
            preferences.ReadingChoices[id] = new(stamp, false) { Protected = true };
        else
            StopAutomaticReading();
        route.Mode = ReadingMode.Protected;
        route.StopTrial(error == Failure.InvalidReport ? PreviewStop.InvalidReport : PreviewStop.None);
        var stage = route.Session.ReadStage;
        Invalidate(route, LinkState.Unknown, error);
        route.Session.ReadStage = stage;
        route.Poll = PollDelay.Disabled;
        Save();
    }
}
