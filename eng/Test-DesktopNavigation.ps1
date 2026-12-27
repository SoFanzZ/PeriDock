#Requires -Version 7.0
# Opt-in interactive check for a running Measure-PeriDock session on a personal PC.
# -Navigate opens and hides the panel. No global keystrokes, settings changes or device labels.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory,
      [Parameter(Mandatory)][ValidatePattern('^\d{8}-\d{6}$')][string]$MeasurementId,
      [switch]$Duplicate,
      [switch]$Navigate,
      [switch]$Search)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (!$IsWindows) { throw 'Windows desktop required.' }
if ($Search -and !$Navigate) { throw 'The optional search check requires -Navigate.' }
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$exe = (Get-Item -LiteralPath (Join-Path $Directory 'PeriDock.exe')).FullName
$Heartbeat = Join-Path $Directory "measurements/$MeasurementId/monitor.json"
$live = @(Get-Process -Name PeriDock -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
if ($live.Count -ne 1) { throw 'Expected a single measured instance.' }
$target = $live[0].Id
function Get-PeriDockHeartbeat {
    $state = Get-Content -Raw -LiteralPath $Heartbeat | ConvertFrom-Json
    $age = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() - $state.utcSeconds
    if ($age -lt -5 -or $age -gt 90) { throw 'Measurement heartbeat is stale.' }
    return $state
}
function Invoke-PeriDockSecondInstance([string]$Argument) {
    if ($live[0].HasExited) { throw 'Original session ended.' }
    $proc = Start-Process -FilePath $exe -ArgumentList $Argument -PassThru -WindowStyle Hidden
    try {
        if (!$proc.WaitForExit(12000) -or $proc.ExitCode -ne 0) { throw 'Second process did not exit cleanly.' }
        if ($live[0].HasExited) { throw 'Lost original instance.' }
    } finally { $proc.Dispose() }
}
function Find-PeriDockPanel {
    $filter = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty,$target)
    $windows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $filter)
    foreach ($window in $windows) {
        if ($window.Current.Name -like 'PeriDock*' -and $window.Current.BoundingRectangle.Width -gt 200) { return $window }
    }
    return $null
}
function Get-PeriDockControl([string]$Name) {
    $filter = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty,$Name)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($timer.Elapsed.TotalSeconds -lt 4) {
        $window = Find-PeriDockPanel
        if ($null -ne $window) {
            $controls=$window.FindAll([System.Windows.Automation.TreeScope]::Descendants,$filter)
            foreach ($control in $controls) {
                if ($control.Current.ProcessId -ne $target) {continue}
                if ($control.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button) {continue}
                if (!$control.Current.IsOffscreen -and $control.Current.IsEnabled) {return $control}
            }
        }
        Start-Sleep -Milliseconds 150
    }
    throw "Control not available in PeriDock $Name"
}
function Invoke-PeriDockButton([string]$Name) {
    $item = Get-PeriDockControl $Name
    $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 260
    "Invoked $Name"
}
function Test-PeriDockSearch {
    Invoke-PeriDockButton '搜索全部设备'
    Invoke-PeriDockButton '退出搜索'
    $null = Get-PeriDockControl '搜索全部设备'
}
try {
    $initial = Get-PeriDockHeartbeat
    if ($initial.utcSeconds -lt ([DateTimeOffset]$live[0].StartTime).ToUnixTimeSeconds()) {
        throw 'Heartbeat belongs to an earlier session.'
    }
    "Startup: Visible=$($initial.panelVisible), transitions=$($initial.panelTransitions), paused=$($initial.paused), valid=$($initial.fresh)"
    if ($Duplicate) {
        Invoke-PeriDockSecondInstance '--background'
        $other = Get-PeriDockHeartbeat
        if ($initial.panelTransitions -ne $other.panelTransitions) { throw 'Second background instance changed visibility.' }
        'Duplicate background process returned without changing panel visibility.'
    }
    if ($Navigate) {
        if ($initial.panelVisible -or $initial.paused) { throw 'Panel in use or session paused. Skipping navigation.' }
        Invoke-PeriDockSecondInstance '--open'
        try {
            $null = Get-PeriDockControl '设置'
            $panel = Find-PeriDockPanel
            $r = $panel.Current.BoundingRectangle
            "Located product panel with dimensions $($r.Width) x $($r.Height)."
            if ($Search) { Test-PeriDockSearch }
            Invoke-PeriDockButton '设置'
            $null = Get-PeriDockControl '使用手册'
            Invoke-PeriDockButton '选择任务栏设备'
            $null = Get-PeriDockControl '调整屏幕与位置'
            # Count controls without recording device names, colors or values. Do not toggle a device.
            $byId = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'ColorButton')
            $controls = (Find-PeriDockPanel).FindAll([System.Windows.Automation.TreeScope]::Descendants,$byId)
            $shown = @($controls | Where-Object { $_.Current.ProcessId -eq $target -and !$_.Current.IsOffscreen })
            if ($controls.Count -gt 0 -and $shown.Count -eq 0 -and $r.Height -ge 550) {
                throw 'All taskbar choices are out of view after expanding.'
            }
            "Visible taskbar color controls: $($shown.Count) / $($controls.Count)"
            Invoke-PeriDockButton '选择任务栏设备'
            Invoke-PeriDockButton '返回'
            Invoke-PeriDockButton '管理设备'
            if ($Search) { Test-PeriDockSearch }
            Invoke-PeriDockButton '返回面板'
            Invoke-PeriDockButton '收起面板'
        } finally {
            if (!$live[0].HasExited -and (Get-PeriDockHeartbeat).panelVisible) {
                try { Invoke-PeriDockButton '收起面板' } catch { Write-Warning 'Please close the panel manually.' }
            }
        }
        $last = Get-PeriDockHeartbeat
        if ($last.panelVisible -or $last.panelTransitions -lt ($initial.panelTransitions+2)) {throw 'Did not observe open-close.'}
        'Open, navigation, help control, management and hide passed.'
    }
} finally { $live[0].Dispose() }
