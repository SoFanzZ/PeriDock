#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName = 'Final')]
param(
    [Parameter(Mandatory = $true)][string]$Directory,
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
$step = if ($summary.PSObject.Properties['IntervalSeconds']) {
    [int]$summary.IntervalSeconds
} else { [math]::Round([double]$rows[1].ElapsedSeconds - [double]$rows[0].ElapsedSeconds) }
if ($step -le 0 -or $step -gt 600) { throw 'Invalid sampling interval.' }
$warmup = [math]::Min(300, [double]$summary.MeasuredSeconds * 0.1)
$start = [double]$rows[0].ElapsedSeconds
$steady = @($rows | Where-Object { [double]$_.ElapsedSeconds - $start -ge $warmup })
$window = [math]::Min(1800, [double]$summary.MeasuredSeconds * 0.25)
$first = @($steady | Where-Object { [double]$_.ElapsedSeconds - $start -le ($warmup + $window) })
$last = @($steady | Where-Object { [double]$_.ElapsedSeconds - $start -ge ([double]$summary.MeasuredSeconds - $window) })
$active = 0
$total = 0
$maxGap = 0
$missing = 0
$paused = 0
$both = 0
$three = 0
$noDevices = 0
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
    if ($null -ne $previous) {
        $gap = [double]$row.ElapsedSeconds - [double]$previous.ElapsedSeconds
        if ($gap -le 0 -or [double]$row.ProcessorSeconds -lt [double]$previous.ProcessorSeconds) {
            throw 'Counter order is invalid.'
        }
        $maxGap = [math]::Max([double]$maxGap, [double]$gap)
    }
    if ([double]$row.ElapsedSeconds - $start -lt $warmup) {
        $previous = $row
        continue
    }
    $healthy = $false
    $total++
    if ($panelCounters -and $row.PanelVisible -in 'True','False' -and $row.PanelTransitions -match '^\d+$') {
        $panelSamples++
        if ($row.PanelVisible -eq 'True') { $visibleSamples++ }
    }
    if ($row.Paused -eq 'True') { $paused++ }
    elseif (!$row.LastUpdatedUtc -or $row.Paused -ne 'False' -or
        [math]::Abs(([DateTimeOffset]$row.Utc - [DateTimeOffset]$row.LastUpdatedUtc).TotalSeconds) -gt 90) {
        $missing++
    } else {
        $healthy = $true
        $active++
        if ([int]$row.FreshDevices -eq 0) { $noDevices++ }
        if ($row.PSObject.Properties['BluetoothEvidence'] -and $row.BluetoothEvidence -match '^\d+$' -and
            [int]$row.BluetoothFresh -gt 0) { $null = $btTimes.Add([long]$row.BluetoothEvidence) }
        if ($row.PSObject.Properties['ReceiverEvidence'] -and $row.ReceiverEvidence -match '^\d+$' -and
            [int]$row.ReceiverFresh -gt 0) { $null = $receiverTimes.Add([long]$row.ReceiverEvidence) }
        if ([int]$row.BluetoothFresh -gt 0 -and [int]$row.ReceiverFresh -gt 0) { $both++ }
        if ([int]$row.FreshDevices -ge 3 -and [int]$row.FreshDevices -le 5) { $three++ }
        if ($previousHealthy -and $gap -le ($step * 1.5 + 2)) {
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
    $previous = $row
    $previousHealthy = $healthy
}

$runtime = @()
if ($rows[0].PSObject.Properties['Gen0'] -and $rows[0].PSObject.Properties['Gen2'] -and
    $rows[0].PSObject.Properties['ManagedMiB']) {
    $runtime = @($steady | Where-Object { $_.Gen0 -ne '' -and $_.Gen2 -ne '' -and $_.ManagedMiB -ne '' })
}
$handles = $steady | Measure-Object -Property Handles -Minimum -Maximum
$private = $steady | Measure-Object -Property PrivateMiB -Minimum -Maximum
[pscustomobject]@{
    Partial = [bool]$Partial
    MeasuredSeconds = $summary.MeasuredSeconds
    CleanExit = $summary.CleanExit
    Elevated = if ($summary.PSObject.Properties['Elevated']) { $summary.Elevated } else { $null }
    Samples = $rows.Count
    WarmupSeconds = [math]::Round($warmup, 2)
    SteadySamples = $total
    ActiveSamples = $active
    PausedSamples = $paused
    MissingHeartbeat = $missing
    NoFreshDeviceSamples = $noDevices
    BluetoothAndReceiverSamples = $both
    BluetoothEvidenceTimes = if ($rows[0].PSObject.Properties['BluetoothEvidence']) { $btTimes.Count } else { $null }
    ReceiverEvidenceTimes = if ($rows[0].PSObject.Properties['ReceiverEvidence']) { $receiverTimes.Count } else { $null }
    ThreeToFiveDeviceSamples = $three
    LongestStepSeconds = [math]::Round($maxGap, 3)
    AverageCpuPercent = $summary.AverageCpuPercent
    ActiveIntervalSeconds = [math]::Round($activeSeconds, 2)
    ActiveCpuPercent = if ($activeSeconds -gt 0) { [math]::Round(100 * $activeCpu / $activeSeconds / $summary.LogicalProcessors, 6) } else { $null }
    VisiblePanelSamples = if ($panelSamples) { $visibleSamples } else { $null }
    TrayOnlySeconds = if ($panelSamples) { [math]::Round($traySeconds, 2) } else { $null }
    TrayOnlyCpuPercent = if ($traySeconds -gt 0) { [math]::Round(100 * $trayCpu / $traySeconds / $summary.LogicalProcessors, 6) } else { $null }
    SteadyMinHandles = $handles.Minimum
    SteadyMaxHandles = $handles.Maximum
    SteadyMinPrivateMiB = $private.Minimum
    SteadyMaxPrivateMiB = $private.Maximum
    ManagedMedianMiB = if ($runtime.Count) { Get-PeriDockMedian $runtime ManagedMiB } else { $null }
    Gen0Delta = if ($runtime.Count -gt 1) { [int]$runtime[-1].Gen0 - [int]$runtime[0].Gen0 } else { $null }
    Gen2Delta = if ($runtime.Count -gt 1) { [int]$runtime[-1].Gen2 - [int]$runtime[0].Gen2 } else { $null }
    WindowSeconds = [math]::Round($window, 2)
    EarlyMedianWorkingSetMiB = Get-PeriDockMedian $first WorkingSetMiB
    LateMedianWorkingSetMiB = Get-PeriDockMedian $last WorkingSetMiB
    EarlyMedianPrivateMiB = Get-PeriDockMedian $first PrivateMiB
    LateMedianPrivateMiB = Get-PeriDockMedian $last PrivateMiB
    EarlyMedianHandles = Get-PeriDockMedian $first Handles
    LateMedianHandles = Get-PeriDockMedian $last Handles
    NeedsMoreCoverage = ($Partial -or $summary.MeasuredSeconds -lt 28800 -or !$summary.CleanExit -or
        $total -lt 2 -or $total -ne $three -or $maxGap -gt ($step * 1.5 + 2))
}
