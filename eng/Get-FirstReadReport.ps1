#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='Samples')]
param(
    [Parameter(Mandatory, ParameterSetName='Samples')][string]$Samples,
    [Parameter(Mandatory, ParameterSetName='SelfTest')][switch]$SelfTest
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# One first-run observation per version, OS, model, hardware revision and
# transport. Do not mix historical observations or replay fixtures with trials.
function Measure-PeriDockFirstRead {
    param([object[]]$Rows)
    if (!$Rows.Count) { throw 'No completed first-run observations.' }
    $seen = @{}
    foreach ($r in $Rows) {
        if ($r.version -cnotmatch '^\d+\.\d+\.\d+(?:-[a-z0-9.-]+)?$' -or
            $r.os -cnotin 'Win10','Win11' -or !$r.model.Trim() -or !$r.revision.Trim() -or !$r.source.Trim() -or
            $r.link -cnotin 'Receiver','Cable','Bluetooth','BluetoothLE','NearLink','Usb','GamepadWireless','GamepadWired' -or
            $r.defaultAwake -cne 'Yes' -or $r.independentRead -cnotin 'Yes','No','Unknown' -or
            $r.result -cnotin 'Percent','Approximate','Tier','ChargeOnly','Nearby','None','WrongDevice','WrongLevel' -or
            ($r.result -ceq 'None' -and $r.firstMs -ne '') -or
            ($r.result -cne 'None' -and ($r.firstMs -cnotmatch '^(0|[1-9][0-9]{0,4})$' -or [int]$r.firstMs -gt 60000))) {
            throw 'Invalid first-run observation. See docs/adapters.md.'
        }
        $key = @($r.version,$r.os,$r.model,$r.link,$r.revision) | ForEach-Object { $_.Trim() -replace '\s+', ' ' }
        $id = ConvertTo-Json -InputObject $key -Compress
        if ($seen.ContainsKey($id)) { throw 'Duplicate device/revision. Reconcile before counting.' }
        $seen[$id] = $true
    }
    foreach ($group in $Rows | Group-Object version,os) {
        foreach ($subset in 'All','IndependentlyReadable') {
            $items = @($group.Group | Where-Object { $subset -eq 'All' -or $_.independentRead -ceq 'Yes' })
            $levels = @($items | Where-Object { $_.result -cin 'Percent','Approximate','Tier' })
            $summary = [ordered]@{
                Version = $group.Group[0].version
                OS = $group.Group[0].os
                Sample = $subset
                Total = $items.Count
                By10s = @($levels | Where-Object { [int]$_.firstMs -le 10000 }).Count
                By60s = $levels.Count
            }
            foreach ($category in 'Percent','Approximate','Tier','ChargeOnly','Nearby','None','WrongDevice','WrongLevel') {
                $summary[$category] = @($items | Where-Object result -CEQ $category).Count
            }
            [pscustomobject]$summary
        }
    }
}

if (!$SelfTest) {
    Measure-PeriDockFirstRead -Rows @(Import-Csv -LiteralPath $Samples)
    return
}
$fixtures = @(
    'version,os,model,link,revision,defaultAwake,independentRead,result,firstMs,source'
    '0.0.0,Win10,Synthetic A,Cable,01,Yes,Yes,Percent,10000,test'
    '0.0.0,Win10,Synthetic A,Receiver,01,Yes,Unknown,Tier,60000,test'
    '0.0.0,Win10,Synthetic B,Bluetooth,01,Yes,Yes,Nearby,1200,test'
    '0.0.0,Win10,Synthetic C,BluetoothLE,01,Yes,Yes,WrongDevice,200,test'
    '0.0.0,Win10,Synthetic D,Usb,01,Yes,No,None,,test'
    '0.0.0,Win10,Synthetic E,Usb,01,Yes,Unknown,ChargeOnly,300,test'
    '0.0.0,Win11,Synthetic A,Cable,01,Yes,Unknown,Approximate,10001,test'
) | ConvertFrom-Csv
$result = @(Measure-PeriDockFirstRead $fixtures)
if ($result.Count -ne 4 -or $result[0].Total -ne 6 -or $result[0].By10s -ne 1 -or
    $result[0].By60s -ne 2 -or $result[0].WrongDevice -ne 1 -or $result[1].Total -ne 3 -or
    $result[1].By60s -ne 1 -or $result[2].By10s -ne 0 -or $result[3].Total -ne 0) {
    throw 'First-run reporting self-test failed.'
}
foreach ($value in '60001','-1','','duplicate','manual') {
    $case = $fixtures[0].PSObject.Copy()
    if ($value -eq 'manual') { $case.defaultAwake = 'No' }
    elseif ($value -ne 'duplicate') { $case.firstMs = $value }
    $duplicate = $value -eq 'duplicate'
    $rejected = $false
    try { $null = Measure-PeriDockFirstRead $(if ($duplicate) { $fixtures + $case } else { @($case) }) }
    catch {
        if ($_.Exception.Message -notlike $(if ($duplicate) { 'Duplicate*' } else { 'Invalid*' })) { throw }
        $rejected = $true
    }
    if (!$rejected) { throw 'Invalid or duplicate first-run observation accepted.' }
}
'First-run reporting self-test passed (synthetic only).'
