#Requires -Version 7.0
# Isolated synthetic script checks. No real measurements or hardware access.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$dir = Join-Path ([IO.Path]::GetTempPath()) ('peridock-report-test-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $dir
$csv = Join-Path $dir 'samples.csv'
$summary = Join-Path $dir 'summary.json'
try {
    $rows = foreach ($i in 0..10) {
        $ts = [DateTimeOffset]::UnixEpoch.AddSeconds(60 * $i)
        [pscustomobject]@{
            ElapsedSeconds = 60 * $i; ProcessorSeconds = 0.3 * $i
            WorkingSetMiB = 90; PrivateMiB = 35; Handles = 500 + $i
            Utc = $ts.ToString('O'); LastUpdatedUtc = $ts.AddSeconds(-1).ToString('O')
            Paused = ($i -eq 3); FreshDevices = 3; BluetoothFresh = 1; ReceiverFresh = 1
        }
    }
    $rows[2].LastUpdatedUtc = ''
    $rows[8].FreshDevices = 1
    $rows[8].BluetoothFresh = 0
    $rows | Export-Csv -LiteralPath $csv
    @{ Samples = 11; MeasuredSeconds = 600; IntervalSeconds = 60; LogicalProcessors = 2; CleanExit = $true;
        AverageCpuPercent = 0.25 } | ConvertTo-Json | Set-Content -LiteralPath $summary
    $result = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$result.NeedsMoreCoverage -or $result.PausedSamples -ne 1 -or $result.MissingHeartbeat -ne 1 -or
        $result.ThreeToFiveDeviceSamples -ne 7 -or $result.BluetoothAndReceiverSamples -ne 7 -or
        $result.ActiveCpuPercent -ne 0.25 -or $result.EarlyMedianHandles -ne 502 -or $result.LateMedianHandles -ne 509) {
        throw 'Synthetic coverage or resource aggregation mismatch.'
    }
    'Synthetic performance report checks passed.'
} finally {
    foreach ($generated in @($csv, $summary)) {
        if (Test-Path -LiteralPath $generated -PathType Leaf) { Remove-Item -LiteralPath $generated -Force }
    }
    Remove-Item -LiteralPath $dir
}
