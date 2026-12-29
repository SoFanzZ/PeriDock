#Requires -Version 5.1
[CmdletBinding()]
param(
    # Leave up to one 10-minute sampling interval before the first steady observation.
    [ValidateRange(5, 172800)][int]$DurationSeconds = 29400,
    [ValidateRange(5, 600)][int]$IntervalSeconds = 60,
    [string]$Exe = (Join-Path $PSScriptRoot '..\PeriDock.exe'),
    [switch]$NormalMonitoring
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$exePath = (Resolve-Path -LiteralPath $Exe).Path
if ((Split-Path -Leaf $exePath) -ne 'PeriDock.exe') { throw 'Use the PeriDock desktop executable.' }
if (Get-Process -Name PeriDock -ErrorAction SilentlyContinue) {
    throw 'Exit the existing PeriDock instance first. It will not be stopped by this script.'
}
. (Join-Path $PSScriptRoot 'ProgramIdentity.ps1')
$appDirectory = Split-Path -Parent $exePath
$hashes = Get-PeriDockProgramHashes -Directory $appDirectory
$appVersion = (Get-Item -LiteralPath $exePath).VersionInfo.ProductVersion
$folder = Join-Path $appDirectory ('measurements\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
$null = New-Item -ItemType Directory -Path $folder
$csv = Join-Path $folder 'samples.csv'
$state = Join-Path $folder 'monitor.json'
$started = [DateTimeOffset]::UtcNow
$launch = @('--background','--measure')
if ($NormalMonitoring) { $launch += '--measure-normal' }
$app = Start-Process -FilePath $exePath -WorkingDirectory $folder -ArgumentList $launch -WindowStyle Hidden -PassThru
$timer = [Diagnostics.Stopwatch]::StartNew()
$csvArgs = @{ LiteralPath = $csv; Append = $true; Encoding = 'UTF8' }
if ($PSVersionTable.PSVersion.Major -lt 6) { $csvArgs.NoTypeInformation = $true }
$samples = 0
$wasElevated = $null
$firstCpu = 0
$lastCpu = 0
$firstSecond = 0
$seconds = 0
$logicalCpus = [Environment]::ProcessorCount
try {
    while ($true) {
        if ($app.HasExited) { throw "PeriDock exited before sampling completed, exit code $($app.ExitCode)" }
        $app.Refresh()
        $seconds = $timer.Elapsed.TotalSeconds
        $lastCpu = $app.TotalProcessorTime.TotalSeconds
        if (!$samples) {
            $firstCpu = $lastCpu
            $firstSecond = $seconds
            $nextSample = $seconds
            $deadline = $seconds + $DurationSeconds
        }
        $health = $null
        if (Test-Path -LiteralPath $state) {
            try { $health = Get-Content -LiteralPath $state -Raw -Encoding utf8 | ConvertFrom-Json } catch { $health = $null }
        }
        if ($health -and $health.PSObject.Properties['elevated'] -and $health.elevated -is [bool]) {
            $wasElevated = $health.elevated
        }
        $runtimeCounters = $health -and $health.PSObject.Properties['managedBytes'] -and
            $health.PSObject.Properties['gen0'] -and $health.PSObject.Properties['gen2'] -and
            $health.PSObject.Properties['poolThreads']
        $panelCounters = $health -and $health.PSObject.Properties['panelVisible'] -and
            $health.PSObject.Properties['panelTransitions']
        $traffic = $health -and $health.PSObject.Properties['normalMonitoring']
        if ($health -and $NormalMonitoring -and (!$traffic -or $health.normalMonitoring -ne $true)) {
            throw 'Normal monitoring is not supported by this build.'
        }
        $row = [pscustomobject]@{
            NormalMonitoring = if ($traffic) { $health.normalMonitoring } else { $null }
            FirstFreshMs = if ($traffic) { $health.firstFreshMs } else { $null }
            FirstSampleMs = if ($traffic) { $health.firstSampleMs } else { $null }
            AcceptedWakeHints = if ($traffic) { $health.acceptedWakeHints } else { $null }
            HidWrites = if ($traffic) { $health.hidWrites } else { $null }
            HidFeatureGets = if ($traffic) { $health.hidFeatureGets } else { $null }
            Utc = [DateTimeOffset]::UtcNow.ToString('O')
            ElapsedSeconds = [math]::Round($seconds, 3)
            ProcessorSeconds = [math]::Round($lastCpu, 4)
            WorkingSetMiB = [math]::Round($app.WorkingSet64/1MB, 3)
            PrivateMiB = [math]::Round($app.PrivateMemorySize64/1MB, 3)
            Handles = $app.HandleCount
            Threads = $app.Threads.Count
            PanelVisible = if ($panelCounters) { $health.panelVisible } else { $null }
            PanelTransitions = if ($panelCounters) { $health.panelTransitions } else { $null }
            PoolThreads = if ($runtimeCounters) { $health.poolThreads } else { $null }
            ManagedMiB = if ($runtimeCounters -and $health.managedBytes -gt 0) { [math]::Round($health.managedBytes/1MB, 3) } else { $null }
            Gen0 = if ($runtimeCounters) { $health.gen0 } else { $null }
            Gen2 = if ($runtimeCounters) { $health.gen2 } else { $null }
            FreshDevices = if ($health) { $health.fresh } else { $null }
            BluetoothFresh = if ($health) { $health.bluetooth } else { $null }
            ReceiverFresh = if ($health) { $health.receiver } else { $null }
            DirectlySampled = if ($health) { $health.measured } else { $null }
            BluetoothEvidence = if ($health) { $health.bluetoothEvidence } else { $null }
            ReceiverEvidence = if ($health) { $health.receiverEvidence } else { $null }
            LastUpdatedUtc = if ($health) { [DateTimeOffset]::FromUnixTimeSeconds([long]$health.utcSeconds).ToString("O") } else { $null }
            Paused = if ($health) { $health.paused } else { $null }
        }
        $row | Export-Csv @csvArgs
        $samples++
        if ($seconds -ge $deadline) { break }
        # Anchor to the first sample instead of adding CSV/heartbeat overhead every
        # interval. Skip missed ticks and wait for fractional seconds at the end.
        do { $nextSample += $IntervalSeconds } while ($nextSample -le $seconds)
        $due = [math]::Min([double]$nextSample, [double]$deadline)
        while ($true) {
            $milliseconds = [math]::Ceiling(1000.0 * ($due - $timer.Elapsed.TotalSeconds))
            if ($milliseconds -le 0) { break }
            if ($app.WaitForExit([int]$milliseconds)) { throw 'Desktop was closed during sampling.' }
        }
    }
} finally {
    if (!$app.HasExited) {
        $quit = Start-Process -FilePath $exePath -ArgumentList '--exit' -WindowStyle Hidden -PassThru
        $null = $quit.WaitForExit(10000)
        $quit.Dispose()
        if (!$app.WaitForExit(12000)) { Write-Warning 'Graceful exit timeout. The application was not killed.' }
    }
    $success = $app.HasExited -and $app.ExitCode -eq 0
    $app.Dispose()
    if ($samples -gt 1 -and $seconds -gt $firstSecond) {
        $cpu = 100 * ($lastCpu - $firstCpu) / ($seconds - $firstSecond) / $logicalCpus
        $unchanged = $false
        try {
            $after = Get-PeriDockProgramHashes -Directory $appDirectory
            $unchanged = Test-PeriDockProgramHashes -Recorded $hashes -Actual $after
        } catch { Write-Warning 'Application files could not be rechecked.' }
        $summary = [pscustomobject]@{
            StartedUtc = $started.ToString('O')
            NormalMonitoring = [bool]$NormalMonitoring
            TargetSeconds = $DurationSeconds
            IntervalSeconds = $IntervalSeconds
            AppVersion = $appVersion
            AppDllSha256 = $hashes.'PeriDock.dll'
            ProgramHashes = $hashes
            ProgramUnchanged = $unchanged
            MeasuredSeconds = [math]::Round($seconds - $firstSecond, 2)
            Samples = $samples
            LogicalProcessors = $logicalCpus
            AverageCpuPercent = [math]::Round($cpu, 5)
            Elevated = $wasElevated
            OperatingSystem = [Environment]::OSVersion.Version.ToString()
            CleanExit = $success
        }
        $summary | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $folder 'summary.json') -Encoding UTF8
        $summary
        Write-Output "Measurements: $csv"
    }
}
