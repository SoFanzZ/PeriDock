#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'Final')]
param(
    [Parameter(Mandatory = $true)][string]$Directory,
    [Parameter(ParameterSetName = 'Final')][string]$VerifyProgram,
    [Parameter(Mandatory = $true, ParameterSetName = 'Partial')][switch]$Partial,
    [Parameter(Mandatory = $true, ParameterSetName = 'Partial')][ValidateRange(1, 65535)][int]$LogicalProcessors,
    [Parameter(Mandatory = $true, ParameterSetName = 'Partial')][ValidateRange(5, 600)][int]$IntervalSeconds
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-PeriDockMedian {
    param([object[]]$Data, [string]$Column)
    $values = @($Data | ForEach-Object { [double]$_.$Column } | Sort-Object)
    if ($values.Count -eq 0) { return $null }
    $mid = [int][math]::Floor($values.Count / 2)
    if ($values.Count % 2 -eq 1) { return $values[$mid] }
    return [math]::Round(($values[$mid - 1] + $values[$mid]) / 2, 3)
}

$rows = @(Import-Csv -LiteralPath (Join-Path $Directory 'samples.csv'))
if ($rows.Count -lt 2) { throw 'At least two samples are required.' }
$summaryPath = Join-Path $Directory 'summary.json'
if ($Partial) {
    if (Test-Path -LiteralPath $summaryPath) { throw 'A summary exists. Use the final report.' }
    $elapsed = [double]$rows[-1].ElapsedSeconds - [double]$rows[0].ElapsedSeconds
    if ($elapsed -le 0) { throw 'Counter order is invalid.' }
    $cpu = [double]$rows[-1].ProcessorSeconds - [double]$rows[0].ProcessorSeconds
    # No exit or permission evidence. Never write or replace a summary.
    $summary = [pscustomobject]@{
        Samples = $rows.Count
        MeasuredSeconds = [math]::Round($elapsed, 3)
        CleanExit = $null
        AverageCpuPercent = [math]::Round(100 * $cpu / $elapsed / $LogicalProcessors, 5)
        LogicalProcessors = $LogicalProcessors
        IntervalSeconds = $IntervalSeconds
    }
} else {
    $summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json
    if ($summary.CleanExit -isnot [bool]) { throw 'Invalid exit status.' }
}
if ($summary.Samples -ne $rows.Count -or $summary.LogicalProcessors -lt 1 -or
    $summary.MeasuredSeconds -le 0 -or [math]::Abs([double]$rows[-1].ElapsedSeconds -
        [double]$rows[0].ElapsedSeconds - [double]$summary.MeasuredSeconds) -gt 0.02) {
    throw 'Missing or inconsistent samples.'
}
# Check the CPU total independently of the summary. CSV seconds are rounded to 3/4 decimals.
$csvSpan = [double]$rows[-1].ElapsedSeconds - [double]$rows[0].ElapsedSeconds
if ($csvSpan -le 0 -or $summary.AverageCpuPercent -notmatch '^[0-9]+(\.[0-9]+)?([Ee][+-]?[0-9]+)?$') {
    throw 'Unexpected CPU or time value.'
}
$csvCpu = 100 * ([double]$rows[-1].ProcessorSeconds - [double]$rows[0].ProcessorSeconds) / $csvSpan / $summary.LogicalProcessors
if ([math]::Abs($csvCpu - $summary.AverageCpuPercent) -gt (0.00001 + 0.12 / $csvSpan)) {
    throw 'CPU summary and counters disagree.'
}
$programMatch = $null
$stable = $null
if ($summary.PSObject.Properties['ProgramUnchanged'] -or $summary.PSObject.Properties['ProgramHashes']) {
    $stable = $summary.PSObject.Properties['ProgramUnchanged'] -and $summary.ProgramUnchanged -is [bool] -and
        $summary.ProgramUnchanged -and $null -ne $summary.PSObject.Properties['ProgramHashes']
}
if ($VerifyProgram) {
    . (Join-Path $PSScriptRoot 'ProgramIdentity.ps1')
    $actual = Get-PeriDockProgramHashes -Directory $VerifyProgram
    if (!$summary.PSObject.Properties['AppDllSha256'] -or $summary.AppDllSha256 -isnot [string] -or
        $summary.AppDllSha256 -ne $actual.'PeriDock.dll') { throw 'Desktop DLL does not match recording.' }
    $programMatch = 'DesktopDllOnly'
    if ($summary.PSObject.Properties['ProgramHashes'] -or $summary.PSObject.Properties['ProgramUnchanged']) {
        if (!$stable -or !$summary.PSObject.Properties['ProgramHashes'] -or
            !(Test-PeriDockProgramHashes -Recorded $summary.ProgramHashes -Actual $actual)) {
            throw 'Application components do not match recording.'
        }
        $programMatch = 'ApplicationComponents'
    }
}
$step = if ($summary.PSObject.Properties['IntervalSeconds']) {
    [int]$summary.IntervalSeconds
} else { [math]::Round([double]$rows[1].ElapsedSeconds - [double]$rows[0].ElapsedSeconds) }
if ($step -le 0 -or $step -gt 600) { throw 'Invalid sampling interval.' }
$warmup = [math]::Min(300.0, [double]$summary.MeasuredSeconds * 0.1)
$start = [double]$rows[0].ElapsedSeconds
$steady = @($rows | Where-Object { [double]$_.ElapsedSeconds - $start -ge $warmup })
$window = [math]::Min(1800.0, [double]$summary.MeasuredSeconds * 0.25)
$first = @($steady | Where-Object { [double]$_.ElapsedSeconds - $start -le ($warmup + $window) })
$last = @($steady | Where-Object { [double]$_.ElapsedSeconds - $start -ge ([double]$summary.MeasuredSeconds - $window) })
$active = 0
$total = 0
$maxGap = 0
$shortIntervals = 0
$missing = 0
$paused = 0
$both = 0
$three = 0
$noDevices = 0
$oneDevice = 0
$twoDevices = 0
$peakDevices = 0
$threeSeconds = 0.0
$stretchStart = $null
$longestThreeSeconds = 0.0
$clockJumps = 0
$previousUtc = $null
$btTimes = [Collections.Generic.HashSet[long]]::new()
$receiverTimes = [Collections.Generic.HashSet[long]]::new()
$activeCpu = 0.0
$activeSeconds = 0.0
$panelCounters = $rows[0].PSObject.Properties['PanelVisible'] -and $rows[0].PSObject.Properties['PanelTransitions']
$trayCpu = 0.0
$traySeconds = 0.0
$visibleSamples = 0
$panelSamples = 0
$previous = $null
$previousHealthy = $false
# Validate continuity across the entire recording, including the transition out of warmup.
foreach ($row in $rows) {
    $gap = 0
    $aligned = $true
    $utc = [DateTimeOffset]::Parse($row.Utc, [cultureinfo]::InvariantCulture)
    if ($row.ElapsedSeconds -notmatch '^\d+(\.\d+)?$' -or
        $row.ProcessorSeconds -notmatch '^\d+(\.\d+)?$' -or
        $row.Handles -notmatch '^\d+$' -or $row.PrivateMiB -notmatch '^\d+(\.\d+)?$' -or
        $row.WorkingSetMiB -notmatch '^\d+(\.\d+)?$') { throw 'Invalid resource counters.' }
    if ($null -ne $previous) {
        $gap = [double]$row.ElapsedSeconds - [double]$previous.ElapsedSeconds
        if ($gap -le 0 -or [double]$row.ProcessorSeconds -lt [double]$previous.ProcessorSeconds) {
            throw 'Counter order is invalid.'
        }
        $maxGap = [math]::Max([double]$maxGap, [double]$gap)
        # A shorter last interval is valid for a duration not divisible by the step.
        # A burst of early samples can bias sample-count based medians in old logs.
        if ($gap -lt ($step * 0.5) -and [double]$row.ElapsedSeconds -lt [double]$rows[-1].ElapsedSeconds) {
            $shortIntervals++
        }
        # Wall clock corrections must not be mistaken for uninterrupted device coverage.
        $aligned = [math]::Abs(($utc - $previousUtc).TotalSeconds - $gap) -le 2
        if (!$aligned) { $clockJumps++ }
    }
    $previousUtc = $utc
    if ([double]$row.ElapsedSeconds - $start -lt $warmup) {
        $previous = $row
        continue
    }
    $healthy = $false
    $coveredGap = $false
    $age = if ($row.LastUpdatedUtc) {
        ($utc - [DateTimeOffset]::Parse($row.LastUpdatedUtc, [cultureinfo]::InvariantCulture)).TotalSeconds
    } else { $null }
    $total++
    if ($panelCounters -and $row.PanelVisible -in 'True','False' -and $row.PanelTransitions -match '^\d+$') {
        $panelSamples++
        if ($row.PanelVisible -eq 'True') { $visibleSamples++ }
    }
    if ($row.Paused -eq 'True') { $paused++ }
    elseif ($null -eq $age -or $row.Paused -ne 'False' -or $age -lt -2 -or $age -gt 90) {
        $missing++
    } else {
        $healthy = $true
        $active++
        if ($row.FreshDevices -notmatch '^\d+$' -or $row.BluetoothFresh -notmatch '^\d+$' -or
            $row.ReceiverFresh -notmatch '^\d+$' -or
            [int]$row.BluetoothFresh + [int]$row.ReceiverFresh -gt [int]$row.FreshDevices -or
            ($row.PSObject.Properties['DirectlySampled'] -and ($row.DirectlySampled -notmatch '^\d+$' -or
                [int]$row.DirectlySampled -gt [int]$row.FreshDevices))) {
            throw 'Inconsistent device counters.'
        }
        $peakDevices = [math]::Max([int]$peakDevices, [int]$row.FreshDevices)
        if ([int]$row.FreshDevices -eq 0) { $noDevices++ }
        elseif ([int]$row.FreshDevices -eq 1) { $oneDevice++ }
        elseif ([int]$row.FreshDevices -eq 2) { $twoDevices++ }
        if ($row.PSObject.Properties['BluetoothEvidence'] -and $row.BluetoothEvidence -match '^\d+$' -and
            [int]$row.BluetoothFresh -gt 0) { $null = $btTimes.Add([long]$row.BluetoothEvidence) }
        if ($row.PSObject.Properties['ReceiverEvidence'] -and $row.ReceiverEvidence -match '^\d+$' -and
            [int]$row.ReceiverFresh -gt 0) { $null = $receiverTimes.Add([long]$row.ReceiverEvidence) }
        if ([int]$row.BluetoothFresh -gt 0 -and [int]$row.ReceiverFresh -gt 0) { $both++ }
        if ([int]$row.FreshDevices -ge 3 -and [int]$row.FreshDevices -le 5) { $three++ }
        if ($previousHealthy -and $aligned -and $gap -le ($step * 1.5 + 2)) {
            if ([int]$previous.FreshDevices -in 3,4,5 -and [int]$row.FreshDevices -in 3,4,5) {
                $coveredGap = $true
                $threeSeconds += $gap
                if ($null -eq $stretchStart) { $stretchStart = [double]$previous.ElapsedSeconds }
                $span = [double]$row.ElapsedSeconds - $stretchStart
                $longestThreeSeconds = [math]::Max([double]$longestThreeSeconds, [double]$span)
            }
            $activeCpu += [double]$row.ProcessorSeconds - [double]$previous.ProcessorSeconds
            $activeSeconds += $gap
            # Exclude visible UI, unknown samples, and brief open/close cycles between two hidden snapshots.
            if ($panelCounters -and $row.PanelVisible -eq 'False' -and $previous.PanelVisible -eq 'False' -and
                $row.PanelTransitions -match '^\d+$' -and $row.PanelTransitions -eq $previous.PanelTransitions) {
                $trayCpu += [double]$row.ProcessorSeconds - [double]$previous.ProcessorSeconds
                $traySeconds += $gap
            }
        }
    }
    if (!$coveredGap) { $stretchStart = $null }
    $previous = $row
    $previousHealthy = $healthy
}

$runtime = @()
$managed = @()
if ($rows[0].PSObject.Properties['Gen0'] -and $rows[0].PSObject.Properties['Gen2'] -and
    $rows[0].PSObject.Properties['ManagedMiB']) {
    $runtime = @($steady | Where-Object { $_.Gen0 -match '^\d+$' -and $_.Gen2 -match '^\d+$' })
    # A transient invalid heap estimate does not invalidate the independent OS and GC counters.
    $managed = @($steady | Where-Object { $_.ManagedMiB -match '^\d+(\.\d+)?$' -and [double]$_.ManagedMiB -gt 0 })
}
# The runtime counter need not equal the number of live OS threads on a Windows pool.
$threads = @()
$pool = @()
if ($rows[0].PSObject.Properties['Threads']) {
    $threads = @($steady | Where-Object { $_.Threads -match '^\d+$' })
}
if ($rows[0].PSObject.Properties['PoolThreads']) {
    $pool = @($steady | Where-Object { $_.PoolThreads -match '^\d+$' })
}
$handles = $steady | Measure-Object -Property Handles -Minimum -Maximum
$private = $steady | Measure-Object -Property PrivateMiB -Minimum -Maximum
$activity = $null
if ($rows[0].PSObject.Properties['NormalMonitoring']) {
    foreach ($row in $rows) {
        if ($row.NormalMonitoring -notin 'True','False') { continue }
        if ($activity -and $row.NormalMonitoring -ne $activity.NormalMonitoring) {
            throw 'Monitoring modes cannot be combined.'
        }
        foreach ($field in 'HidWrites','HidFeatureGets','AcceptedWakeHints') {
            if ($row.$field -notmatch '^\d{1,18}$' -or ($activity -and [long]$row.$field -lt [long]$activity.$field)) {
                throw 'Invalid or decreasing hardware traffic counters.'
            }
        }
        $activity = $row
    }
}
[pscustomobject]@{
    NormalMonitoring = if ($activity) { $activity.NormalMonitoring -eq 'True' } else { $null }
    FirstFreshMs = if ($activity -and $activity.FirstFreshMs -match '^\d{1,18}$') { [long]$activity.FirstFreshMs } else { $null }
    FirstSampleMs = if ($activity -and $activity.FirstSampleMs -match '^\d{1,18}$') { [long]$activity.FirstSampleMs } else { $null }
    AcceptedWakeHints = if ($activity) { [long]$activity.AcceptedWakeHints } else { $null }
    HidWrites = if ($activity) { [long]$activity.HidWrites } else { $null }
    HidFeatureGets = if ($activity) { [long]$activity.HidFeatureGets } else { $null }
    Partial = [bool]$Partial
    RecordingOS = if ($summary.PSObject.Properties['OperatingSystem'] -and $summary.OperatingSystem -is [string] -and
        $summary.OperatingSystem -match '^\d+\.\d+\.\d+(\.\d+)?$') { $summary.OperatingSystem } else { $null }
    LogicalProcessors = [int]$summary.LogicalProcessors
    ProgramMatch = $programMatch
    ProgramUnchanged = $stable
    MeasuredSeconds = $summary.MeasuredSeconds
    CleanExit = $summary.CleanExit
    Elevated = if ($summary.PSObject.Properties['Elevated']) { $summary.Elevated } else { $null }
    Samples = $rows.Count
    UnexpectedShortIntervals = $shortIntervals
    WarmupSeconds = [math]::Round($warmup, 2)
    SteadySamples = $total
    ActiveSamples = $active
    PausedSamples = $paused
    MissingHeartbeat = $missing
    NoFreshDeviceSamples = $noDevices
    OneDeviceSamples = $oneDevice
    TwoDeviceSamples = $twoDevices
    PeakFreshDevices = if ($active -gt 0) { $peakDevices } else { $null }
    ClockJumpIntervals = $clockJumps
    BluetoothAndReceiverSamples = $both
    BluetoothEvidenceTimes = if ($rows[0].PSObject.Properties['BluetoothEvidence']) { $btTimes.Count } else { $null }
    ReceiverEvidenceTimes = if ($rows[0].PSObject.Properties['ReceiverEvidence']) { $receiverTimes.Count } else { $null }
    ThreeToFiveDeviceSamples = $three
    ThreeToFiveDeviceSeconds = [math]::Round($threeSeconds, 2)
    LongestThreeToFiveDeviceSeconds = [math]::Round($longestThreeSeconds, 3)
    LongestStepSeconds = [math]::Round($maxGap, 3)
    AverageCpuPercent = $summary.AverageCpuPercent
    ActiveIntervalSeconds = [math]::Round($activeSeconds, 2)
    ActiveCpuPercent = if ($activeSeconds -gt 0) { [math]::Round(100 * $activeCpu / $activeSeconds / $summary.LogicalProcessors, 6) } else { $null }
    VisiblePanelSamples = if ($panelSamples) { $visibleSamples } else { $null }
    TrayOnlySeconds = if ($panelSamples) { [math]::Round($traySeconds, 2) } else { $null }
    TrayOnlyCpuPercent = if ($traySeconds -gt 0) { [math]::Round(100 * $trayCpu / $traySeconds / $summary.LogicalProcessors, 6) } else { $null }
    SteadyMedianHandles = Get-PeriDockMedian $steady Handles
    SteadyMedianPrivateMiB = Get-PeriDockMedian $steady PrivateMiB
    SteadyMedianWorkingSetMiB = Get-PeriDockMedian $steady WorkingSetMiB
    OsMedianThreads = if ($threads.Count) { Get-PeriDockMedian $threads Threads } else { $null }
    OsPeakThreads = if ($threads.Count) { ($threads | Measure-Object -Property Threads -Maximum).Maximum } else { $null }
    PoolMedianThreads = if ($pool.Count) { Get-PeriDockMedian $pool PoolThreads } else { $null }
    PoolPeakThreads = if ($pool.Count) { ($pool | Measure-Object -Property PoolThreads -Maximum).Maximum } else { $null }
    SteadyMinHandles = $handles.Minimum
    SteadyMaxHandles = $handles.Maximum
    SteadyMinPrivateMiB = $private.Minimum
    SteadyMaxPrivateMiB = $private.Maximum
    ManagedMedianMiB = if ($managed.Count) { Get-PeriDockMedian $managed ManagedMiB } else { $null }
    ManagedSamples = $managed.Count
    Gen0Delta = if ($runtime.Count -gt 1) { [int]$runtime[-1].Gen0 - [int]$runtime[0].Gen0 } else { $null }
    Gen2Delta = if ($runtime.Count -gt 1) { [int]$runtime[-1].Gen2 - [int]$runtime[0].Gen2 } else { $null }
    WindowSeconds = [math]::Round($window, 2)
    EarlyMedianWorkingSetMiB = Get-PeriDockMedian $first WorkingSetMiB
    LateMedianWorkingSetMiB = Get-PeriDockMedian $last WorkingSetMiB
    EarlyMedianPrivateMiB = Get-PeriDockMedian $first PrivateMiB
    LateMedianPrivateMiB = Get-PeriDockMedian $last PrivateMiB
    EarlyMedianHandles = Get-PeriDockMedian $first Handles
    LateMedianHandles = Get-PeriDockMedian $last Handles
    NeedsMoreCoverage = ($Partial -or $stable -eq $false -or [math]::Round($longestThreeSeconds, 3) -lt 28800 -or !$summary.CleanExit -or
        $total -lt 2 -or $total -ne $three -or $clockJumps -gt 0 -or $shortIntervals -gt 0 -or $maxGap -gt ($step * 1.5 + 2))
}
