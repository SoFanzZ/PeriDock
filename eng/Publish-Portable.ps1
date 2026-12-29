#Requires -Version 7.0
[CmdletBinding()]
param(
    [switch]$NoRestore,
    [switch]$FrameworkDependent,
    [ValidatePattern('\A[0-9A-Fa-f]{40}\z')][string]$SigningThumbprint
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/PortableManifest.ps1"
. "$PSScriptRoot/Publisher.ps1"
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$artifacts = Join-Path $root 'artifacts'
$output = Join-Path $artifacts 'distribution'
$stage = Join-Path $artifacts ('pack-' + [guid]::NewGuid().ToString('N'))
$version = ([xml](Get-Content -LiteralPath "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -cnotmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$') { throw 'Invalid project version.' }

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

function New-PeriDockVariant([bool]$FrameworkDependent) {
    $variant = if ($FrameworkDependent) { 'desktop-runtime' } else { 'self-contained' }
    $work = Join-Path $stage $variant
    $app = Join-Path $work 'PeriDock'
    $runtime = Join-Path $app 'runtime'
    $docs = Join-Path $app 'docs'
    $tools = Join-Path $app 'tools'
    $null = New-Item -ItemType Directory -Path $runtime,$docs,$tools -Force
    $options = @('-c','Release','-r','win-x64','--no-restore','--self-contained',(!$FrameworkDependent).ToString(),
        "-p:CustomAfterMicrosoftCommonTargets=$PSScriptRoot\PortableHost.targets",
        "-p:PeriDockPublishRoot=$work\build",'-p:DebugType=none','-p:DebugSymbols=false','-p:SatelliteResourceLanguages=zh-Hans','-v:q')
    foreach ($project in 'src/PeriDock.Desktop','tools/PeriDock.Probe') {
        $probe = $project -eq 'tools/PeriDock.Probe'
        $published = Join-Path $work (Split-Path -Leaf $project)
        $hostDir = if ($probe) { $tools } else { $app }
        $relativeRuntime = if ($probe) { '..\runtime' } else { 'runtime' }
        Invoke-PeriDockSdk -Arguments (@('publish',$project,'-o',$published,
            "-p:PeriDockHostDir=$hostDir","-p:PeriDockRuntimePath=$relativeRuntime") + $options)
        # The two SDK-generated launchers above replace the flat-layout hosts.
        # Keep one shared runtime and reject differing copies of any dependency.
        foreach ($item in Get-ChildItem -LiteralPath $published -Recurse -File) {
            $relative = [IO.Path]::GetRelativePath($published, $item.FullName)
            if ($relative -cin 'PeriDock.exe','PeriDock.Probe.exe') { continue }
            $target = Join-Path $runtime $relative
            if (Test-Path -LiteralPath $target) {
                if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $item.FullName).Hash) {
                    throw "Conflicting publish output $relative"
                }
            } else {
                $null = New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force
                Copy-Item -LiteralPath $item.FullName -Destination $target
            }
        }
    }
    $deps = Get-Content -LiteralPath "$runtime/PeriDock.deps.json" -Raw | ConvertFrom-Json -AsHashtable
    $assets = Get-Content -LiteralPath 'src/PeriDock.Desktop/obj/project.assets.json' -Raw | ConvertFrom-Json -AsHashtable
    $notices = Join-Path $app 'notices'
    $null = New-Item -ItemType Directory -Path $notices -Force
    if (-not $FrameworkDependent) {
        Copy-PeriDockNotice 'microsoft.netcore.app.runtime.win-x64' 'LICENSE.TXT' 'dotnet-LICENSE.txt'
        Copy-PeriDockNotice 'microsoft.netcore.app.runtime.win-x64' 'THIRD-PARTY-NOTICES.TXT' 'dotnet-THIRD-PARTY.txt'
        Copy-PeriDockNotice 'microsoft.windowsdesktop.app.runtime.win-x64' 'LICENSE' 'desktop-LICENSE.txt'
    }
    Copy-Item -LiteralPath 'docs/references.md' -Destination $notices
    Copy-Item -LiteralPath 'eng/Protocol-LICENSES.txt' -Destination $notices
    Copy-Item -LiteralPath 'docs/protocol-sources.md','docs/compatibility-work.md','docs/hid-catalog.md','docs/field-check.md','docs/devices.md' -Destination $docs
    Copy-Item -LiteralPath 'docs/beta-testing.md' -Destination $docs
    Copy-Item -LiteralPath 'docs/coverage-beta11.md','docs/coverage-beta10.md','docs/taskbar-beta9.md','docs/drivercore-beta9.md','docs/logitech-beta9.md','docs/passive-beta9.md' -Destination $docs
    Copy-Item -LiteralPath 'docs/portable.md' -Destination "$docs/README.md"
    & "$PSScriptRoot/New-UserGuide.ps1" -Source "$root/docs/portable.md" -Destination "$docs/guide.html" -Version $version
    & "$PSScriptRoot/New-CompatibilityGuide.ps1" -Destination "$docs/compatibility.html" | Out-Host
    Copy-Item -LiteralPath 'docs/compatibility.md','docs/known-issues.md','docs/validation.md','docs/references.md','docs/v1-progress.md','docs/distribution.md','docs/release.md','docs/acceptance.md' -Destination $docs
    foreach ($script in 'Measure-PeriDock.ps1','Get-MeasurementReport.ps1','ProgramIdentity.ps1') {
        $source = [IO.File]::ReadAllText("$root/eng/$script")
        [IO.File]::WriteAllText("$tools/$script", ($source -replace '\r?\n', [Environment]::NewLine))
    }
    Copy-Item -LiteralPath 'eng/WinRT-LICENSE.txt' -Destination $notices
    & "$PSScriptRoot/Test-Documentation.ps1" -PortableDirectory $app
    if (-not $FrameworkDependent -and !(Test-Path -LiteralPath "$runtime/coreclr.dll")) { throw 'Runtime is absent.' }
    foreach ($file in 'PeriDock.exe','tools/PeriDock.Probe.exe','runtime/PeriDock.Windows.dll','runtime/WinRT.Runtime.dll','runtime/Microsoft.Windows.SDK.NET.dll') {
        if (!(Test-Path -LiteralPath "$app/$file")) { throw "Output missing $file" }
    }
    if (Get-ChildItem -LiteralPath $app -File -Recurse -Include '*.pdb','*.log','*.trx','settings.json*','history-v1.json*',
        '*Tests.dll','*TimeProvider.Testing*','xunit*','testhost*','PeriDock.Benchmarks*','monitor.json*','samples.csv') {
        throw 'Unexpected debug artifacts or state in package'
    }
    # Check managed project outputs only. Framework runtime binaries carry their
    # own debugging records and are copied verbatim from Microsoft's runtime pack.
    foreach ($dll in Get-ChildItem -LiteralPath $runtime -File -Filter 'PeriDock*.dll') {
        $stream = [IO.File]::OpenRead($dll.FullName)
        try {
            $pe = [Reflection.PortableExecutable.PEReader]::new($stream)
            try {
                if ($pe.ReadDebugDirectory() | Where-Object { $_.Type -in 'CodeView','EmbeddedPortablePdb' }) {
                    throw "Unexpected debug symbols in $($dll.Name)"
                }
            } finally { $pe.Dispose() }
        } finally { $stream.Dispose() }
    }
    if ($certificate) { Set-PeriDockPayloadSignatures $app $certificate $signedFiles }
    $name = "PeriDock-$version-win-x64-$variant.zip"
    $temporaryZip = Join-Path $stage $name
    [IO.Compression.ZipFile]::CreateFromDirectory($app, $temporaryZip, [IO.Compression.CompressionLevel]::Optimal, $true)
    $archive = [IO.Compression.ZipFile]::OpenRead($temporaryZip)
    try {
        if (!$archive.GetEntry('PeriDock/PeriDock.exe') -or !$archive.GetEntry('PeriDock/tools/PeriDock.Probe.exe')) {
            throw 'Archive verification failed.'
        }
        # The SDK can publish stale project references with -NoRestore after a version change.
        Assert-PeriDockRuntime $archive (!$FrameworkDependent) $version
        if ($certificate) { Assert-PeriDockArchivePublisher $archive $SigningThumbprint }
    } finally { $archive.Dispose() }
}

# A signed full build produces both variants in one staging directory. The
# shared files are signed only once. The existing byte-for-byte check still applies.
$certificate = $null
$signedFiles = @{}
Push-Location -LiteralPath $root
try {
    if ($PSBoundParameters.ContainsKey('SigningThumbprint')) {
        $certificate = Get-PeriDockSigningCertificate $SigningThumbprint
    }
    if (-not $NoRestore) {
        Invoke-PeriDockSdk -Arguments @('restore', 'PeriDock.slnx', '-r', 'win-x64')
    }
    New-PeriDockVariant $FrameworkDependent
    $base = Join-Path $stage "PeriDock-$version-win-x64"
    if ($certificate -and !$FrameworkDependent) {
        New-PeriDockVariant $true
        & "$PSScriptRoot/Test-PortablePair.ps1" -Version $version -DesktopRuntime "$base-desktop-runtime.zip" -SelfContained "$base-self-contained.zip"
    }
    $null = New-Item -ItemType Directory -Path $output -Force
    $variants = if ($FrameworkDependent) { 'desktop-runtime' } elseif ($certificate) { 'self-contained','desktop-runtime' } else { 'self-contained' }
    foreach ($variant in $variants) {
        $package = Get-Item -LiteralPath "$base-$variant.zip"
        $name = $package.Name
        $zip = Join-Path $output $name
        Copy-Item -LiteralPath $package.FullName -Destination $zip -Force
        $sha = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        Set-Content -LiteralPath "$zip.sha256" -Value "$sha  $name" -Encoding ascii
        Write-Output "$zip ($([math]::Round((Get-Item -LiteralPath $zip).Length / 1MB, 2)) MiB)"
        Write-Output "SHA256 $sha"
    }
    & "$PSScriptRoot/Limit-PreviewHistory.ps1"
    # Only enrolled local checkouts have this directory. CI never manages user shortcuts.
    if (!$env:CI -and $IsWindows -and (Test-Path -LiteralPath "$artifacts/desktop" -PathType Container)) {
        try {
            & "$PSScriptRoot/Sync-DesktopShortcut.ps1" -Package $zip -ExpectedSha256 $sha
        } catch {
            Write-Warning "Package built, desktop shortcut unchanged. $($_.Exception.Message)"
        }
    }
} finally {
    if ($certificate) { $certificate.Dispose() }
    Pop-Location
    # Only remove our fresh, generated staging directory, never an existing release or user config.
    if (Test-Path -LiteralPath $stage) {
        $resolved = (Resolve-Path -LiteralPath $stage).Path
        if ((Split-Path -Parent $resolved) -eq (Resolve-Path -LiteralPath $artifacts).Path -and
            (Split-Path -Leaf $resolved) -match '^pack-[a-f0-9]{32}$' -and
            !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
