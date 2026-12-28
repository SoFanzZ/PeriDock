#Requires -Version 7.0
# Called before replacing a distribution file and again when verifying a pair.
function Read-PeriDockManifest([IO.Compression.ZipArchive]$Zip, [string]$Name) {
    $entry = $Zip.GetEntry("PeriDock/$Name")
    if (!$entry -or $entry.Length -gt 1MB) { throw "Invalid package manifest $Name" }
    $reader = [IO.StreamReader]::new($entry.Open())
    try { return ($reader.ReadToEnd() | ConvertFrom-Json -AsHashtable) }
    finally { $reader.Dispose() }
}

function Assert-PeriDockRuntime([IO.Compression.ZipArchive]$Zip, [bool]$Bundled, [string]$Version) {
    # Older portable archives are still compared in local retention checks.
    $prefix = if ($Zip.GetEntry('PeriDock/runtime/PeriDock.dll')) { 'runtime/' } else { '' }
    if ([bool]$Zip.GetEntry("PeriDock/${prefix}coreclr.dll") -ne $Bundled) { throw 'Wrong runtime variant.' }
    $frameworks = if ($Bundled) { 'includedFrameworks' } else { 'frameworks' }
    foreach ($entryPoint in 'PeriDock', 'PeriDock.Probe') {
        $deps = Read-PeriDockManifest $Zip "$prefix$entryPoint.deps.json"
        $options = (Read-PeriDockManifest $Zip "$prefix$entryPoint.runtimeconfig.json").runtimeOptions
        if ($deps.runtimeTarget.name -cnotmatch '/win-x64$' -or !$options.Contains($frameworks) -or
            $options.Contains('frameworks') -eq $options.Contains('includedFrameworks') -or
            'Microsoft.NETCore.App' -cnotin $options[$frameworks].name -or
            'Microsoft.WindowsDesktop.App' -cnotin $options[$frameworks].name) {
            throw "Unexpected runtime configuration for $entryPoint"
        }
        foreach ($module in $entryPoint, 'PeriDock.Adapters', 'PeriDock.Application', 'PeriDock.Core', 'PeriDock.Windows') {
            if (!$deps.libraries.Contains("$module/$Version") -or $deps.libraries["$module/$Version"].type -cne 'project') {
                throw "Unexpected version of $module in $entryPoint (expected $Version). Restore the solution for win-x64 before publishing."
            }
        }
    }
}
