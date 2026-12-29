# YTMPresence

[![Latest release](https://img.shields.io/github/v/release/Kentarohakase/YTMPresence)](https://github.com/Kentarohakase/YTMPresence/releases/latest) [![Downloads](https://img.shields.io/github/downloads/Kentarohakase/YTMPresence/total)](https://github.com/Kentarohakase/YTMPresence/releases) [![Chrome Web Store](https://img.shields.io/chrome-web-store/v/obdinnbalnbmpkcaopnhnkdgdkcgligi?label=Chrome%20Web%20Store)](https://chromewebstore.google.com/detail/ytm-discord-presence-brid/obdinnbalnbmpkcaopnhnkdgdkcgligi) [![Users](https://img.shields.io/chrome-web-store/users/obdinnbalnbmpkcaopnhnkdgdkcgligi?label=Users)](https://chromewebstore.google.com/detail/ytm-discord-presence-brid/obdinnbalnbmpkcaopnhnkdgdkcgligi) [![CI](https://img.shields.io/github/actions/workflow/status/Kentarohakase/YTMPresence/ci.yml?branch=main&label=CI)](https://github.com/Kentarohakase/YTMPresence/actions/workflows/ci.yml) [![License: MIT](https://img.shields.io/github/license/Kentarohakase/YTMPresence)](https://github.com/Kentarohakase/YTMPresence/blob/main/LICENSE) ![Platform: Windows](https://img.shields.io/badge/platform-Windows-0078D6)

YTMPresence shows the current YouTube Music track as Discord Rich Presence. The project consists of two parts:

- a local companion app in the tray that talks to Discord
- a browser extension that sends the current YouTube Music state to the companion

Install [YTM Discord Presence Bridge](https://chromewebstore.google.com/detail/ytm-discord-presence-brid/obdinnbalnbmpkcaopnhnkdgdkcgligi) from the Chrome Web Store and the [Windows companion](https://github.com/Kentarohakase/YTMPresence/releases) from GitHub. Both are required.

**1.7.0 is in testing.** GitHub releases and Chrome Web Store updates are published separately. See the dated [release status](docs/STORE_SUBMISSION_CHECKLIST.md#release-status) for confirmed releases, recorded submissions and unverified store status.

## Installation

### Requirements

- Windows (x64) with the Discord desktop app.
- Chrome or Edge 116 or later, or Firefox Desktop 142 or later.
- Version 1.5.0 and later include .NET in the setup and ZIP; no separate runtime installation is needed.
- Version 1.4.0 and earlier require both x64 runtimes from the [.NET 10 download page](https://dotnet.microsoft.com/download/dotnet/10.0):
  - **.NET Desktop Runtime 10**
  - **ASP.NET Core Runtime 10**

  The Desktop Runtime alone is not enough; without the ASP.NET Core Runtime the companion does not start.

### 1. Start the companion

Run `YTMPresence.exe`. Its tray icon appears in the Windows notification area.

On first start, the app generates a security token and saves its settings to:

```text
%APPDATA%\YTMPresence\settings.json
```

### 2. Follow the four setup steps

Choose **Open first steps** in the companion tray menu to open **Getting started**. In the 1.7.0 development build, look under **Setup**. The guide shows the companion version and these steps:

1. **Install the extension.** For Chrome/Edge, use [YTM Discord Presence Bridge in the Chrome Web Store](https://chromewebstore.google.com/detail/ytm-discord-presence-brid/obdinnbalnbmpkcaopnhnkdgdkcgligi). Firefox uses the [instructions below](#firefox-desktop).
2. **Copy the token** in the guide or through the tray menu. In 1.7.0, the guide and the extension options mask the token. Keep the token and your settings file private.
3. **Save and check in the extension options.** Paste the token, then choose **Save and check**. The extension saves the settings and waits for the companion to accept the token on the active connection. The default URL is `ws://127.0.0.1:17373/ws`, with `localhost` as a fallback when no custom URL is saved. If you changed the companion's address, enter its displayed URL in the extension's **Advanced settings**.
4. **Open YouTube Music.** After switching extensions, reload existing [YouTube Music tabs](https://music.youtube.com/), then start a track and check the visible presence in Discord.

These setup controls apply to extension 1.5.0 and later. Version 1.4.0 has separate **Save** and **Test connection** buttons on its options page. The popup keeps **Test connection** in all versions.

Each browser profile keeps separate settings for the store and local copies of the extension. **Enable only one YTMPresence extension per profile.** Paste the token into the options of the copy you use.

Check the popup or options for the extension version, installation type and companion version. A local build can have the same version as the published extension. **Package installation** alone cannot tell you where the package came from. The other labels are **Local/unpacked**, **Managed** and **Unknown**. If the companion omits its version, the extension shows **Not reported**. Different versions can still connect.

| Status or result | Next action |
| --- | --- |
| Settings unavailable | Reopen the options page to retry reading the saved settings. |
| Token missing | Copy the token from the companion, paste it in the extension options and choose **Save and check**. |
| Connecting / Checking token | Keep the companion running and wait for the four-second check. Opening a socket alone does not produce a green badge. |
| Saved – token rejected | The settings were saved, but authentication failed. Copy the current companion token and save and check again. |
| Saved – companion unreachable / Connection interrupted | Start the companion and retry. If needed, check the advanced URL. Network failures reconnect automatically with delays from 500 ms to 10 seconds. |
| Not saved | Reopen options and retry saving. The previously saved connection has not been replaced by the failed write. |
| Companion connected, no track data | Open YouTube Music or reload its existing tab and start a track. |

Unsaved changes are marked in the options. Connection status and the popup's **Test connection** use the saved settings. A working companion connection does **not** confirm that Discord accepted or displays the presence; check Discord itself.

The extension follows the browser language and the companion follows the Windows language. Both support German and English. Choose **Later** to leave setup or **Done** to mark it complete manually.

#### Firefox Desktop

Firefox Desktop 142 or later can load the Firefox archive from the release.

1. Extract `YTMPresence-extension-firefox.zip`.
2. Open `about:debugging#/runtime/this-firefox`.
3. Choose **Load Temporary Add-on…** and select the extracted `manifest.json`.
4. Continue with token copying and **Save and check** above.

#### Developer setup: unpacked Chrome/Edge extension

1. Open `chrome://extensions` or `edge://extensions` and enable developer mode.
2. Choose **Load unpacked** and select the repository's `YTMPresence/extension` folder (or the extracted Chromium release extension).
3. Disable other YTMPresence installations in this profile and configure this installation's token.
4. After source changes, reload the extension, then reload existing YouTube Music tabs. Options should show **Local/unpacked**.

### Multiple YouTube Music tabs

The extension selects one tab per browser profile. While that tab is playing, switching to a paused tab leaves the displayed track unchanged. If you pause the selected tab, another playing tab takes over. If all tabs are paused, the extension keeps the current selection.

If the selected tab closes, reloads, navigates away or is discarded, another available tab takes over. After a background-worker restart, the extension retrieves the latest state from open tabs and prefers a playing tab. When no source remains, the popup clears its track and the companion clears Discord presence after the idle timeout (120 seconds by default).

### Several browsers or profiles

Since version 1.6.0, the companion has applied the same rule across browsers and profiles. If the selected source disconnects, another available source takes over. Open diagnostics to see which source supplies the track, for example "Edge 155 #3". In 1.7.0, the companion ignores playback reports older than 15 seconds when looking for another playing source. A connection check doesn't refresh the track. Closing the last tab can leave the browser connection open. The companion stops offering the link and forwarding playback commands when the last report expires (up to 15 seconds for playback, or the shorter of the pause and idle timeouts for a paused track).

## Changelog

All release changes are listed in [CHANGELOG.md](CHANGELOG.md).

Planned improvements, priorities and completion criteria are tracked in [ROADMAP.md](ROADMAP.md).

## Publishing the extension

Store copy and privacy information:

- [Chrome Web Store](docs/CHROME_WEB_STORE.md)
- [Extension privacy notice](docs/EXTENSION_PRIVACY.md)
- [Terms of use](docs/TERMS.md), also meant as the Discord application's Terms of Service link
- [Store submission checklist](docs/STORE_SUBMISSION_CHECKLIST.md)

## Updates

Choose **Check for updates** in the tray menu. The menu stays open while the app checks GitHub. If a newer version is available, it appears below the command. Enable `CheckForUpdatesOnStartup` to check when the app starts.

In 1.7.0, the menu entry and notification open the release page if the app lacks a valid public key or the release lacks a setup or checksum file. Otherwise they open the update window. Choose **Download** to verify the signature and fetch the installer. **Install** becomes available after verification.

The updater applies these checks.

- **Release signature** — the updater checks the exact bytes of `SHA256SUMS.txt` against `SHA256SUMS.txt.sig` using the P-256 public key embedded in the installed app. It requires the signed setup name to match the newer version. A failed check stops the update before the setup download.

- **Mandatory SHA256 verification**: the release must include `SHA256SUMS.txt` with exactly one entry matching the setup file name and computed hash. A missing checksum file or entry, duplicate or conflicting entries, or an invalid or mismatched hash blocks installation.
- **Permitted update sources**: updates are downloaded only over HTTPS from `api.github.com`, `github.com`, `release-assets.githubusercontent.com` and the older asset host `objects.githubusercontent.com`. The initial URL, every redirect and the final target are checked. HTTP, direct IP addresses, loopback, private and link-local targets, and other hosts are rejected. Standard TLS certificate validation applies; there is no custom DNS pinning. For local QA only, `scripts/test-update-flow.ps1` can use an HTTP loopback source through the explicit `AllowLoopbackUpdateSource` setting.
- **Size limits and timeouts**: downloads are limited to 300 MB for setup, 64 KB for checksums, 72 bytes for the signature and 4 MB for release metadata. Limits are checked against Content-Length before downloading and enforced while streaming. Connection, stall and overall timeouts apply. Cancellation through the window or app shutdown also triggers cleanup.
- **Temporary files**: each update attempt uses a separate directory under `%TEMP%\YTMPresence\updates`. Downloads use a `.part` file, renamed only after a successful hash check; a `.part` file is never launched. Failed or cancelled downloads are removed when the operation ends. Once setup starts, the companion leaves the running installer alone. On restart it removes the marked installer and retries for about 16 seconds if Windows still has it open. It tries again on the next start if necessary.
- **Verification immediately before launch**: the signature, file name, size and SHA256 are checked again before setup starts. The file stays locked against modification during launch. YTMPresence exits only after setup starts and remains usable if launch fails.

**First installation** — use a trusted build or a separately verified installer to establish the first public key. Older installations that check only SHA256 cannot authenticate this transition. Windows publisher trust and SmartScreen are separate from in-app update verification.

**Stopping the running app during installation**: the installer asks the instance running from the target directory to shut down through a path-bound local mechanism. If it does not respond, Windows Restart Manager closes processes holding files open in the installation folder. Processes are not terminated by file name, and a portable copy running from another folder is left untouched.

## Tray menu

In the **1.7.0 development build**, control playback in your YouTube Music tab. The companion removes the old mini-player settings on first start. You can keep your extension and token. Closing all windows leaves the companion running in the Windows notification area. Choose **Exit** to stop it.

Right-click the icon to see the selected browser, current track and Discord status. **Connected · Waiting for music** means the extension has authenticated but has no current track. Discord's last reply tells you whether it accepted an update or a request to clear the activity. To verify what other people see, check your profile from a second account.

### Listen without sharing

Turn off **Show in Discord**. Music continues and the extension still reports playback locally. The companion stops sending tracks and asks Discord to clear the current activity. If the request is still pending, the previous activity may remain visible until Discord responds. The companion retries automatically.

Sharing is on by default. The companion remembers your choice across restarts. If it can't save your choice to turn sharing off, it stops sending tracks for this session and warns you that sharing could resume after a restart. When you turn sharing back on, the companion uses current playback data and your pause and ad preferences.

### Copy a song link

**Copy song link** puts `https://music.youtube.com/watch?v=VIDEO_ID` on your clipboard without playlist, time or tracking parameters. You decide where to paste it. The action requires a current track with a matching YouTube Music watch link. It's unavailable for ads, the home page, search results and conflicting IDs. In title mode the extension supplies a search link, so copying is unavailable there too.

### Other controls

- **Open YouTube Music** opens [YouTube Music](https://music.youtube.com/) in your default browser.
- **Display** lets you clear the activity on pause with **Only while playing**. For ads, choose **Show as ad**, **Ignore** (skip the update) or **Clear presence**.
- **Settings** lets you change the server, token, Discord client ID and display options. By default, the activity uses the album cover when available and the YTM Presence logo otherwise. The member list shows "Listening to" followed by the song title.
- **Open diagnostics** shows the local connection, track, Discord and security details. You can [copy or export a summary](#reporting-a-bug).
- **Setup** groups the first steps, autostart at Windows login and **Copy token**.
- **Maintenance** shows server and security status and lets you open the log or its folder. **Generate new token** replaces the token, restarts the local server and copies the new token to the clipboard. If you generate one in Settings, save it before copying it. Update the token in every extension you use.

## Building a release

### Development checks

Run the Release build and tests from the repository root on Windows.

```powershell
dotnet build YTMPresence.slnx -c Release
dotnet test YTMPresence.Core.Tests/YTMPresence.Core.Tests.csproj -c Release --no-build
dotnet run --project tests/windows/YTMPresence.Windows.Tests.csproj -c Release --no-build
node --test
```

Use the .NET 10 SDK and Node.js 24 to match CI. The extension tests use Node's built-in runner and browser fixtures. No npm install is needed. The Windows tests exercise the tray menu and four dialogs in German and English at five simulated scales from 100% to 200%.

CI also runs the settings tests on Linux and macOS. A separate Windows runner installs the current setup, removes it, installs 1.6.5 from a pinned checkout and upgrades the running app. See [release QA](docs/RELEASE_QA.md) for the checks that still need a browser, Discord or a physical display.

[Dependabot](.github/dependabot.yml) checks GitHub Actions, NuGet test packages and the Firefox linter weekly. Review each pull request before merging. Both workflows read the exact `web-ext` version from [package.json](package.json). Review the SDK and Node pins in the release workflow and the [Inno Setup version and checksum](scripts/install-inno-ci.ps1) separately.

### Packaging

Requirements: the .NET 10 SDK, and Inno Setup 6 (`ISCC.exe`) for the setup EXE. GitHub Actions installs Inno Setup automatically.

```powershell
.\scripts\package-release.ps1
```

If Inno Setup is not on the `PATH`, specify the compiler location:

```powershell
.\scripts\package-release.ps1 -InnoSetupCompiler "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
```

The default build is framework-dependent and requires both the .NET 10 Desktop Runtime and the ASP.NET Core Runtime 10 on the target machine.

To include the runtime, as CI and the release workflow do, build a larger self-contained package:

```powershell
.\scripts\package-release.ps1 -SelfContained
```

The script produces:

```text
artifacts\release\YTMPresence-<version>-win-x64-app\
artifacts\release\YTMPresence-extension.zip
artifacts\release\YTMPresence-extension-firefox.zip
artifacts\release\YTMPresence-<version>-win-x64.zip
artifacts\release\YTMPresence-<version>-win-x64-setup.exe
artifacts\release\extension\
artifacts\release\SHA256SUMS.txt
```

Use `YTMPresence-extension.zip` for Chrome and Edge. The `YTMPresence-extension-firefox.zip` archive includes the manifest for Firefox Desktop 142 and later.

Release builds use Inno Setup and retain the file name `YTMPresence-<version>-win-x64-setup.exe` for compatibility with the in-app updater.

Use the setup EXE for ordinary distribution. It installs YTMPresence to `%LOCALAPPDATA%\Programs\YTMPresence` without administrator rights and creates start menu shortcuts. The versioned full ZIP contains the app, extension and `RELEASE.txt`.
The release script verifies the package after building. It removes old versioned app and ZIP artifacts for the same runtime target unless `-KeepOldArtifacts` is set.
Before tagging, follow [update signing](docs/UPDATE_SIGNING.md) and complete the [release QA checklist](docs/RELEASE_QA.md). Tagged builds create a draft. The maintainer signs the reviewed release locally before publication.

To verify an existing release:

```powershell
.\scripts\verify-release.ps1
```

`package-release.ps1` creates `SHA256SUMS.txt` after all artifacts are final. `verify-release.ps1` checks that each artifact has exactly one matching hash entry, with no stale, duplicate or unknown entries. It does not modify files. Pass `-RequireInstaller`/`-RequireSetup` to require the setup EXE as well.

## Troubleshooting

### The companion does not start

If Windows reports that a .NET framework is missing, update to 1.5.0 or later, or install both runtimes listed under [Requirements](#requirements). A message about `Microsoft.AspNetCore.App` means the ASP.NET Core Runtime is missing.

### Discord shows nothing

- Make sure the Discord desktop app is running.
- Check that the companion icon is visible in the tray.
- Reload the YouTube Music tab once.
- In 1.7.0, check that **Show in Discord** is on. Then review the pause and ad settings under **Display**.
- Open diagnostics from the tray. Check for an active source and the last reply from Discord. You can also open the local log under **Maintenance** in 1.7.0.

### The extension is not connected

- Check the token in the extension.
- The companion URL is normally `ws://127.0.0.1:17373/ws`.
- In the extension options, choose **Save and check** to save your inputs and test the connection. To test the saved settings, use **Test connection** in the popup.
- Reload the YouTube Music tab after changing the token.

### Invalid token

If the tray menu or diagnostics window reports invalid tokens:

1. Choose **Copy token** from the tray (under **Setup** in 1.7.0).
2. Open the extension options
3. Replace the token
4. Choose **Save and check**
5. Reload YouTube Music

### Port in use

The companion uses port `17373` by default. Free the port, then open **Settings** and save to retry the connection in 1.7.0. If another app needs that port, choose a different one in **Settings** and update the URL in the extension.

### Corrupt settings

If `settings.json` is invalid, YTMPresence keeps a copy in the same folder as `settings.corrupt-<timestamp>.json` and starts with safe defaults and a new token. Save the new token in the extension to reconnect.

### Reporting a bug

If the problem persists, [open a bug report](https://github.com/Kentarohakase/YTMPresence/issues/new?template=bug_report.yml) with the companion and extension versions, your browser and steps to reproduce it. Never include the security token.

In the 1.7.0 companion, copying diagnostics and creating a ZIP use the same summary. The ZIP contains only `diagnostics.txt`. Review it before sharing. Older reports, raw logs and screenshots of the local diagnostics window can reveal listening activity, computer names or personal file paths.
