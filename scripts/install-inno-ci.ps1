$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or !$IsWindows) {
    throw 'This compiler setup requires a Windows GitHub Actions runner.'
}

# Microsoft winget-pkgs, JRSoftware.InnoSetup 6.7.3
$version = '6.7.3'
$sha256 = '9c73c3bae7ed48d44112a0f48e66742c00090bdb5bef71d9d3c056c66e97b732'
$tag = 'is-' + $version.Replace('.', '_')
$installer = Join-Path $env:RUNNER_TEMP "innosetup-$version.exe"
$dir = Join-Path $env:RUNNER_TEMP "inno-$version"
$url = "https://github.com/jrsoftware/issrc/releases/download/$tag/innosetup-$version.exe"
Invoke-WebRequest -Uri $url -OutFile $installer -MaximumRetryCount 2 -RetryIntervalSec 5
if ((Get-FileHash -LiteralPath $installer -Algorithm SHA256).Hash -ne $sha256) {
  throw "Inno Setup $version failed the SHA-256 check."
}
$signature = Get-AuthenticodeSignature -FilePath $installer
if ($signature.Status -ne 'Valid') { throw $signature.StatusMessage }

$arguments = @('/CURRENTUSER', '/PORTABLE=1', '/VERYSILENT', '/SUPPRESSMSGBOXES',
               '/NORESTART', '/SP-', '/NOICONS', ('/DIR="{0}"' -f $dir))
$install = Start-Process -FilePath $installer -ArgumentList $arguments -Wait -PassThru
if ($install.ExitCode -ne 0) { throw "Inno Setup exited with $($install.ExitCode)." }

$iscc = Join-Path $dir 'ISCC.exe'
# ISCC.exe reports 0.0.0.0 in its file metadata. Query the loaded
# compiler engine with a minimal script and disable installer output.
$probe = @('[Setup]', 'AppName=VersionCheck', 'AppVersion=1', 'DefaultDirName={tmp}\VersionCheck') |
  & $iscc /O- -
$probe
$pattern = '^Compiler engine version: .* ' + [regex]::Escape($version) + '(?: |$)'
if ($LASTEXITCODE -ne 0 -or !($probe -match $pattern)) {
  throw "Could not confirm Inno Setup compiler version $version."
}
"INNO_SETUP_COMPILER=$iscc" >> $env:GITHUB_ENV
