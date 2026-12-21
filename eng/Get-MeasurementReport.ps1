#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$Directory)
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
$summary = Get-Content -LiteralPath (Join-Path $Directory 'summary.json') -Raw | ConvertFrom-Json
if ($rows.Count -lt 2 -or $summary.Samples -ne $rows.Count -or $summary.LogicalProcessors -lt 1 -or
    $summary.MeasuredSeconds -le 0 -or [math]::Abs([double]$rows[-1].ElapsedSeconds -
        [double]$rows[0].ElapsedSeconds - [double]$summary.MeasuredSeconds) -gt 0.02) {
    throw 'Missing or inconsistent samples.'
}
$step = if ($summary.PSObject.Properties['IntervalSeconds']) {
    [int]$summary.IntervalSeconds
} else { [math]::Ceiling([double]$rows[1].ElapsedSeconds - [double]$rows[0].ElapsedSeconds) }
if ($step -le 0) { throw 'Invalid sampling interval.' }
$warmup = [math]::Min(300, [double]$summary.MeasuredSeconds * 0.1)
$steady = @($rows | Where-Object { [double]$_.ElapsedSeconds -ge $warmup })
$window = [math]::Min(1800, [double]$summary.MeasuredSeconds * 0.25)
$first = @($steady | Where-Object { [double]$_.ElapsedSeconds -le ($warmup + $window) })
$last = @($steady | Where-Object { [double]$_.ElapsedSeconds -ge ([double]$summary.MeasuredSeconds - $window) })
$active = 0
$total = 0
$maxGap = 0
$missing = 0
$paused = 0
$both = 0
$three = 0
$noDevices = 0
$activeCpu = 0.0
$activeSeconds = 0.0
$previous = $null
$previousHealthy = $false
foreach ($row in $steady) {
    $gap = 0
    if ($null -ne $previous) {
        $gap = [double]$row.ElapsedSeconds - [double]$previous.ElapsedSeconds
        if ($gap -le 0 -or [double]$row.ProcessorSeconds -lt [double]$previous.ProcessorSeconds) {
            throw 'Counter order is invalid.'
        }
        $maxGap = [math]::Max([double]$maxGap, [double]$gap)
    }
    $healthy = $false
    $total++
    if ($row.Paused -eq 'True') { $paused++ }
    elseif (!$row.LastUpdatedUtc -or $row.Paused -ne 'False' -or
        [math]::Abs(([DateTimeOffset]$row.Utc - [DateTimeOffset]$row.LastUpdatedUtc).TotalSeconds) -gt 90) {
        $missing++
    } else {
        $healthy = $true
        $active++
        if ([int]$row.FreshDevices -eq 0) { $noDevices++ }
        if ([int]$row.BluetoothFresh -gt 0 -and [int]$row.ReceiverFresh -gt 0) { $both++ }
        if ([int]$row.FreshDevices -ge 3 -and [int]$row.FreshDevices -le 5) { $three++ }
        if ($previousHealthy -and $gap -le ($step * 1.5 + 2)) {
            $activeCpu += [double]$row.ProcessorSeconds - [double]$previous.ProcessorSeconds
            $activeSeconds += $gap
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
    ThreeToFiveDeviceSamples = $three
    LongestStepSeconds = [math]::Round($maxGap, 3)
    AverageCpuPercent = $summary.AverageCpuPercent
    ActiveIntervalSeconds = [math]::Round($activeSeconds, 2)
    ActiveCpuPercent = if ($activeSeconds -gt 0) { [math]::Round(100 * $activeCpu / $activeSeconds / $summary.LogicalProcessors, 6) } else { $null }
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
    NeedsMoreCoverage = ($summary.MeasuredSeconds -lt 28800 -or !$summary.CleanExit -or
        $total -lt 2 -or $total -ne $three -or $maxGap -gt ($step * 1.5 + 2))
}
