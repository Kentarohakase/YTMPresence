# Signing YTMPresence updates

YTMPresence uses a dedicated P-256 key to check a detached signature over the exact bytes of `SHA256SUMS.txt`. The app checks the signed hash for the advertised, newer Windows x64 setup before downloading it and again with the file locked before launch. The signature uses ECDSA with SHA-256 and DER encoding. Preserve the manifest bytes, including line endings.

You can create the key locally with PowerShell 7.4 or newer. This check is independent of Windows Authenticode and SmartScreen. A build without a usable embedded public key can still announce releases. It cannot download or install them in the app.

## One-time setup

The project public key is already in the repository. Check its fingerprint against your trusted copy before signing.

```powershell
pwsh -NoProfile -File ./scripts/update-signing.ps1 -Action CheckKey
```

For a new project with no existing key pair, run the same command with `-Action Initialize`. Choose a long, unique passphrase and back it up separately. The helper refuses to overwrite an existing key. CheckKey prints the SHA-256 fingerprint of the public key in DER SubjectPublicKeyInfo format. Keep a separate copy of the fingerprint so you can compare it before signing future releases.

| File | Handling |
| --- | --- |
| `$HOME/.ytmpresence/update.private.pem` | Encrypted private key. Keep it on your signing machine with a separate offline backup. Never commit it, upload it to GitHub or share it in chat. |
| `YTMPresence.Core/Updates/UpdateSigningKey.pem` | Public key. Confirm it contains a single PUBLIC KEY block. Commit it before building the first protected release. Record a trusted copy separately. |

To use a different local private key location, supply the same `-PrivateKeyPath` outside the repository to Initialize and Sign. Keep that directory out of synced folders. Private key operations are disabled in CI.

## Build and test

On Windows with the .NET 10 SDK, rebuild after adding the public key. Include the [release QA checks](RELEASE_QA.md).

```powershell
dotnet build YTMPresence.slnx -c Release
dotnet test YTMPresence.Core.Tests/YTMPresence.Core.Tests.csproj -c Release --no-build
dotnet run --project tests/windows/YTMPresence.Windows.Tests.csproj -c Release
```

Use [the signed update test](RELEASE_QA.md#local-updater-hotfix-test) to exercise setup and signature failures in Windows Sandbox. It uses a fresh test key and never reads your private key. The Core tests also replace an already verified file before launch and change both the installer and its checksum without a valid signature. Neither case may reach the launcher. Never sign a test package with your production key.

## Approve a release

1. Review the tagged commit, release workflow and embedded public key against your trusted copy. The tag workflow creates a **draft**. Check the Actions run belongs to the reviewed commit and completed successfully.
2. Download the `YTMPresence-<version>-release` workflow artifact from that run and extract it to a new folder. Use the exact files from the reviewed build. A checksum match alone cannot establish that the build is trustworthy. Never sign files supplied only by a release publisher.
3. On the signing machine, run the following commands with the extracted folder. The helper recomputes all four hashes, checks the expected version and names, signs the original manifest and verifies the result. Stop on any error.

```powershell
$release = Read-Host 'Folder containing the reviewed release files'
./scripts/update-signing.ps1 -Action Sign -ReleaseRoot $release
./scripts/update-signing.ps1 -Action Verify -ReleaseRoot $release
```

4. Transfer only the new `SHA256SUMS.txt.sig` to the release publisher and attach it alongside the five existing draft files. Download those six draft assets into a **fresh** folder. With the same reviewed public key, run the following check on the downloaded files.

```powershell
$draft = Read-Host 'Folder containing the six draft assets'
./scripts/update-signing.ps1 -Action Verify -ReleaseRoot $draft
```

5. Check the draft contains exactly the expected assets and no additional installers. Publish only after a successful check. If a draft already exists, review it before taking further action. The workflow never overwrites a release.

## First install and key replacement

The installed app must already trust the public key. For the first protected version, distribute the installer hash or public key through a separately trusted channel. Verify the installer against that information or build from reviewed source. An older checksum-only updater cannot secure its own transition.

The helper supports one key at a time. For a planned key change, distribute a separately verified build with the new public key and communicate the change independently. If the private key is lost or compromised, stop signing, publish a warning through an independent channel and provide a separately verified replacement build. Never accept a replacement key from the release being checked.
