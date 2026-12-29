#requires -Version 7.0
param([Parameter(Mandatory)][string]$InnoSetupCompiler)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# The setups write to HKCU and uninstall the running app. Use a disposable VM.
if (-not $IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Run this test only on a fresh GitHub-hosted Windows runner. For local testing use test-clean-install.ps1.'
}

$root = Split-Path -Parent $PSScriptRoot
$previous = Join-Path $root 'previous'
$version = (Get-Content -Raw -LiteralPath "$root\YTMPresence\extension\manifest.json" | ConvertFrom-Json).version
$setup = "$root\artifacts\release\YTMPresence-$version-win-x64-setup.exe"
$oldSetup = "$previous\artifacts\release\YTMPresence-1.6.5-win-x64-setup.exe"
$install = "$env:LOCALAPPDATA\Programs\YTMPresence"
$exe = "$install\app\YTMPresence.exe"
$uninstaller = "$install\unins000.exe"
$settings = "$env:APPDATA\YTMPresence\settings.json"
$log = "$env:APPDATA\YTMPresence\logs\app.log"
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'YTMPresence'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{B83D5CB9-A9F4-49E6-9C2C-A206C44E7218}_is1'
$runKey = 'HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run'
$runName = 'YTM Presence'

function Assert-Uninstalled {
    foreach ($path in @($install, $menu, $uninstallKey, 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\YTMPresence')) {
        if (Test-Path -LiteralPath $path) { throw "Unexpected installation trace: $path" }
    }
    if ($null -ne [Microsoft.Win32.Registry]::GetValue($runKey, $runName, $null)) { throw 'Autostart is still set.' }
}

function Assert-Installed([string]$Expected, [string]$UninstallLink) {
    foreach ($path in @($exe, $uninstaller, "$install\app\coreclr.dll", "$install\RELEASE.txt")) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Installed file missing: $path" }
    }
    $assembly = [Reflection.AssemblyName]::GetAssemblyName("$install\app\YTMPresence.dll")
    $manifest = Get-Content -LiteralPath "$install\extension\manifest.json" -Raw | ConvertFrom-Json
    $entry = Get-ItemPropertyValue -LiteralPath $uninstallKey -Name DisplayVersion
    if ($assembly.Version.ToString() -ne "$Expected.0" -or $manifest.version -ne $Expected -or $entry -ne $Expected) {
        throw "Expected $Expected in app, extension and uninstall entry."
    }

    $shell = New-Object -ComObject WScript.Shell
    $links = @{ 'YTMPresence' = $exe; $UninstallLink = $uninstaller }
    if (@(Get-ChildItem -LiteralPath $menu -Filter '*.lnk').Count -ne $links.Count) {
        throw 'Unexpected number of Start menu shortcuts.'
    }
    foreach ($name in $links.Keys) {
        $link = "$menu\$name.lnk"
        if (-not (Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne $links[$name]) {
            throw "Missing or incorrect shortcut: $link"
        }
    }
    Write-Host "Verified installed files, registration and shortcuts for $Expected."
}

function Start-Companion([int]$Port) {
    $process = Start-Process -FilePath $exe -WorkingDirectory "$install\app" -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($process.HasExited) { throw "The companion exited during startup ($($process.ExitCode))." }
        try {
            $health = Invoke-RestMethod -Uri "http://127.0.0.1:$Port/health" -NoProxy -TimeoutSec 2
            if ($health -eq 'ok') {
                Write-Host "Companion started on port $Port."
                return $process
            }
        } catch [System.Net.Http.HttpRequestException] {
            # Kestrel is still starting.
        }
        Start-Sleep -Milliseconds 500
    }
    throw "Companion did not respond on port $Port."
}

function Get-ShutdownCount {
    return @(Select-String -LiteralPath $log -SimpleMatch 'Shutdown was requested by the installer.').Count
}

function Invoke-Setup([string]$Path, [System.Diagnostics.Process]$Running, [string]$Language) {
    if ($Running) {
        if ($Running.HasExited) { throw 'The companion exited before setup started.' }
        $before = Get-ShutdownCount
    }
    $options = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    if ($Path -ne $uninstaller) { $options += '/SP-' }
    if ($Language) { $options += "/LANG=$Language" }
    # -Wait includes the temporary copy launched by Inno's uninstaller.
    $result = Start-Process -FilePath $Path -ArgumentList $options -Wait -PassThru
    if ($result.ExitCode -ne 0) { throw "$Path exited with code $($result.ExitCode)." }
    if ($Running -and (-not $Running.WaitForExit(10000) -or $Running.ExitCode -ne 0 -or (Get-ShutdownCount) -ne ($before + 1))) {
        throw 'Setup did not stop the running companion through its shutdown event.'
    }
}

function Test-Uninstall([System.Diagnostics.Process]$Running) {
    $token = (Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json).SecurityToken
    Invoke-Setup $uninstaller $Running
    Assert-Uninstalled
    $saved = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace($token) -or $saved.SecurityToken -cne $token) {
        throw 'Uninstall did not preserve the profile and pairing token.'
    }
    Write-Host 'Uninstalled the running companion and retained the profile.'
}

Assert-Uninstalled
if ((Test-Path -LiteralPath $settings) -or (Get-Process -Name YTMPresence -ErrorAction SilentlyContinue)) {
    throw 'A fresh profile is required.'
}
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw "Missing setup: $setup" }

# Build the pinned 1.6.5 checkout separately, including its own installer script.
& "$previous\scripts\package-release.ps1" -SelfContained -InnoSetupCompiler $InnoSetupCompiler

Write-Host "Clean install of $version"
Invoke-Setup $setup -Language german
Assert-Installed $version 'YTMPresence entfernen'
Test-Uninstall (Start-Companion 17373)

Write-Host "Upgrade from 1.6.5 to $version"
Invoke-Setup $oldSetup
Assert-Installed '1.6.5' 'YTMPresence deinstallieren'
@{
    ListenPort = 18373
    HasSeenOnboarding = $true
    OnlyShowWhenPlaying = $true
    CheckForUpdatesOnStartup = $false
    PlayerWindow = @{ AlwaysOnTop = $true }
} | ConvertTo-Json | Set-Content -LiteralPath $settings
[Microsoft.Win32.Registry]::SetValue($runKey, $runName, "`"$exe`"")
$oldApp = Start-Companion 18373
$legacy = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
if (-not $legacy.PlayerWindow.AlwaysOnTop -or [string]::IsNullOrWhiteSpace($legacy.SecurityToken)) {
    throw 'The previous version did not save its settings.'
}
Invoke-Setup $setup $oldApp -Language english
Assert-Installed $version 'Uninstall YTMPresence'
$newApp = Start-Companion 18373
$current = Get-Content -LiteralPath $settings -Raw | ConvertFrom-Json
if ($current.SecurityToken -cne $legacy.SecurityToken -or $current.ListenPort -ne 18373 -or
    -not $current.HasSeenOnboarding -or -not $current.OnlyShowWhenPlaying -or $current.CheckForUpdatesOnStartup -or
    $current.PSObject.Properties.Name -contains 'PlayerWindow' -or
    [Microsoft.Win32.Registry]::GetValue($runKey, $runName, $null) -ne "`"$exe`"") {
    throw 'Upgrade failed to migrate the profile or preserve autostart.'
}
Write-Host 'Verified pairing, custom port, preferences, autostart and removal of mini player settings.'
Test-Uninstall $newApp
