#Requires -Version 7.0
[CmdletBinding()]
param([string]$Samples = "$PSScriptRoot/../docs/hardware-samples.csv",
    [string]$Comparisons = "$PSScriptRoot/../docs/hardware-comparisons.csv", [switch]$SelfTest)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# This is a curated table of physical samples, never a list of matching rules.
# Overlapping, different conclusions need human reconciliation in the evidence ledger.
function Get-PeriDockCoverage {
    param([object[]]$Rows, [object[]]$Checks = @())
    $cases = @{}
    foreach ($row in $Rows) {
        $model = ($row.model.Trim() -replace '\s+', ' ').ToUpperInvariant()
        if (!$model -or !$row.source.Trim() -or $row.kind -cnotin 'Mouse','Keyboard','Headset','Gamepad','Other' -or
            $row.link -cnotin 'Receiver','Cable','Bluetooth','BluetoothLE','NearLink','Usb','GamepadWireless','GamepadWired' -or
            $row.revision -notmatch '^([0-9A-F]{4}:[0-9A-F]{4}-)?([0-9A-F]{4}|Unknown)$' -or
            $row.result -cnotin 'Compared','Observed','Pending','Blocked','Unclassified' -or
            $row.firstRead -cnotin 'Automatic','Manual','Unrecorded','None' -or
            (($row.result -cin 'Compared','Observed') -eq ($row.firstRead -ceq 'None'))) {
            throw 'Incomplete or inconsistent sample. See docs/adapters.md.'
        }
        $key = $model + '|' + $row.link + '|' + $row.revision
        # A read alone is not a comparison. Match the reviewed evidence to this
        # model, channel, revision and source, never to a sibling connection.
        if ($row.result -ceq 'Compared') {
            $match = @($Checks | Where-Object {
                $_.model -ceq $row.model -and $_.kind -ceq $row.kind -and $_.link -ceq $row.link -and
                $_.revision -ceq $row.revision -and $_.source -ceq $row.source
            })
            if ($match.Count -ne 1 -or $match[0].cleanProfile -cne 'Pass' -or
                $match[0].distinctLevels -cnotmatch '^(?:[2-9]|[1-9][0-9]|10[01])$' -or
                $match[0].precision -cne 'Pass' -or $match[0].charging -cnotin 'Pass','NotReported' -or
                $match[0].recoveries -cnotmatch '^[1-9][0-9]+$' -or
                $match[0].win10 -cne 'Pass' -or $match[0].win11 -cne 'Pass') {
                throw "Missing, ambiguous or incomplete comparison for $key. See docs/adapters.md."
            }
        }
        if ($cases.ContainsKey($key)) {
            $prior = $cases[$key]
            if ($prior.result -cne $row.result -or $prior.firstRead -cne $row.firstRead -or $prior.kind -cne $row.kind) {
                throw 'Resolve inconsistent evidence before counting the same sample twice.'
            }
        }
        $cases[$key] = $row
    }
    foreach ($kind in 'Total','Mouse','Keyboard','Headset','Gamepad','Other') {
        $group = @($cases.Values | Where-Object { $kind -eq 'Total' -or $_.kind -eq $kind })
        $battery = @($group | Where-Object result -ne Unclassified)
        $compared = @($battery | Where-Object result -eq Compared).Count
        [pscustomobject]@{
            Kind = $kind
            Samples = $battery.Count
            Read = @($battery | Where-Object { $_.result -in 'Observed','Compared' }).Count
            Auto = @($battery | Where-Object firstRead -eq Automatic).Count
            Manual = @($battery | Where-Object firstRead -eq Manual).Count
            UnknownFirst = @($battery | Where-Object firstRead -eq Unrecorded).Count
            Pending = @($battery | Where-Object result -eq Pending).Count
            Blocked = @($battery | Where-Object result -eq Blocked).Count
            Excluded = $group.Count - $battery.Count
            Compared = $compared
            Percent = if ($battery.Count) { [Math]::Round(100.0 * $compared / $battery.Count, 2) } else { $null }
        }
    }
}
if ($SelfTest) {
    # The temporary examples below are isolated from the real input and never emitted.
    $rows = @(
        'model,kind,link,revision,result,firstRead,source'
        'synthetic A,Mouse,Cable,0001,Observed,Manual,fixture'
        'SYNTHETIC  A,Mouse,Cable,0001,Observed,Manual,fixture'
        'synthetic A,Mouse,Cable,0002,Blocked,None,fixture'
        'synthetic A,Mouse,Receiver,0001,Compared,Automatic,fixture'
        'synthetic B,Keyboard,Receiver,Unknown,Pending,None,fixture'
        'synthetic C,Keyboard,Usb,Unknown,Unclassified,None,fixture'
    ) | ConvertFrom-Csv
    $check = @(
        'model,kind,link,revision,source,cleanProfile,distinctLevels,precision,charging,recoveries,win10,win11'
        'synthetic A,Mouse,Receiver,0001,fixture,Pass,2,Pass,NotReported,10,Pass,Pass'
    ) | ConvertFrom-Csv
    $test = @(Get-PeriDockCoverage -Rows $rows -Checks @($check))
    if ($test[0].Samples -ne 4 -or $test[0].Read -ne 2 -or $test[0].Excluded -ne 1 -or
        $test[0].Percent -ne 25 -or $test[1].Samples -ne 3 -or $null -ne $test[3].Percent) {
        throw 'Coverage self-test failed.'
    }
    $wrongLink = $check.PSObject.Copy()
    $wrongLink.link = 'Cable'
    $missingOS = $check.PSObject.Copy()
    $missingOS.win11 = 'Pending'
    $one = $check.PSObject.Copy()
    $one.distinctLevels = '1'
    $few = $check.PSObject.Copy()
    $few.recoveries = '9'
    foreach ($invalid in @(), @($wrongLink), @($missingOS), @($one), @($few), @($check,$check)) {
        $rejected = $false
        try { $null = Get-PeriDockCoverage -Rows $rows -Checks $invalid }
        catch { if ($_.Exception.Message -like 'Missing, ambiguous or incomplete*') { $rejected = $true } else { throw } }
        if (!$rejected) { throw 'Unverified comparison was counted.' }
    }
    $rows[0].firstRead = 'Automatic'
    $rejected = $false
    try { $null = Get-PeriDockCoverage -Rows $rows -Checks @($check) }
    catch { if ($_.Exception.Message -like 'Resolve inconsistent*') { $rejected = $true } else { throw } }
    if (!$rejected) { throw 'Conflicting samples must be rejected.' }
}
$checks = @(if (Test-Path -LiteralPath $Comparisons -PathType Leaf) {
    Import-Csv -LiteralPath $Comparisons -Encoding utf8
})
Get-PeriDockCoverage -Rows @(Import-Csv -LiteralPath $Samples -Encoding utf8) -Checks $checks
