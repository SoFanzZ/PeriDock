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
    if ($null -ne $result.HidWrites -or $null -ne $result.NormalMonitoring) { throw 'Missing counters became zero.' }
    $counterRows = $rows | Select-Object *, @{n='NormalMonitoring';e={'True'}},
        @{n='HidWrites';e={[int]($_.ElapsedSeconds / 60)}}, @{n='HidFeatureGets';e={3}},
        @{n='AcceptedWakeHints';e={1}}, @{n='FirstFreshMs';e={135}}, @{n='FirstSampleMs';e={''}}
    $counterRows | Export-Csv -LiteralPath $csv
    $measured = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$measured.NormalMonitoring -or $measured.HidWrites -ne 10 -or $measured.HidFeatureGets -ne 3 -or
        $measured.FirstFreshMs -ne 135 -or $null -ne $measured.FirstSampleMs -or $measured.AcceptedWakeHints -ne 1) {
        throw 'Monitoring counters were dropped or mixed.'
    }
    $counterRows[-1].HidWrites = 1
    $counterRows | Export-Csv -LiteralPath $csv
    try {
        $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
        throw 'Counter reset was accepted.'
    } catch { if ($_.Exception.Message -ne 'Invalid or decreasing hardware traffic counters.') { throw } }
    $rows | Export-Csv -LiteralPath $csv
    if ($result.RecordingOS -ne '10.0.19045.0' -or $result.LogicalProcessors -ne 2) {
        throw 'Recording environment was lost.'
    }
    if (!$result.NeedsMoreCoverage -or $result.PausedSamples -ne 1 -or $result.MissingHeartbeat -ne 1 -or
        $result.ThreeToFiveDeviceSamples -ne 7 -or $result.BluetoothAndReceiverSamples -ne 7 -or
        $result.ThreeToFiveDeviceSeconds -ne 240 -or $result.ClockJumpIntervals -ne 0 -or
        $result.OneDeviceSamples -ne 1 -or $result.TwoDeviceSamples -ne 0 -or $result.PeakFreshDevices -ne 3 -or
        $null -ne $result.TrayOnlyCpuPercent -or $null -ne $result.TrayOnlySeconds -or
        $null -ne $result.OsMedianThreads -or $null -ne $result.PoolPeakThreads -or
        $result.SteadyMedianHandles -ne 505.5 -or $result.SteadyMedianPrivateMiB -ne 35 -or
        $result.SteadyMedianWorkingSetMiB -ne 90 -or
        $null -ne $result.VisiblePanelSamples -or $null -ne $result.Gen0Delta -or $result.SteadyMinHandles -ne 501 -or $result.SteadyMaxHandles -ne 510 -or
        $result.ActiveCpuPercent -ne 0.25 -or $result.EarlyMedianHandles -ne 502 -or $result.LateMedianHandles -ne 509) {
        throw 'Synthetic coverage or resource aggregation mismatch.'
    }
    if ($result.UnexpectedShortIntervals -ne 0) { throw 'Regular sampling was flagged.' }
    # A real old recording had multiple samples in the last half second. A
    # single shorter last interval alone is legitimate, a burst is not.
    $rows[9].ElapsedSeconds = 599.98
    $rows[9].Utc = [DateTimeOffset]::UnixEpoch.AddSeconds(599.98).ToString('O')
    $rows | Export-Csv -LiteralPath $csv
    $clipped = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($clipped.UnexpectedShortIntervals -ne 0) { throw 'Clipped last interval incorrectly flagged.' }
    $rows[8].ElapsedSeconds = 599.96
    $rows[8].Utc = [DateTimeOffset]::UnixEpoch.AddSeconds(599.96).ToString('O')
    $rows | Export-Csv -LiteralPath $csv
    $burst = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($burst.UnexpectedShortIntervals -ne 1 -or !$burst.NeedsMoreCoverage) { throw 'Missed an early sampling burst.' }
    foreach ($n in 8,9) {
        $rows[$n].ElapsedSeconds = 60 * $n
        $rows[$n].Utc = [DateTimeOffset]::UnixEpoch.AddSeconds(60 * $n).ToString('O')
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
    $rows[1].ManagedMiB = -1.041
    $rows[2].ManagedMiB = $null
    $rows | Export-Csv -LiteralPath $csv
    $missing = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($missing.ManagedMedianMiB -ne 16.5 -or $missing.ManagedSamples -ne 8 -or $missing.Gen0Delta -ne 5) {
        throw 'Invalid heap estimates must be omitted without changing the collection count.'
    }
    $rows[8].FreshDevices = 0
    $rows | Export-Csv -LiteralPath $csv
    try {
        $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
        throw 'Inconsistent device counts were accepted.'
    } catch { if ($_.Exception.Message -ne 'Inconsistent device counters.') { throw } }
    $rows[8].FreshDevices = 1
    $rows[5].LastUpdatedUtc = [DateTimeOffset]::UnixEpoch.AddSeconds(320).ToString('O')
    $rows | Export-Csv -LiteralPath $csv
    $future = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($future.MissingHeartbeat -ne 2 -or $future.TrayOnlySeconds -ne 120) {
        throw 'Future heartbeat was treated as current.'
    }
    $rows[5].LastUpdatedUtc = [DateTimeOffset]::UnixEpoch.AddSeconds(299).ToString('O')
    $rows[5].Utc = [DateTimeOffset]::UnixEpoch.AddSeconds(310).ToString('O')
    $rows | Export-Csv -LiteralPath $csv
    $adjusted = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($adjusted.ClockJumpIntervals -ne 2 -or $adjusted.ThreeToFiveDeviceSeconds -ne 120 -or
        $adjusted.TrayOnlySeconds -ne 120) { throw 'Clock correction was not excluded.' }
    $rows[5].Utc = [DateTimeOffset]::UnixEpoch.AddSeconds(300).ToString('O')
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
    # A complete synthetic timeline verifies arithmetic only. It is never written to a release folder.
    $full = @(foreach ($i in 0..51) {
        $time = [DateTimeOffset]::UnixEpoch.AddSeconds($i * 600)
        [pscustomobject]@{
            ElapsedSeconds = 600 * $i; ProcessorSeconds = 3 * $i
            WorkingSetMiB = 94; PrivateMiB = 36; Handles = 510
            Utc = $time.ToString('O'); LastUpdatedUtc = $time.ToString('O')
            Paused = $false; FreshDevices = 3; BluetoothFresh = 1; ReceiverFresh = 2; DirectlySampled = 2
        }
    })
    # An eight-hour process is insufficient if the first sample after warmup is at minute ten.
    $data.Samples = 49
    $data.IntervalSeconds = 600
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $full[0..48] | Export-Csv -LiteralPath $csv
    $short = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$short.NeedsMoreCoverage -or $short.ThreeToFiveDeviceSeconds -ne 28200 -or
        $short.LongestThreeToFiveDeviceSeconds -ne 28200) { throw 'Warmup time counted as online coverage.' }
    $data.Samples = 50
    $data.MeasuredSeconds = 29400
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $full[0..49] | Export-Csv -LiteralPath $csv
    $covered = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if ($covered.NeedsMoreCoverage -or $covered.ThreeToFiveDeviceSamples -ne 49 -or
        $covered.ThreeToFiveDeviceSeconds -ne 28800 -or $covered.PeakFreshDevices -ne 3 -or
        $covered.LongestThreeToFiveDeviceSeconds -ne 28800) {
        throw 'Continuous coverage arithmetic mismatch.'
    }
    # The sum of two stretches can be eight hours even with a real gap between them.
    $data.Samples = $full.Count
    $data.MeasuredSeconds = 30600
    $data | ConvertTo-Json | Set-Content -LiteralPath $summary
    $full[26].FreshDevices = 2
    $full[26].ReceiverFresh = 1
    $full | Export-Csv -LiteralPath $csv
    $broken = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$broken.NeedsMoreCoverage -or $broken.ThreeToFiveDeviceSeconds -ne 28800 -or
        $broken.LongestThreeToFiveDeviceSeconds -ne 14400) { throw 'Separate intervals were combined.' }
    $full[26].FreshDevices = 3
    $full[26].ReceiverFresh = 2
    foreach ($cause in 'paused', 'stale', 'aboveRange') {
        if ($cause -eq 'paused') { $full[26].Paused = $true }
        if ($cause -eq 'stale') { $full[26].LastUpdatedUtc = $full[25].Utc }
        if ($cause -eq 'aboveRange') { $full[26].FreshDevices = 6 }
        $full | Export-Csv -LiteralPath $csv
        $gap = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
        if (!$gap.NeedsMoreCoverage -or $gap.LongestThreeToFiveDeviceSeconds -ne 14400 -or
            $gap.ThreeToFiveDeviceSeconds -ne 28800) { throw "Broken continuity not detected for $cause." }
        $full[26].Paused = $false
        $full[26].LastUpdatedUtc = $full[26].Utc
        $full[26].FreshDevices = 3
    }
    $full[26].Utc = $full[26].LastUpdatedUtc = [DateTimeOffset]::UnixEpoch.AddSeconds(26*600 - 3600).ToString('O')
    $full | Export-Csv -LiteralPath $csv
    $jump = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
    if (!$jump.NeedsMoreCoverage -or $jump.ClockJumpIntervals -ne 2 -or
        $jump.ThreeToFiveDeviceSeconds -ne 28800 -or $jump.LongestThreeToFiveDeviceSeconds -ne 14400) {
        throw 'Wall clock discontinuity was missed.'
    }
    $full[26].DirectlySampled = 4
    $full | Export-Csv -LiteralPath $csv
    try {
        $null = & "$PSScriptRoot/Get-MeasurementReport.ps1" -Directory $dir
        throw 'Impossible direct sample count was accepted.'
    } catch { if ($_.Exception.Message -ne 'Inconsistent device counters.') { throw } }
    'Synthetic performance report checks passed.'
} finally {
    foreach ($generated in @($csv, $summary)) {
        if (Test-Path -LiteralPath $generated -PathType Leaf) { Remove-Item -LiteralPath $generated -Force }
    }
    Remove-Item -LiteralPath $dir
}
