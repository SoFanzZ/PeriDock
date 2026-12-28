#Requires -Version 7.0
# Destructive negative cases are restricted to a disposable, clean GitHub-hosted worker.
# Never run them against a personal installation, even when running the workflow locally.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedZipSha256,
    [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$ExpectedCommit
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:GITHUB_ACTIONS -cne 'true' -or $env:PERIDOCK_RUNNER -cne 'github-hosted' -or
    $env:RUNNER_ARCH -ne 'X64' -or $env:GITHUB_REPOSITORY -cne 'SoFanzZ/PeriDock' -or
    ![Environment]::Is64BitProcess) { throw 'Disposable Windows x64 CI worker required.' }

$root = (Resolve-Path -LiteralPath "$PSScriptRoot/..").Path
$version = ([xml](Get-Content "$root/Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$base = Join-Path $root "artifacts/distribution/PeriDock-$version-win-x64"
$zip = "$base-self-contained.zip"
$setup = "$base-setup.exe"
$dir = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs/PeriDock'
$app = Join-Path $dir 'app'
$program = Join-Path $app 'PeriDock.exe'
$uninstall = Join-Path $app 'Uninstall.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'PeriDock.lnk'
$data = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'PeriDock'
$arp = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PeriDock'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$work = Join-Path $env:RUNNER_TEMP ('PeriDock-' + [Guid]::NewGuid().ToString('N'))

function Get-PeriDockStartupValue {
    return [Microsoft.Win32.Registry]::GetValue('HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run', 'PeriDock', $null)
}
function Invoke-PeriDockProcess {
    param([string]$File, [string[]]$Arguments, [switch]$ExpectFailure)
    $process = Start-Process -FilePath $File -ArgumentList $Arguments -WindowStyle Hidden -PassThru -WorkingDirectory $work
    try {
        if (!$process.WaitForExit(60000)) { throw "Timed out running $([IO.Path]::GetFileName($File))" }
        if (($process.ExitCode -eq 0) -eq $ExpectFailure.IsPresent) {
            throw "Unexpected exit code $($process.ExitCode) running $([IO.Path]::GetFileName($File))"
        }
    } finally { $process.Dispose() }
}
function Wait-PeriDockState {
    param([scriptblock]$Condition, [string]$Failure)
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while (!(& $Condition)) {
        if ($timer.Elapsed.TotalSeconds -ge 45) { throw $Failure }
        Start-Sleep -Milliseconds 300
    }
}
function Assert-PeriDockInstalled {
    $registration = Get-ItemProperty -LiteralPath $arp
    if ($registration.DisplayVersion -cne $version -or $registration.InstallLocation -ne $app -or
        $registration.UninstallString -ne ('"' + $uninstall + '"') -or
        !(Test-Path -LiteralPath $uninstall -PathType Leaf) -or
        !(Test-Path -LiteralPath "$app/notices/NSIS-COPYING.txt" -PathType Leaf) -or
        (Get-Item -LiteralPath $program).VersionInfo.ProductVersion -cne "$version+$ExpectedCommit") {
        throw 'Installer registration or application version mismatch.'
    }
    $shell = New-Object -ComObject WScript.Shell
    try {
        $link = $shell.CreateShortcut($shortcut)
        try {
            if ($link.TargetPath -ne $program) { throw 'Start Menu shortcut mismatch.' }
        } finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($link) }
    } finally { $null = [Runtime.InteropServices.Marshal]::FinalReleaseComObject($shell) }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $count = 0
        foreach ($entry in $archive.Entries) {
            if (!$entry.Name) { continue }
            $item = Get-Item -LiteralPath (Join-Path $app $entry.FullName.Substring('PeriDock/'.Length))
            $stream = $entry.Open()
            try {
                if ($item.Length -ne $entry.Length -or
                    (Get-FileHash -InputStream $stream).Hash -cne (Get-FileHash -LiteralPath $item.FullName).Hash) {
                    throw "Installed file mismatch $($entry.FullName)"
                }
            } finally { $stream.Dispose() }
            $count++
        }
        if (@(Get-ChildItem -LiteralPath $app -Recurse -Force -File).Count -ne ($count + 2)) {
            throw 'Unexpected files under installation path.'
        }
        "Installed $count archived files with identical hashes plus the NSIS notice and uninstaller."
    } finally { $archive.Dispose() }
}

