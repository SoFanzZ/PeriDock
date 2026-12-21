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
        $null -ne $result.Gen0Delta -or $result.SteadyMinHandles -ne 501 -or $result.SteadyMaxHandles -ne 510 -or
        $result.ActiveCpuPercent -ne 0.25 -or $result.EarlyMedianHandles -ne 502 -or $result.LateMedianHandles -ne 509) {
        throw 'Synthetic coverage or resource aggregation mismatch.'
    }
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $rows[$i] | Add-Member NoteProperty Gen0 ([math]::Floor($i/2))
        $rows[$i] | Add-Member NoteProperty Gen2 ([math]::Floor($i/8))
        $rows[$i] | Add-Member NoteProperty ManagedMiB (10 + $i)
    }
    $rows | Export-Csv -LiteralPath $csv
    $new = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($new.Gen0Delta -ne 5 -or $new.Gen2Delta -ne 1 -or $new.ManagedMedianMiB -ne 15.5) {
        throw 'Runtime counter aggregation mismatch.'
    }
    $data = Get-Content -LiteralPath $summary -Raw | ConvertFrom-Json
    $data.MeasuredSeconds = 28800
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $rejected = $false
    try { $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir }
    catch { if ($_.Exception.Message -eq 'Missing or inconsistent samples.') { $rejected = $true } else { throw } }
    if (!$rejected) { throw 'A short recording was accepted as a long measurement.' }
    'Synthetic performance report checks passed.'
} finally {
    foreach ($generated in @($csv, $summary)) {
        if (Test-Path -LiteralPath $generated -PathType Leaf) { Remove-Item -LiteralPath $generated -Force }
    }
    Remove-Item -LiteralPath $dir
}
