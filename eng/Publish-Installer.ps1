#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$CompilerArchive,
    [ValidatePattern('\A[0-9A-Fa-f]{40}\z')][string]$SigningThumbprint
)

# Use the exact self-contained release ZIP. Never republish the desktop application here.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Publisher.ps1"
$root = (Resolve-Path "$PSScriptRoot/..").Path
$artifacts = Join-Path $root 'artifacts'
$output = Join-Path $artifacts 'distribution'
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
if ($version -cnotmatch '^(\d+\.\d+\.\d+)(?:-(preview|beta)\.([1-9]\d{0,4}))?$') { throw 'Unsupported installer version.' }
# The Windows installer compares numeric file versions. Leave stable at 65535.
$revision = if ($Matches[2]) { [int]$Matches[3] } else { 65535 }
if ($Matches[2] -ceq 'beta') { $revision += 10000 }
if ($Matches[2] -and $revision -ge 65535) { throw 'Out of range prerelease number.' }
$build = "$($Matches[1]).$revision"
$base = "PeriDock-$version-win-x64"
$certificate = $null
$stage = Join-Path $artifacts ('setup-' + [guid]::NewGuid().ToString('N'))
try {
    if ($PSBoundParameters.ContainsKey('SigningThumbprint')) {
        $certificate = Get-PeriDockSigningCertificate $SigningThumbprint
    }
    $package = Get-Item -LiteralPath "$output/$base-self-contained.zip"
    $checksum = (Get-Content -LiteralPath "$package.sha256" -Raw).Trim()
    $hash = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash
    if ($checksum -cne "$hash  $($package.Name)") { throw 'Self-contained ZIP checksum or filename mismatch.' }

    $null = New-Item -ItemType Directory -Path $stage
    $payload = Join-Path $stage 'payload'
    [IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, $payload)
    $app = Join-Path $payload 'PeriDock'
    if ($certificate) {
        foreach ($binary in Get-PeriDockProjectBinaries $app) {
            Assert-PeriDockPublisher $binary.FullName $SigningThumbprint
        }
    }
    $product = (Get-Item -LiteralPath "$app/PeriDock.exe").VersionInfo.ProductVersion
    if ($product.Split('+')[0] -cne $version) { throw 'Installer and application versions differ.' }
    foreach ($file in 'runtime/coreclr.dll','runtime/PeriDock.dll','docs/guide.html','docs/compatibility.html',
                       'tools/PeriDock.Probe.exe','notices/dotnet-LICENSE.txt') {
        if (!(Test-Path -LiteralPath "$app/$file" -PathType Leaf)) { throw "Missing $file in the self-contained package." }
    }

    # Pin the full portable compiler archive. Do not install it or use machine-local configuration.
    $tools = Join-Path $stage 'nsis.zip'
    $compilerHash = 'BA63DFFC4410EE89193E1CB5A41989991BD77C61068DA17E3156D136B7B0B3D8'
    if ($CompilerArchive) {
        Copy-Item -LiteralPath $CompilerArchive -Destination $tools
    } else {
        # The redirect service can return an HTML landing page with HTTP 200.
        # Accept only the audited ZIP, including on direct SourceForge mirrors.
        $verified = $false
        foreach ($server in 'downloads.sourceforge.net','phoenixnap.dl.sourceforge.net','netix.dl.sourceforge.net',
                            'pilotfiber.dl.sourceforge.net') {
            $source = "https://$server/project/nsis/NSIS%203/3.13/nsis-3.13.zip"
            $candidate = Join-Path $stage "$server.zip"
            & curl.exe -q --fail --silent --show-error --location --proto '=https' --proto-redir '=https' `
                --connect-timeout 15 --max-time 60 --output $candidate $source
            if ($LASTEXITCODE -ne 0) { Write-Warning "Download failed from $server"; continue }
            if ((Get-FileHash -LiteralPath $candidate -Algorithm SHA256).Hash -cne $compilerHash) {
                Write-Warning "Rejected unexpected bytes from $server ($((Get-Item -LiteralPath $candidate).Length) bytes)."
                continue
            }
            Copy-Item -LiteralPath $candidate -Destination $tools
            $verified = $true
            break
        }
        if (!$verified) { throw 'No verified copy of NSIS 3.13. Supply the original ZIP using -CompilerArchive.' }
    }
    if ((Get-FileHash -LiteralPath $tools -Algorithm SHA256).Hash -cne $compilerHash) {
        throw 'Unexpected NSIS archive. Compiler not executed.'
    }
    [IO.Compression.ZipFile]::ExtractToDirectory($tools, $stage)
    Copy-Item -LiteralPath "$stage/nsis-3.13/COPYING" -Destination "$app/notices/NSIS-COPYING.txt"
    Copy-Item -LiteralPath "$root/src/PeriDock.Desktop/PeriDock.ico", "$PSScriptRoot/PeriDock.nsi" -Destination $stage

    # Compile exact Delete statements, never parse a user-writable removal list at uninstall time.
    $removal = [Collections.Generic.List[string]]::new()
    $folders = [Collections.Generic.List[string]]::new()
    $guards = [Collections.Generic.List[string]]::new()
    foreach ($entry in (Get-ChildItem -LiteralPath $app -Force -Recurse | Sort-Object FullName -Descending)) {
        $name = [IO.Path]::GetRelativePath($app, $entry.FullName)
        if ($name -notmatch '^[a-zA-Z0-9_ .\\-]+$' -or $name -in 'Uninstall.exe','.peridock-install' -or
            $entry.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unsupported package path $name" }
        if ($entry.PSIsContainer) {
            $guards.Add('!insertmacro RefuseLink "$Tree\' + $name + '"')
            $folders.Add('RMDir "$Tree\' + $name + '"')
        } else {
            $removal.Add('Delete "$Tree\' + $name + '"')
        }
    }
    @($guards.ToArray() + $removal.ToArray()) |
        Set-Content -LiteralPath "$stage/RemovePayload.nsh" -Encoding utf8BOM
    $folders | Set-Content -LiteralPath "$stage/RemoveFolders.nsh" -Encoding utf8BOM

    # The flat v1 archives predate this layout. Freeze their reviewed paths here:
    # neither a new SDK's files nor the user's extra files define legacy ownership.
    $legacy = @(Get-Content -LiteralPath "$PSScriptRoot/LegacyPayload.txt" | Where-Object { !$_.StartsWith('#') })
    $common = @($legacy | Where-Object { !$_.StartsWith('+') })
    $additional = @($legacy | Where-Object { $_.StartsWith('+') } | ForEach-Object { $_.Substring(1) })
    if ($common.Count -ne 296 -or $additional.Count -ne 7) { throw 'Incomplete legacy installer file list.' }
    foreach ($name in $common + $additional) {
        if ($name -cnotmatch '^(?:(?:notices|zh-Hans)\\)?[a-zA-Z0-9_-][a-zA-Z0-9_.-]*$' -or $name -eq 'Uninstall.exe') {
            throw "Unsupported legacy package path $name"
        }
    }
    $common | ForEach-Object { 'Delete "$Tree\' + $_ + '"' } | Set-Content -LiteralPath "$stage/RemoveLegacy.nsh" -Encoding utf8BOM
    $additional | ForEach-Object { 'Delete "$Tree\' + $_ + '"' } | Set-Content -LiteralPath "$stage/RemoveLegacy12.nsh" -Encoding utf8BOM

    $name = "$base-setup.exe"
    Push-Location -LiteralPath $stage
    try {
        & "$stage/nsis-3.13/Bin/makensis.exe" /NOCONFIG /INPUTCHARSET UTF8 /WX /V2 "/DVERSION=$version" "/DBUILD=$build" "/DOUTPUT=$name" "/DZIPHASH=$hash" 'PeriDock.nsi'
        if ($LASTEXITCODE) { throw "NSIS failed ($LASTEXITCODE)" }
    } finally { Pop-Location }
    if ($certificate) { Set-PeriDockSignature (Join-Path $stage $name) $certificate }
    $exe = Join-Path $output $name
    Copy-Item -LiteralPath "$stage/$name" -Destination $exe -Force
    $sha = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    Set-Content -LiteralPath "$exe.sha256" -Value "$sha  $name" -Encoding ascii
    Write-Output "$exe ($([math]::Round((Get-Item -LiteralPath $exe).Length / 1MB, 2)) MiB)"
    Write-Output "SHA256 $sha"
} finally {
    if ($certificate) { $certificate.Dispose() }
    if (Test-Path -LiteralPath $stage) {
        $folder = Get-Item -LiteralPath $stage -Force
        if ($folder.Parent.FullName -eq (Resolve-Path -LiteralPath $artifacts).Path -and
            $folder.Name -match '^setup-[a-f0-9]{32}$' -and !($folder.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $folder.FullName -Recurse -Force
        }
    }
}
