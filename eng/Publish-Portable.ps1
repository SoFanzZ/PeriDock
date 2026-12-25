#Requires -Version 7.0
[CmdletBinding()]
param([switch]$NoRestore, [switch]$FrameworkDependent)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $root 'artifacts'
$output = Join-Path $artifacts 'distribution'
$variant = if ($FrameworkDependent) { 'desktop-runtime' } else { 'self-contained' }
$work = Join-Path $artifacts ('pack-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $work 'PeriDock'
$probe = Join-Path $work 'probe'

function Invoke-PeriDockSdk {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "SDK command failed ($LASTEXITCODE)" }
}

function Copy-PeriDockNotice {
    param([string]$Package, [string]$SourceFile, [string]$DestFile)
    $entry = @($deps.libraries.Keys | Where-Object { $_ -like "runtimepack.$Package/*" })
    if ($entry.Count -ne 1) { throw "Cannot identify runtime pack $Package" }
    $version = $entry[0].Split('/')[1]
    foreach ($folder in $assets.packageFolders.Keys) {
        $source = Join-Path $folder "$Package/$version/$SourceFile"
        if (Test-Path -LiteralPath $source -PathType Leaf) {
            Copy-Item -LiteralPath $source -Destination (Join-Path $notices $DestFile)
            return
        }
    }
    throw "Cannot find $Package/$version/$SourceFile"
}

Push-Location -LiteralPath $root
try {
    if (-not $NoRestore) {
        Invoke-PeriDockSdk -Arguments @('restore', 'PeriDock.slnx', '-r', 'win-x64')
    }
    $options = @('-c','Release','-r','win-x64','--no-restore','--self-contained',(!$FrameworkDependent).ToString(),
        '-p:DebugType=None','-p:DebugSymbols=false','-p:SatelliteResourceLanguages=zh-Hans','-v:q')
    Invoke-PeriDockSdk -Arguments (@('publish','src/PeriDock.Desktop','-o',$app) + $options)
    Invoke-PeriDockSdk -Arguments (@('publish','tools/PeriDock.Probe','-o',$probe) + $options)
    # Ship one copy of each identical dependency. Differing files must never be silently overwritten.
    foreach ($item in Get-ChildItem -LiteralPath $probe -Recurse -File) {
        $relative = [IO.Path]::GetRelativePath($probe, $item.FullName)
        $target = Join-Path $app $relative
        if (Test-Path -LiteralPath $target) {
            if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash) {
                throw "Conflicting publish output $relative"
            }
        } else {
            $null = New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force
            Copy-Item -LiteralPath $item.FullName -Destination $target
        }
    }
    $deps = Get-Content -LiteralPath "$app/PeriDock.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    $assets = Get-Content -LiteralPath 'src/PeriDock.Desktop/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $version = @($deps.libraries.Keys | Where-Object { $_ -match '^PeriDock/' })[0].Split('/')[1]
    $notices = Join-Path $app 'notices'
    $null = New-Item -ItemType Directory -Path $notices -Force
    if (-not $FrameworkDependent) {
        Copy-PeriDockNotice 'microsoft.netcore.app.runtime.win-x64' 'LICENSE.TXT' 'dotnet-LICENSE.txt'
        Copy-PeriDockNotice 'microsoft.netcore.app.runtime.win-x64' 'THIRD-PARTY-NOTICES.TXT' 'dotnet-THIRD-PARTY.txt'
        Copy-PeriDockNotice 'microsoft.windowsdesktop.app.runtime.win-x64' 'LICENSE' 'desktop-LICENSE.txt'
    }
    Copy-Item -LiteralPath 'docs/references.md' -Destination $notices
    Copy-Item -LiteralPath 'docs/portable.md' -Destination "$app/README.md"
    & "$PSScriptRoot/New-UserGuide.ps1" -Source "$root/docs/portable.md" -Destination "$app/guide.html" -Version $version
    Copy-Item -LiteralPath 'docs/compatibility.md','docs/known-issues.md','docs/validation.md','docs/references.md','docs/v1-progress.md','docs/distribution.md' -Destination $app
    Copy-Item -LiteralPath 'eng/Measure-PeriDock.ps1','eng/Get-MeasurementReport.ps1','eng/ProgramIdentity.ps1','docs/acceptance.md' -Destination $app
    Copy-Item -LiteralPath 'eng/WinRT-LICENSE.txt' -Destination $notices
    if (-not $FrameworkDependent -and !(Test-Path -LiteralPath "$app/coreclr.dll")) { throw 'Runtime is absent.' }
    foreach ($file in 'PeriDock.exe','PeriDock.Probe.exe','PeriDock.Windows.dll','WinRT.Runtime.dll','Microsoft.Windows.SDK.NET.dll') {
        if (!(Test-Path -LiteralPath "$app/$file")) { throw "Output missing $file" }
    }
    if (Get-ChildItem -LiteralPath $app -File -Recurse -Include '*.pdb','*.log','*.trx','settings.json*','history-v1.json*',
        '*Tests.dll','*TimeProvider.Testing*','xunit*','testhost*','PeriDock.Benchmarks*','monitor.json*','samples.csv') {
        throw 'Unexpected debug artifacts or state in package'
    }
    $null = New-Item -ItemType Directory -Path $output -Force
    $name = "PeriDock-$version-win-x64-$variant.zip"
    $temporaryZip = Join-Path $work $name
    [IO.Compression.ZipFile]::CreateFromDirectory($app, $temporaryZip, [IO.Compression.CompressionLevel]::Optimal, $true)
    $archive = [IO.Compression.ZipFile]::OpenRead($temporaryZip)
    try {
        if (!$archive.GetEntry('PeriDock/PeriDock.exe') -or !$archive.GetEntry('PeriDock/PeriDock.Probe.exe')) {
            throw 'Archive verification failed.'
        }
    } finally { $archive.Dispose() }
    $zip = Join-Path $output $name
    Copy-Item -LiteralPath $temporaryZip -Destination $zip -Force
    $sha = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$zip.sha256" -Value "$sha  $name" -Encoding ascii
    & "$PSScriptRoot/Limit-PreviewHistory.ps1"
    Write-Output "$zip ($([math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 2)) MiB)"
    Write-Output "SHA256 $sha"
} finally {
    Pop-Location
    # Only remove our fresh, generated staging directory, never an existing release or user config.
    if (Test-Path -LiteralPath $work) {
        $resolved = (Resolve-Path -LiteralPath $work).Path
        if ((Split-Path -Parent $resolved) -eq (Resolve-Path -LiteralPath $artifacts).Path -and
            (Split-Path -Leaf $resolved) -match '^pack-[a-f0-9]{32}$' -and
            !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
