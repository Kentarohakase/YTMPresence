#Requires -Version 7.4
using namespace System.Security.Cryptography
using namespace System.IO
using namespace System.Text

param(
  [Parameter(Mandatory)]
  [ValidateSet('Initialize', 'CheckKey', 'Sign', 'Verify')]
  [string] $Action,
  [string] $ReleaseRoot = (Join-Path $PSScriptRoot '../artifacts/release'),
  [string] $PrivateKeyPath = (Join-Path $HOME '.ytmpresence/update.private.pem')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = (Get-Item -LiteralPath (Join-Path $PSScriptRoot '..')).FullName
$pin = Join-Path $root 'YTMPresence.Core/Updates/UpdateSigningKey.pem'
$curve = [ECCurve+NamedCurves]::nistP256
$format = [DSASignatureFormat]::Rfc3279DerSequence

function Read-SigningPassphrase {
  $secret = Read-Host 'Signing key passphrase' -AsSecureString
  try {
    if ($secret.Length -eq 0) { throw 'A passphrase is required.' }
    return [PSCredential]::new('local', $secret).GetNetworkCredential().Password
  } finally {
    $secret.Dispose()
  }
}

function Write-NewFile([string] $Path, [byte[]] $Bytes) {
  $file = [File]::Open($Path, [FileMode]::CreateNew, [FileAccess]::Write, [FileShare]::None)
  try { $file.Write($Bytes, 0, $Bytes.Length) } finally { $file.Dispose() }
}

$key = [ECDsa]::Create($curve)
try {
  if ($Action -in 'Initialize', 'Sign') {
    if ($env:CI) { throw 'Private key operations must run on your signing machine.' }
    $PrivateKeyPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PrivateKeyPath)
    if ($PrivateKeyPath.StartsWith($root + [Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
      throw 'Keep the private key outside this checkout.'
    }
  }

  if ($Action -eq 'Initialize') {
    if ([File]::Exists($pin) -or [File]::Exists($PrivateKeyPath)) {
      throw 'A signing key already exists. Refusing to replace it.'
    }
    $passphrase = Read-SigningPassphrase
    Write-Host 'Repeat the passphrase to confirm.'
    if (![string]::Equals($passphrase, (Read-SigningPassphrase), [StringComparison]::Ordinal)) {
      throw 'The passphrases do not match.'
    }
    $pbe = [PbeParameters]::new([PbeEncryptionAlgorithm]::Aes256Cbc, [HashAlgorithmName]::SHA256, 600000)
    $encrypted = $key.ExportEncryptedPkcs8PrivateKeyPem($passphrase, $pbe)
    [void][Directory]::CreateDirectory([Path]::GetDirectoryName($PrivateKeyPath))
    Write-NewFile $PrivateKeyPath ([Encoding]::ASCII.GetBytes($encrypted))
    Write-NewFile $pin ([Encoding]::ASCII.GetBytes($key.ExportSubjectPublicKeyInfoPem()))
    Write-Host "Back up the encrypted private key outside Git: $PrivateKeyPath"
    Write-Host "Review and commit only the public key: $pin"
    return
  }

  if (![File]::Exists($pin)) { throw 'Missing update public key. See docs/UPDATE_SIGNING.md.' }
  $public = [File]::ReadAllText($pin)
  if ($public -cnotmatch '\A-----BEGIN PUBLIC KEY-----[A-Za-z0-9+/=\r\n]+-----END PUBLIC KEY-----\s*\z') {
    throw 'Only the public update key belongs in this file.'
  }
  $key.ImportFromPem($public)
  if ($key.ExportParameters($false).Curve.Oid.Value -ne $curve.Oid.Value -or
      $key.ExportSubjectPublicKeyInfoPem() -cne $public.Trim().Replace("`r`n", "`n")) {
    throw 'Expected a single public P-256 key.'
  }
  if ($Action -eq 'CheckKey') {
    $fingerprint = [Convert]::ToHexString([SHA256]::HashData($key.ExportSubjectPublicKeyInfo()))
    Write-Host "Valid P-256 update public key. SHA-256 fingerprint: $fingerprint"
    return
  }

  # Only authorize the complete, locally reviewed release for this exact version.
  $version = (Get-Content -LiteralPath (Join-Path $root 'YTMPresence/extension/manifest.json') -Raw | ConvertFrom-Json).version
  if ($version -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$') { throw 'Invalid release version.' }
  $dir = (Get-Item -LiteralPath $ReleaseRoot).FullName
  $manifest = Join-Path $dir 'SHA256SUMS.txt'
  $bytes = [File]::ReadAllBytes($manifest)
  $files = @("YTMPresence-$version-win-x64.zip", 'YTMPresence-extension.zip',
             'YTMPresence-extension-firefox.zip', "YTMPresence-$version-win-x64-setup.exe")
  $lines = foreach ($name in $files) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $dir $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $name"
  }
  $expected = ($lines -join "`n") + "`n"
  $actual = [Encoding]::ASCII.GetString($bytes)
  if (!$actual.Equals($expected, [StringComparison]::Ordinal) -and
      !$actual.Equals($expected.Replace("`n", "`r`n"), [StringComparison]::Ordinal)) {
    throw 'The release files and SHA256SUMS.txt do not match the expected package.'
  }

  if ($Action -eq 'Sign') {
    if ([File]::Exists("$manifest.sig")) { throw 'A signature already exists. Verify it before re-signing.' }
    $signer = [ECDsa]::Create()
    try {
      $signer.ImportFromEncryptedPem([File]::ReadAllText($PrivateKeyPath), (Read-SigningPassphrase))
      if ($signer.ExportSubjectPublicKeyInfoPem() -cne $key.ExportSubjectPublicKeyInfoPem()) {
        throw 'This private key does not match the embedded public key.'
      }
      $signature = $signer.SignData($bytes, [HashAlgorithmName]::SHA256, $format)
    } finally { $signer.Dispose() }
  } else {
    $signature = [File]::ReadAllBytes("$manifest.sig")
  }

  if (!$key.VerifyData($bytes, $signature, [HashAlgorithmName]::SHA256, $format)) {
    throw 'Invalid update signature.'
  }
  if ($Action -eq 'Sign') { Write-NewFile "$manifest.sig" $signature }
  Write-Host "Verified YTMPresence $version and its update signature: $manifest.sig"
} finally {
  $passphrase = $null
  $key.Dispose()
}
