#Requires -Version 7.4
<#
Build the committed code with a disposable signing key. Installs only inside
Windows Sandbox or on a fresh GitHub-hosted Windows runner.
#>
[CmdletBinding()]
param([string]$InnoSetupCompiler, [switch]$Interactive)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (!$IsWindows) { throw 'This test needs Windows.' }
$hosted = $env:GITHUB_ACTIONS -eq 'true' -and $env:RUNNER_ENVIRONMENT -eq 'github-hosted'
if ($hosted -and $Interactive) { throw 'Interactive mode requires Windows Sandbox.' }
$sandbox = Join-Path $env:SystemRoot 'System32/WindowsSandbox.exe'
if (!$hosted -and !(Test-Path -LiteralPath $sandbox)) { throw 'Enable Windows Sandbox before running the test.' }

if (!$InnoSetupCompiler) {
    $localCompiler = Join-Path $env:LOCALAPPDATA 'Programs/Inno Setup 6/ISCC.exe'
    if (Test-Path -LiteralPath $localCompiler -PathType Leaf) { $InnoSetupCompiler = $localCompiler }
}
$root = Split-Path -Parent $PSScriptRoot
$run = [Guid]::NewGuid().ToString('N')
$work = [IO.Directory]::CreateTempSubdirectory('ytm-qa-').FullName
$inputDir = Join-Path $work 'input'
$outputDir = Join-Path $work 'result'
$result = Join-Path $outputDir 'result.json'
$archive = Join-Path $work 'source.zip'
$pin = 'YTMPresence.Core/Updates/UpdateSigningKey.pem'
$start = '1.6.99'

function New-TestBuild([string]$Source, [string]$Version, [string]$Destination) {
    & "$Source/scripts/package-release.ps1" -SelfContained -InnoSetupCompiler $InnoSetupCompiler | Out-Host
    $release = "$Source/artifacts/release"
    $base = "$release/YTMPresence-$Version-win-x64"
    [IO.File]::Copy("$base-setup.exe", $Destination)
    return (Get-FileHash -LiteralPath "$base-app/YTMPresence.Core.dll").Hash
}

