#Requires -Version 7.0
# Dot-source only. No certificate lookup, signing or timestamp service on import.
function Assert-PeriDockThumbprint([string]$Thumbprint) {
    if ($Thumbprint -cnotmatch '\A[0-9A-Fa-f]{40}\z') {
        throw 'Expected a 40-hex-character Windows signing certificate thumbprint.'
    }
}

function Get-PeriDockSigningCertificate([string]$Thumbprint) {
    Assert-PeriDockThumbprint $Thumbprint
    if (!$IsWindows) { throw 'Authenticode signing requires Windows.' }
    $id = $Thumbprint.ToUpperInvariant()
    # Look up only the requested certificate. Never export or read private key material.
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$id" -CodeSigningCert -ErrorAction Stop
    $now = Get-Date
    if (!$cert -or $cert.Thumbprint -cne $id -or !$cert.HasPrivateKey -or
        $cert.NotBefore -gt $now -or $cert.NotAfter -le $now) {
        if ($cert) { $cert.Dispose() }
        throw 'A current code-signing certificate with a signing key is required in CurrentUser\My.'
    }
    return $cert
}

function Assert-PeriDockPublisher([string]$Path, [string]$Thumbprint) {
    Assert-PeriDockThumbprint $Thumbprint
    $signature = Get-AuthenticodeSignature -LiteralPath $Path -ErrorAction Stop
    if ($signature.Status -ne 'Valid' -or $signature.SignatureType -ne 'Authenticode' -or
        !$signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -ine $Thumbprint) {
        throw "Expected a valid embedded signature from the selected publisher on $Path (status $($signature.Status))."
    }
}

function Set-PeriDockSignature([string]$Path, [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate) {
    $file = Get-Item -LiteralPath $Path -Force -ErrorAction Stop
    if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a regular staged binary at $Path"
    }
    $null = Set-AuthenticodeSignature -LiteralPath $file.FullName -Certificate $Certificate -IncludeChain NotRoot -HashAlgorithm SHA256 -ErrorAction Stop
    Assert-PeriDockPublisher $file.FullName $Certificate.Thumbprint
}

function Get-PeriDockBinaryNames {
    return @('PeriDock.exe', 'tools/PeriDock.Probe.exe', 'runtime/PeriDock.dll', 'runtime/PeriDock.Probe.dll',
        'runtime/PeriDock.Adapters.dll', 'runtime/PeriDock.Application.dll', 'runtime/PeriDock.Core.dll', 'runtime/PeriDock.Windows.dll')
}

function Get-PeriDockProjectBinaries([string]$Directory) {
    $required = Get-PeriDockBinaryNames
    $root = Get-Item -LiteralPath $Directory -Force -ErrorAction Stop
    if (!$root.PSIsContainer -or ($root.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Invalid application staging folder.'
    }
    # Do not replace signatures on runtime packs, WinRT or Windows SDK dependencies.
    $files = @(Get-ChildItem -LiteralPath $root.FullName -Recurse -File -Force -ErrorAction Stop |
        Where-Object {
            $_.Name -match '^PeriDock.*\.dll$' -or
                ($_.Extension -ieq '.exe' -and [IO.Path]::GetRelativePath($root.FullName, $_.FullName).Replace('\','/') -cne 'runtime/createdump.exe')
        })
    if ($files.Count -ne $required.Count) { throw 'Unexpected PeriDock payload binary count.' }
    foreach ($file in $files) {
        if ([IO.Path]::GetRelativePath($root.FullName, $file.FullName).Replace('\','/') -cnotin $required -or
            ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Unexpected project binary $($file.Name)"
        }
    }
    return $files
}

function Assert-PeriDockArchivePublisher([IO.Compression.ZipArchive]$Archive, [string]$Thumbprint) {
    Assert-PeriDockThumbprint $Thumbprint
    $required = Get-PeriDockBinaryNames
    $entries = @($Archive.Entries | Where-Object {
        $_.FullName -match '(^|[\\/])PeriDock[^\\/]*\.dll$' -or
            ($_.FullName -match '\.exe$' -and $_.FullName -cne 'PeriDock/runtime/createdump.exe')
    })
    if ($entries.Count -ne $required.Count) { throw 'Unexpected PeriDock archive binary count.' }
    # Use only fixed names from our allowlist. Verify the actual archived bytes
    # without executing a binary or extracting third-party runtime files.
    $scratch = Join-Path ([IO.Path]::GetTempPath()) ('peridock-verify-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $scratch
    try {
        foreach ($name in $required) {
            $entry = $Archive.GetEntry("PeriDock/$name")
            if (!$entry -or $entry.Length -gt 64MB) { throw "Missing or oversized project file $name" }
            $file = Join-Path $scratch ([IO.Path]::GetFileName($name))
            try {
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $file)
                Assert-PeriDockPublisher $file $Thumbprint
            } finally {
                [IO.File]::Delete($file)
            }
        }
    } finally {
        [IO.Directory]::Delete($scratch)
    }
}

function Set-PeriDockPayloadSignatures([string]$Directory, [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate, [hashtable]$Shared) {
    foreach ($file in Get-PeriDockProjectBinaries $Directory) {
        $digest = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256 -ErrorAction Stop).Hash
        if (!$Shared.ContainsKey($file.Name)) {
            Set-PeriDockSignature $file.FullName $Certificate
            $Shared[$file.Name] = @{ Original = $digest; SignedPath = $file.FullName }
        } else {
            # Both variants must ship byte-identical project files, including
            # signatures. Reuse only this run's signatures for identical inputs.
            $other = $Shared[$file.Name]
            if ($digest -cne $other.Original) { throw "Unsigned project files differ for $($file.Name)" }
            Copy-Item -LiteralPath $other.SignedPath -Destination $file.FullName -Force -ErrorAction Stop
            Assert-PeriDockPublisher $file.FullName $Certificate.Thumbprint
        }
    }
}
