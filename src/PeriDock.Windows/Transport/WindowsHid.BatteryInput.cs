using PeriDock.Adapters.Hid;
using PeriDock.Core;
using PeriDock.Windows.Discovery;

namespace PeriDock.Windows.Transport;

public sealed partial class WindowsHid : IStandardBatteryInputReader
{
    // No GetInputReport or output request. Wait only for an unsolicited
    // report on a revalidated, standalone battery collection.
    public async Task<BatteryFeatureSample> ReadInputBatteryAsync(Endpoint endpoint, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!endpoint.StandardBatteryPreview || !endpoint.PreviewProtocol || !discovery.HidWatchReady)
            throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        if (StandardBatteryAdapter.Select(endpoint) is not { BatteryFeature: { InputOnly: true } feature } port)
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        using var lease = Claim(endpoint);
        using var handle = OpenChecked(ResolvePath(port), port, endpoint.Name, readOnly: true, standardBatteryOnly: true);
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        await using var stream = new FileStream(handle, FileAccess.Read, 1, isAsync: true);
        var report = await SingleBatteryInputAsync(stream, feature, TimeProvider.System, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (!discovery.HidWatchReady) throw new DeviceException(Failure.PreviewDisabled) { Stage = ReadStage.Selection };
        return NativeDevices.BatteryValue(handle, feature, report);
    }

    internal static async Task<byte[]> SingleBatteryInputAsync(Stream stream, BatteryFeature feature,
        TimeProvider time, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!feature.InputOnly || !feature.IsValid)
            throw new DeviceException(Failure.Unsupported) { Stage = ReadStage.ReportLayout };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(800), time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        var report = new byte[feature.MinimumBytes];
        try
        {
            int received = await stream.ReadAsync(report, stop.Token).ConfigureAwait(false);
            stop.Token.ThrowIfCancellationRequested();
            if (received == 0) throw new DeviceException(Failure.Disconnected) { Stage = ReadStage.Receive };
            if (received != report.Length || report[0] != feature.ReportId)
                throw new DeviceException(Failure.InvalidReport) { Stage = ReadStage.Decode };
            return report;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new DeviceException(Failure.Unavailable) { Stage = ReadStage.Receive };
        }
    }
}
