#Requires -Version 7.0
[CmdletBinding()]
param([string]$ProgramDirectory)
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
    $interrupted = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir -Partial -LogicalProcessors 2 -IntervalSeconds 60
    if (!$interrupted.Partial -or !$interrupted.NeedsMoreCoverage -or $null -ne $interrupted.CleanExit -or
        $null -ne $interrupted.Elevated -or $null -ne $interrupted.BluetoothEvidenceTimes -or
        $interrupted.AverageCpuPercent -ne 0.25 -or (Test-Path -LiteralPath $summary)) {
        throw 'Partial data was treated as a completed measurement.'
    }
    @{ Samples = 11; MeasuredSeconds = 600; IntervalSeconds = 60; LogicalProcessors = 2; CleanExit = $true;
        AverageCpuPercent = 0.25; OperatingSystem = '10.0.19045.0' } | ConvertTo-Json | Set-Content -LiteralPath $summary
    $result = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($result.RecordingOS -ne '10.0.19045.0' -or $result.LogicalProcessors -ne 2) {
        throw 'Recording environment was lost.'
    }
    if (!$result.NeedsMoreCoverage -or $result.PausedSamples -ne 1 -or $result.MissingHeartbeat -ne 1 -or
        $result.ThreeToFiveDeviceSamples -ne 7 -or $result.BluetoothAndReceiverSamples -ne 7 -or
        $null -ne $result.TrayOnlyCpuPercent -or $null -ne $result.TrayOnlySeconds -or
        $null -ne $result.OsMedianThreads -or $null -ne $result.PoolPeakThreads -or
        $result.SteadyMedianHandles -ne 505.5 -or $result.SteadyMedianPrivateMiB -ne 35 -or
        $result.SteadyMedianWorkingSetMiB -ne 90 -or
        $null -ne $result.VisiblePanelSamples -or $null -ne $result.Gen0Delta -or $result.SteadyMinHandles -ne 501 -or $result.SteadyMaxHandles -ne 510 -or
        $result.ActiveCpuPercent -ne 0.25 -or $result.EarlyMedianHandles -ne 502 -or $result.LateMedianHandles -ne 509) {
        throw 'Synthetic coverage or resource aggregation mismatch.'
    }
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $rows[$i] | Add-Member NoteProperty BluetoothEvidence (@(1,1,2,3,4,4,4,4,8,4,4)[$i])
        $rows[$i] | Add-Member NoteProperty ReceiverEvidence 25
        $rows[$i] | Add-Member NoteProperty PanelVisible ($i -eq 6)
        $rows[$i] | Add-Member NoteProperty PanelTransitions (@(0,0,0,0,0,0,1,2,2,4,4)[$i])
        $rows[$i] | Add-Member NoteProperty Threads (8 + $i)
        $rows[$i] | Add-Member NoteProperty PoolThreads ($i * 5)
        $rows[$i] | Add-Member NoteProperty Gen0 ([math]::Floor($i/2))
        $rows[$i] | Add-Member NoteProperty Gen2 ([math]::Floor($i/8))
        $rows[$i] | Add-Member NoteProperty ManagedMiB (10 + $i)
    }
    $rows | Export-Csv -LiteralPath $csv
    $new = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($new.Partial -or $new.BluetoothEvidenceTimes -ne 2 -or $new.ReceiverEvidenceTimes -ne 1 -or
        $new.OsMedianThreads -ne 13.5 -or $new.OsPeakThreads -ne 18 -or
        $new.PoolMedianThreads -ne 27.5 -or $new.PoolPeakThreads -ne 50 -or
        $new.Gen0Delta -ne 5 -or $new.Gen2Delta -ne 1 -or $new.ManagedMedianMiB -ne 15.5) {
        throw 'Runtime counter aggregation mismatch.'
    }
    # Only 4-5, 7-8 and 9-10 qualify. 8-9 is a hidden-to-hidden pair with intervening use.
    if ($new.TrayOnlySeconds -ne 180 -or $new.VisiblePanelSamples -ne 1 -or $new.TrayOnlyCpuPercent -ne 0.25) {
        throw 'Tray-only interval aggregation mismatch.'
    }
    $rows[5].PanelTransitions = ''
    $rows | Export-Csv -LiteralPath $csv
    $missing = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($missing.TrayOnlySeconds -ne 120) { throw 'Missing desktop state was counted as tray-only.' }
    $data = Get-Content -LiteralPath $summary -Raw | ConvertFrom-Json
    $data.AverageCpuPercent = 0.03
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    try {
        $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
        throw 'Incorrect CPU value was accepted.'
    } catch { if ($_.Exception.Message -ne 'CPU summary and counters disagree.') { throw } }
    $data.AverageCpuPercent = 0.25
    if ($ProgramDirectory) {
        . (Join-Path $PSScriptRoot 'ProgramIdentity.ps1')
        $hashes = Get-PeriDockProgramHashes -Directory $ProgramDirectory
        $data | Add-Member NoteProperty AppDllSha256 $hashes.'PeriDock.dll'
        $data | ConvertTo-Json | Set-Content -LiteralPath $summary
        $legacy = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir -VerifyProgram $ProgramDirectory
        if ($legacy.ProgramMatch -ne 'DesktopDllOnly' -or $null -ne $legacy.ProgramUnchanged) {
            throw 'A legacy summary was treated as full component evidence.'
        }
        $data | Add-Member NoteProperty ProgramHashes $hashes
        $data | Add-Member NoteProperty ProgramUnchanged $true
        $data | ConvertTo-Json | Set-Content -LiteralPath $summary
        $exact = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir -VerifyProgram $ProgramDirectory
        if ($exact.ProgramMatch -ne 'ApplicationComponents' -or !$exact.ProgramUnchanged) {
            throw 'Matching program files were rejected.'
        }
        foreach ($failure in 'adapter','desktop','replaced') {
            $different = $data | ConvertTo-Json | ConvertFrom-Json
            $expected = 'Application components do not match recording.'
            if ($failure -eq 'desktop') {
                $different.AppDllSha256 = '0' * 64
                $expected = 'Desktop DLL does not match recording.'
            } elseif ($failure -eq 'adapter') {
                $different.ProgramHashes.'PeriDock.Adapters.dll' = '0' * 64
            } else { $different.ProgramUnchanged = $false }
            $different | ConvertTo-Json | Set-Content -LiteralPath $summary
            try {
                $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir -VerifyProgram $ProgramDirectory
                throw 'Mismatch not detected.'
            } catch { if ($_.Exception.Message -ne $expected) { throw } }
        }
    }
    $data.MeasuredSeconds = 28800
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $rejected = $false
    try { $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir }
    catch { if ($_.Exception.Message -eq 'Missing or inconsistent samples.') { $rejected = $true } else { throw } }
    if (!$rejected) { throw 'A short recording was accepted as a long measurement.' }
    # A large gap that crosses the warmup boundary must still count against the recording.
    $sparse = @(foreach ($i in 0,479,480) {
        $time = [DateTimeOffset]::UnixEpoch.AddSeconds($i * 60)
        [pscustomobject]@{
            ElapsedSeconds = 60 * $i; ProcessorSeconds = 0.3 * $i
            WorkingSetMiB = 94; PrivateMiB = 36; Handles = 510
            Utc = $time.ToString('O'); LastUpdatedUtc = $time.ToString('O')
            Paused = $false; FreshDevices = 3; BluetoothFresh = 1; ReceiverFresh = 2
        }
    })
    $data.Samples = 3
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $sparse | Export-Csv -LiteralPath $csv
    $partial = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$partial.NeedsMoreCoverage -or $partial.LongestStepSeconds -ne 28740) {
        throw 'A gap before the first steady sample was missed.'
    }
    'Synthetic performance report checks passed.'
} finally {
    foreach ($generated in @($csv, $summary)) {
        if (Test-Path -LiteralPath $generated -PathType Leaf) { Remove-Item -LiteralPath $generated -Force }
    }
    Remove-Item -LiteralPath $dir
}
