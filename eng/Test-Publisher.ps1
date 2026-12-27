#Requires -Version 7.0
# Offline checks only. No build, signing operation or private key access.
[CmdletBinding()]
param()
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Publisher.ps1"

function Assert-PeriDockRejection([scriptblock]$Action, [string]$Expected) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -notlike $Expected) { throw }
        return
    }
    throw "Expected rejection matching $Expected"
}

$id = 'A' * 40
Assert-PeriDockThumbprint $id.ToLowerInvariant()
foreach ($invalid in @('', '*', 'CurrentUser\My', ('G' * 40), ('F' * 39), ('8' * 41), ($id + [char]10))) {
    Assert-PeriDockRejection { Assert-PeriDockThumbprint $invalid } 'Expected a 40-hex*'
}
foreach ($scriptName in 'Publish-Portable','Publish-Installer','Test-ReleaseAssets') {
    $command = Get-Command -Name "$PSScriptRoot/$scriptName.ps1"
    $parameter = if ($scriptName -eq 'Test-ReleaseAssets') { 'PublisherThumbprint' } else { 'SigningThumbprint' }
    $attribute = $command.Parameters[$parameter].Attributes |
        Where-Object { $_ -is [Management.Automation.ValidatePatternAttribute] }
    if (!$attribute -or $id -notmatch $attribute.RegexPattern -or 'bad' -match $attribute.RegexPattern) {
        throw "No thumbprint validation on $scriptName"
    }
}

if (!$IsWindows) { throw 'These checks require Windows Authenticode.' }
# This exact nonexistent selector must fail before any attempt to sign.
try {
    $unexpected = Get-PeriDockSigningCertificate ('0' * 40)
    $unexpected.Dispose()
    throw 'Unexpected matching certificate.'
} catch [Management.Automation.ItemNotFoundException] {
    # Expected. Do not enumerate other certificates.
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('peridock-signature-test-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
try {
    $fixture = Join-Path $scratch 'unsigned.ps1'
    [IO.File]::WriteAllText($fixture, '# unsigned')
    Assert-PeriDockRejection { Assert-PeriDockPublisher $fixture $id } 'Expected a valid embedded signature*NotSigned*'
    $names = Get-PeriDockBinaryNames
    $null = New-Item -ItemType Directory -Path "$scratch/tools","$scratch/runtime"
    foreach ($name in $names + @('runtime/createdump.exe','runtime/coreclr.dll')) {
        [IO.File]::WriteAllText((Join-Path $scratch $name), 'fixture')
    }
    $files = @(Get-PeriDockProjectBinaries $scratch)
    if ($files.Count -ne 8 -or 'coreclr.dll' -in $files.Name -or 'createdump.exe' -in $files.Name) {
        throw 'Unexpected project signing scope.'
    }

    # Local simulated signature metadata is limited to this script block.
    & {
        $metadata = [pscustomobject]@{
            Status = 'Valid'; SignatureType = 'Authenticode'; SignerCertificate = [pscustomobject]@{ Thumbprint = 'B' * 40 }
        }
        function Get-AuthenticodeSignature { param($LiteralPath, $ErrorAction) $metadata }
        Assert-PeriDockRejection { Assert-PeriDockPublisher $fixture $id } 'Expected a valid embedded signature*'
        $metadata.SignerCertificate.Thumbprint = $id
        $metadata.SignatureType = 'Catalog'
        Assert-PeriDockRejection { Assert-PeriDockPublisher $fixture $id } 'Expected a valid embedded signature*'
        $metadata.SignatureType = 'Authenticode'
        $metadata.Status = 'HashMismatch'
        Assert-PeriDockRejection { Assert-PeriDockPublisher $fixture $id } 'Expected a valid embedded signature*'
        $metadata.Status = 'Valid'

        $memory = [IO.MemoryStream]::new()
        try {
            $zip = [IO.Compression.ZipArchive]::new($memory, [IO.Compression.ZipArchiveMode]::Update, $true)
            try {
                foreach ($name in $names) {
                    $entry = $zip.CreateEntry("PeriDock/$name")
                    $entry.Open().Dispose()
                }
                Assert-PeriDockArchivePublisher $zip $id
                $null = $zip.CreateEntry('nested/unknown.exe')
                Assert-PeriDockRejection { Assert-PeriDockArchivePublisher $zip $id } 'Unexpected PeriDock archive*'
            } finally { $zip.Dispose() }
        } finally { $memory.Dispose() }
    }

    [IO.File]::Move("$scratch/tools/PeriDock.Probe.exe", "$scratch/PeriDock.Probe.exe")
    Assert-PeriDockRejection { Get-PeriDockProjectBinaries $scratch } 'Unexpected project binary*'
    [IO.File]::Delete("$scratch/PeriDock.Probe.exe")
    Assert-PeriDockRejection { Get-PeriDockProjectBinaries $scratch } 'Unexpected PeriDock payload*'
} finally {
    foreach ($name in (Get-PeriDockBinaryNames) + @('unsigned.ps1','PeriDock.Probe.exe','runtime/createdump.exe','runtime/coreclr.dll')) {
        [IO.File]::Delete((Join-Path $scratch $name))
    }
    foreach ($folder in 'tools','runtime') {
        $path = Join-Path $scratch $folder
        if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
    }
    [IO.Directory]::Delete($scratch)
}
Write-Output 'Publisher policy checks passed. No signing performed.'