function New-TestInput {
    $commit = git -C $root rev-parse --verify HEAD
    if ($LASTEXITCODE) { throw 'No Git checkout found.' }
    Write-Host "Testing commit $commit in $work"
    git -C $root archive --format=zip "--output=$archive" $commit
    if ($LASTEXITCODE) { throw 'Could not export the test sources.' }

    $old = Join-Path $work 'old'
    $new = Join-Path $work 'new'
    $key = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
    try {
        # Only the two temporary copies use this key. Its private part never leaves memory.
        foreach ($source in $old, $new) {
            [IO.Compression.ZipFile]::ExtractToDirectory($archive, $source)
            [IO.File]::WriteAllText("$source/$pin", $key.ExportSubjectPublicKeyInfoPem())
        }
        $version = (Get-Content "$new/YTMPresence/extension/manifest.json" -Raw | ConvertFrom-Json).version
        if ([version]$version -le [version]$start) { throw 'The target must be newer than the test client.' }
        foreach ($file in 'Directory.Build.props','YTMPresence/extension/manifest.json') {
            $path = "$old/$file"
            [IO.File]::WriteAllText($path, [IO.File]::ReadAllText($path).Replace($version, $start))
        }
        [IO.File]::AppendAllText("$old/CHANGELOG.md", "`n## [$start] - Test client`n")
        $target = "$inputDir/YTMPresence-$version-win-x64-setup.exe"
        $startCore = New-TestBuild $old $start "$inputDir/start.exe"
        $targetCore = New-TestBuild $new $version $target
        $list = "$inputDir/SHA256SUMS.txt"
        [IO.File]::Copy("$new/artifacts/release/SHA256SUMS.txt", $list)
        $signature = $key.SignData([IO.File]::ReadAllBytes($list), [Security.Cryptography.HashAlgorithmName]::SHA256,
            [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
        [IO.File]::WriteAllBytes("$list.sig", $signature)
    } finally { $key.Dispose() }

    dotnet publish "$old/tests/update/SignedUpdateTest.csproj" -c Release -r win-x64 --self-contained true -o "$inputDir/runner"
    if ($LASTEXITCODE) { throw 'Could not build the test client.' }
    @{
        Run = $run
        Version = $version
        Interactive = [bool]$Interactive
        StartSetup = (Get-FileHash "$inputDir/start.exe").Hash
        TargetSetup = (Get-FileHash $target).Hash
        StartCore = $startCore
        TargetCore = $targetCore
    } | ConvertTo-Json | Set-Content -LiteralPath "$inputDir/checks.json" -Encoding utf8NoBOM
}

function Start-UpdateSandbox {
    $source = [Security.SecurityElement]::Escape($inputDir)
    $sink = [Security.SecurityElement]::Escape($outputDir)
    $config = @"
<Configuration>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MappedFolders>
    <MappedFolder>
      <HostFolder>$source</HostFolder>
      <SandboxFolder>C:\YtmQA</SandboxFolder>
      <ReadOnly>true</ReadOnly>
    </MappedFolder>
    <MappedFolder>
      <HostFolder>$sink</HostFolder>
      <SandboxFolder>C:\YtmResult</SandboxFolder>
      <ReadOnly>false</ReadOnly>
    </MappedFolder>
  </MappedFolders>
  <LogonCommand>
    <Command>cmd.exe /d /k C:\YtmQA\runner\SignedUpdateTest.exe $run</Command>
  </LogonCommand>
</Configuration>
"@
    $wsb = Join-Path $work 'Update-Offline.wsb'
    [IO.File]::WriteAllText($wsb, $config)
    Start-Process -FilePath $sandbox -ArgumentList "`"$wsb`""
}

function Wait-TestResult {
    $deadline = [DateTime]::UtcNow.AddMinutes($(if ($Interactive) { 17 } else { 8 }))
    $last = 'startup'
    while ([DateTime]::UtcNow -lt $deadline) {
        if (Test-Path -LiteralPath $result -PathType Leaf) {
            $handle = [IO.File]::Open($result, 'Open', 'Read', [IO.FileShare]'ReadWrite, Delete')
            try {
                if ($handle.Length -gt 1024) { throw 'Oversized test report.' }
                $reader = [IO.StreamReader]::new($handle)
                try { $status = $reader.ReadToEnd() | ConvertFrom-Json }
                finally { $reader.Dispose() }
            } finally { $handle.Dispose() }
            if ($status.run -cne $run -or $status.stage -cnotmatch '^[a-z-]+$') { throw 'Unexpected test report.' }
            if ($status.stage -ne $last) {
                $last = $status.stage
                Write-Host "Test stage: $last"
                if ($last -eq 'tray') { Write-Host 'Use the tray in Windows Sandbox to download and install the update.' }
            }
            if ($status.status -ceq 'failed') { throw "Update test failed during $last." }
            if ($status.status -ceq 'passed' -and $last -eq 'cleanup') {
                Write-Host '[OK] Signed update passed. Restart, pairing, port, privacy and cleanup verified.' -ForegroundColor Green
                return
            }
            if ($status.status -cne 'running') { throw 'Invalid update test status.' }
        }
        if ($hosted) { throw 'Test runner did not report completion.' }
        Start-Sleep -Seconds 1
    }
    throw "No final result received. Last stage: $last."
}

[void][IO.Directory]::CreateDirectory($inputDir)
[void][IO.Directory]::CreateDirectory($outputDir)
try { New-TestInput }
finally {
    foreach ($item in 'old', 'new', 'source.zip') {
        $path = Join-Path $work $item
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
}
Write-Host "Test result: $result"
if ($hosted) {
    & "$inputDir/runner/SignedUpdateTest.exe" $run
    if ($LASTEXITCODE) { throw "Signed update test exited with $LASTEXITCODE." }
} else {
    Start-UpdateSandbox
}
Wait-TestResult
if (!$hosted) { Write-Host "Close the sandbox. You can then remove $work." }
