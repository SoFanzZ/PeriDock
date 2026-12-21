# Both sampler and verifier use this fixed list. Never read a path from a measurement report.
function Get-PeriDockProgramHashes {
    param([Parameter(Mandatory = $true)][string]$Directory)
    $files = @('PeriDock.exe','PeriDock.dll','PeriDock.Core.dll','PeriDock.Adapters.dll',
        'PeriDock.Application.dll','PeriDock.Windows.dll','PeriDock.deps.json','PeriDock.runtimeconfig.json',
        'Microsoft.Windows.SDK.NET.dll','WinRT.Runtime.dll')
    if (Test-Path -LiteralPath (Join-Path $Directory 'coreclr.dll') -PathType Leaf) {
        $files += 'coreclr.dll','PresentationFramework.dll'
    }
    $hashes = [ordered]@{}
    foreach ($name in $files) {
        $item = Get-Item -LiteralPath (Join-Path $Directory $name) -ErrorAction Stop
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Expected a local application file.'
        }
        $hashes[$name] = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
    }
    return [pscustomobject]$hashes
}

function Test-PeriDockProgramHashes {
    param([Parameter(Mandatory = $true)]$Recorded, [Parameter(Mandatory = $true)]$Actual)
    if (@($Recorded.PSObject.Properties).Count -ne @($Actual.PSObject.Properties).Count) { return $false }
    foreach ($item in $Actual.PSObject.Properties) {
        $value = $Recorded.PSObject.Properties[$item.Name]
        if (!$value -or $value.Value -isnot [string] -or $value.Value -notmatch '^[a-f0-9]{64}$' -or
            $value.Value -ne $item.Value) { return $false }
    }
    return $true
}