foreach ($location in $dir, $shortcut, $data, $arp) {
    if (Test-Path -LiteralPath $location) { throw 'Existing installation, data or registration. Nothing was changed.' }
}
if ($null -ne (Get-PeriDockStartupValue) -or (Get-Process -Name PeriDock -ErrorAction SilentlyContinue)) {
    throw 'Existing startup entry or running app. Nothing was changed.'
}
$expected = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
if ((Get-Content -LiteralPath "$setup.sha256" -Raw).Trim() -cne "$expected  $([IO.Path]::GetFileName($setup))") {
    throw 'Unexpected setup hash.'
}
$source = & "$PSScriptRoot/Test-WindowsPackage.ps1" -Package $zip -ExpectedSha256 $ExpectedZipSha256
if (!$source.SelfContained -or (Get-Item -LiteralPath $setup).VersionInfo.Comments -ne "PeriDock ZIP SHA256 $ExpectedZipSha256") {
    throw 'The installer is not associated with the tested ZIP.'
}
$null = New-Item -ItemType Directory -Path $work
$null = New-Item -ItemType Directory -Path $data
$sentinel = Join-Path $data 'preserve.txt'
$token = [guid]::NewGuid().ToString('N')
Set-Content -LiteralPath $sentinel -Value $token -NoNewline
$system = Get-CimInstance Win32_OperatingSystem -Property Caption,BuildNumber,ProductType
"Installer worker $($system.Caption), build $($system.BuildNumber), product type $($system.ProductType)."
"Setup SHA256 $expected"
# Exercise a real update from the previous public build before the clean install below.
# The signed-in desktop is never used for this test. The old binary must match the
# independently recorded digest from the reviewed 1.0.0 stable publication.
$priorVersion = '1.0.0'
$priorSha = '7681BDD3193E4D6456C24FEF8A284A2FB4408E0A8D98EF09F3E3AAEB095BCADF'
$priorName = "PeriDock-$priorVersion-win-x64-setup.exe"
$priorSetup = Join-Path $work $priorName
& curl.exe --fail --silent --show-error --location --retry 2 --max-time 90 --proto '=https' --proto-redir '=https' `
    --output $priorSetup "https://github.com/SoFanzZ/PeriDock/releases/download/v$priorVersion/$priorName"
if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $priorSetup).Hash -cne $priorSha -or
    (Get-Item -LiteralPath $priorSetup).VersionInfo.ProductVersion -cne $priorVersion) {
    throw 'The previously published installer is absent or differs from the reviewed release.'
}
Invoke-PeriDockProcess $priorSetup '/S'
if ((Get-ItemProperty -LiteralPath $arp).DisplayVersion -cne $priorVersion -or
    (Get-Item -LiteralPath $program).VersionInfo.ProductVersion -cne "$priorVersion+152025d265f6f8433ff844ddc18a29dadcb864a3") {
    throw 'Previous installer did not install the reviewed build.'
}
$legacyNames = @(Get-Content -LiteralPath "$PSScriptRoot/LegacyPayload.txt" | Where-Object { $_ -notmatch '^[#+]' })
$installedNames = @(Get-ChildItem -LiteralPath $app -Force -Recurse -File |
    ForEach-Object { [IO.Path]::GetRelativePath($app, $_.FullName) })
if (Compare-Object -ReferenceObject ($legacyNames + 'Uninstall.exe') -DifferenceObject $installedNames -CaseSensitive) {
    throw 'Legacy removal list differs from the previous public installation.'
}
$settings = Join-Path $data 'settings.json'
if (Test-Path -LiteralPath $settings) { throw 'Unexpected preexisting settings.' }
# Synthetic settings from the first stable writer, including two bound modes
# and an update-check opt-out. No user settings or real hardware are involved.
Copy-Item -LiteralPath "$root/tests/PeriDock.Tests/Fixtures/stable-settings.synthetic.json" -Destination $settings
$profileHash = (Get-FileHash -LiteralPath $settings).Hash
Invoke-PeriDockProcess $setup '/S'
Assert-PeriDockInstalled
if ((Get-FileHash -LiteralPath $settings).Hash -cne $profileHash -or
    (Test-Path -LiteralPath "$dir/previous") -or (Test-Path -LiteralPath "$dir/incoming")) {
    throw 'Update changed the profile or left a stale installation directory.'
}
"Cross-version update $priorVersion -> $version verified from the published installer."
if ($null -ne (Get-PeriDockStartupValue)) { throw 'Installer enabled auto-start.' }
& "$app/tools/PeriDock.Probe.exe" --platform
if ($LASTEXITCODE) { throw 'Installed probe failed.' }

# The Windows Server runner has no physical devices. Check the actual desktop lifecycle
# without depending on Bluetooth availability or a rendered tray balloon.
$health = Join-Path $work 'monitor.json'
$desktop = Start-Process -FilePath $program -ArgumentList '--background','--measure' -WorkingDirectory $work -WindowStyle Hidden -PassThru
try {
    Wait-PeriDockState { Test-Path -LiteralPath $health -PathType Leaf } 'Installed desktop heartbeat missing.'
    if ($desktop.HasExited) { throw 'Installed app exited unexpectedly.' }
    Invoke-PeriDockProcess $program '--background'
    Invoke-PeriDockProcess $setup '/S' -ExpectFailure
    if ($desktop.HasExited) { throw 'Concurrent installer disturbed the running desktop.' }
    Assert-PeriDockInstalled
} finally {
    try {
        if (!$desktop.HasExited) { Invoke-PeriDockProcess $program '--exit' }
        if (!$desktop.WaitForExit(25000) -or $desktop.ExitCode -ne 0) { throw 'Graceful exit failed.' }
    } finally { $desktop.Dispose() }
}
'Single instance, running installer guard and graceful exit passed.'
$profile = Get-Content -LiteralPath $settings -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
$saved = $profile.devices['old-bt.1.-.-']
if ($saved.alias -cne '桌面键盘' -or $saved.low -ne 23 -or $saved.critical -ne 7 -or !$saved.showOnTaskbar -or
    $saved.taskbarColor -ne 0x7C58C2 -or $profile.taskbar.style -cne 'Ring' -or $profile.taskbar.showPercentage -or
    $profile.groups['old-wire.3.-.-'] -cne 'old-bt.1.-.-' -or $profile.pinned -cne 'old-bt.1.-.-' -or
    $profile.checkUpdatesOnStartup -ne $false -or !$profile.devices['old-radio.2.1.-'].paused -or
    (Get-ChildItem -LiteralPath $data -File -Filter 'settings.json.broken-*')) {
    throw 'First launch after upgrade did not preserve the prior schema settings.'
}
'First stable profile retained on first launch, including bound modes, taskbar and update preferences.'

# Only this ephemeral worker has two temporary, known PeriDock startup paths.
$startup = '"' + $program + '" --background'
$other = '"' + (Join-Path $work 'PeriDock\PeriDock.exe') + '" --background'
try {
    if (!(Test-Path -LiteralPath $runKey)) { $null = New-Item -Path $runKey }
    $null = New-ItemProperty -LiteralPath $runKey -Name PeriDock -PropertyType String -Value $startup
    Invoke-PeriDockProcess $setup '/S'
    Assert-PeriDockInstalled
    if ((Get-PeriDockStartupValue) -cne $startup -or (Test-Path -LiteralPath "$dir/previous") -or
        (Test-Path -LiteralPath "$dir/incoming")) { throw 'Reinstall left old files or changed the login entry.' }
    # Hold the shortcut exclusively so registration fails after the payload has moved.
    # A marker inside the old tree distinguishes rollback from a fresh, clean install.
    $marker = Join-Path $app 'rollback-marker.txt'
    Set-Content -LiteralPath $marker -Value $token -NoNewline
    $shortcutHash = (Get-FileHash -LiteralPath $shortcut).Hash
    $locked = [IO.File]::Open($shortcut, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try {
        Invoke-PeriDockProcess $setup '/S' -ExpectFailure
    } finally { $locked.Dispose() }
    if ((Get-Content -LiteralPath $marker -Raw) -cne $token -or (Get-PeriDockStartupValue) -cne $startup -or
        (Get-Content -LiteralPath $sentinel -Raw) -cne $token -or (Test-Path -LiteralPath "$dir/previous") -or
        (Test-Path -LiteralPath "$dir/incoming") -or (Get-FileHash -LiteralPath $shortcut).Hash -cne $shortcutHash) {
        throw 'Failed shortcut creation left the earlier installation inconsistent.'
    }
    Move-Item -LiteralPath $marker -Destination $work
    Assert-PeriDockInstalled
    'Locked Start Menu shortcut refused. Original program, registration, startup and profile retained.'
    # Simulate an existing newer registration. This does not prove a real version upgrade.
    $previous = (Get-ItemProperty -LiteralPath $arp).Build
    try {
        Set-ItemProperty -LiteralPath $arp -Name Build -Value '999.0.0.1'
        Invoke-PeriDockProcess $setup '/S' -ExpectFailure
    } finally { Set-ItemProperty -LiteralPath $arp -Name Build -Value $previous }
    Assert-PeriDockInstalled
    'Same-version reinstall and synthetic newer-registration refusal passed.'
    # An interrupted upgrade directory can contain the only remaining copy of older files.
    foreach ($leaf in 'previous','incoming') {
        $leftover = New-Item -ItemType Directory -Path (Join-Path $dir $leaf)
        $probe = Join-Path $leftover.FullName 'preserve.txt'
        Set-Content -LiteralPath $probe -Value $token -NoNewline
        Invoke-PeriDockProcess $setup '/S' -ExpectFailure
        if ((Get-Content -LiteralPath $probe -Raw) -cne $token -or
            $leftover.Parent.FullName -ne $dir -or $leftover.Name -cne $leaf -or
            ((Get-Item -LiteralPath $leftover.FullName).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unsafe or modified interrupted-install directory.'
        }
        Move-Item -LiteralPath $probe -Destination (Join-Path $work "$leaf.txt")
        [IO.Directory]::Delete($leftover.FullName, $false)
    }
    Assert-PeriDockInstalled
    'Interrupted installation folders protected.'
    # NSIS normally hands off uninstallation to a temporary child. Wait for the effects.
    Invoke-PeriDockProcess $uninstall '/S'
    Wait-PeriDockState { !(Test-Path -LiteralPath $arp) -and !(Test-Path -LiteralPath $dir) } 'Uninstall did not finish.'
    if ((Test-Path -LiteralPath $shortcut) -or $null -ne (Get-PeriDockStartupValue) -or
        (Get-Content -LiteralPath $sentinel -Raw) -cne $token) { throw 'Uninstall did not respect the login or data boundary.' }
    'Installed startup entry removed. User profile retained.'

    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $work)
    $null = New-ItemProperty -LiteralPath $runKey -Name PeriDock -PropertyType String -Value $other
    Invoke-PeriDockProcess $setup '/S'
    Assert-PeriDockInstalled
    # README.md belonged to the old package only. A user file here must survive.
    $extra = Join-Path $app 'README.md'
    Set-Content -LiteralPath $extra -Value $token -NoNewline
    Invoke-PeriDockProcess $uninstall '/S'
    Wait-PeriDockState { !(Test-Path -LiteralPath $arp) -and !(Test-Path -LiteralPath $uninstall) } 'Second uninstall did not finish.'
    if ((Get-PeriDockStartupValue) -cne $other -or (Get-Content -LiteralPath $sentinel -Raw) -cne $token -or
        (Get-Content -LiteralPath $extra -Raw) -cne $token -or (Test-Path -LiteralPath $shortcut) -or
        (Test-Path -LiteralPath $program)) { throw 'Uninstaller crossed the ownership boundary.' }
    Invoke-PeriDockProcess $setup '/S' -ExpectFailure
    if ((Get-Content -LiteralPath $extra -Raw) -cne $token) { throw 'Conflicting folder was overwritten.' }
    'Portable startup and extra files retained. Conflicting directory refused.'
} finally {
    if ((Get-PeriDockStartupValue) -cin @($startup, $other)) {
        Remove-ItemProperty -LiteralPath $runKey -Name PeriDock
    }
}
'Installer integration complete on a disposable worker. Native Windows 10/11 and hardware acceptance remain separate.'
