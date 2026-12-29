# Release QA

Review the CI run for the proposed commit and record the manual results before tagging.

## Automated coverage

| Job | What it checks |
| --- | --- |
| Build, test & lint | Release build, Core tests, extension fixtures, both packaged extensions and Firefox lint. The Windows runner also exercises the tray and four dialogs in German and English at 100%, 125%, 150%, 175% and 200% simulated scaling. |
| Windows setup and upgrade from 1.6.5 | Builds both setups from source. Installs the current German setup on a fresh runner, starts the app and removes it. Installs 1.6.5, starts it with a custom port, then runs the English upgrade. Checks shutdown, startup, shortcuts, installed versions, autostart, preferences, token retention and removal of the old mini-player settings. Uninstalls again and checks that the profile remains. |
| Signed update and tamper checks | Builds two self-contained Windows installers with a disposable key. Checks rejection of a changed manifest, signature and installer. Updates 1.6.99 through the verified launch path, restarts the installed app and checks the profile and temporary folder. |
| Settings on Ubuntu and macOS | File access, saved preferences, temporary files and recovery copies. |

The [installer test](../scripts/test-installer-ci.ps1) runs only on a disposable GitHub-hosted Windows runner. It uses a machine with the SDK installed. Keep the [offline sandbox test](#clean-test), [signed update exercise](#local-updater-hotfix-test) and [live checks](#170-live-checks) separate.

## Before tagging

- Check the reviewed public key using `pwsh -File ./scripts/update-signing.ps1 -Action CheckKey`. Follow [update signing](UPDATE_SIGNING.md) for initial setup and release approval.
- `Directory.Build.props` and `YTMPresence/extension/manifest.json` specify the same version.
- `CHANGELOG.md` contains an entry for this version.
- `./scripts/verify-version-consistency.ps1 -RequireChangelog` passes.
- Run `dotnet restore YTMPresence.slnx` followed by `dotnet build YTMPresence.slnx -c Release --no-restore` with the .NET 10 SDK.
- `dotnet test YTMPresence.Core.Tests/YTMPresence.Core.Tests.csproj -c Release --no-build` passes.
- On Windows, run `dotnet run --project tests/windows/YTMPresence.Windows.Tests.csproj -c Release` for simulated layout checks. Record actual display scaling and monitor changes separately.
- `node --test` passes the extension behavior suite (Node.js 20 or later; no npm install required).
- `.\scripts\package-release.ps1 -SelfContained` produces the app, bundle ZIP, extension ZIP (Chromium), extension ZIP (Firefox), Inno Setup EXE and then `SHA256SUMS.txt` (only once all artifacts are final).
- `.\scripts\verify-release.ps1 -RequireSetup` reports the expected version and runtime target and verifies `SHA256SUMS.txt` against the artifacts without rewriting the list.
- Check both archives with `.\scripts\verify-extension-archives.ps1`. Use the same linter as CI on the extracted Firefox build.

```powershell
$webExt = (Get-Content -LiteralPath package.json -Raw | ConvertFrom-Json).devDependencies.'web-ext'
npx --yes "web-ext@$webExt" lint --source-dir artifacts/release/archive-check/YTMPresence-extension-firefox
```

## Release artifacts

- `YTMPresence-<version>-win-x64-setup.exe` starts without administrator rights.
- The setup shows the Inno Setup wizard and installs to `%LOCALAPPDATA%\Programs\YTMPresence`.
- `YTMPresence-<version>-win-x64.zip` contains `app/`, `extension/` and `RELEASE.txt`.
- `YTMPresence-extension.zip` contains the manifest, scripts, `i18n.js`, `_locales/`, options, popup and all icons.
- `YTMPresence-extension-firefox.zip` contains the same files plus `browser_specific_settings` in the manifest.
- `SHA256SUMS.txt` covers the bundle ZIP, both extension ZIPs and the setup EXE.

## Installation test

- Run the setup over an existing installation.
- YTMPresence starts after installation.
- The start menu shortcut launches the app.
- Windows lists YTMPresence among the installed apps.
- Uninstallation removes the start menu entry, the autostart value, the app folder and the Windows uninstall entry.

## Update test

- Install an older test build with the same public key. With no usable key, or with a missing setup or checksum URL, check that the tray entry and notification open the release page.
- Run `Check for updates` from the tray menu. The menu stays open, the entry shows the running check, and the update entry appears below it without reopening the menu.
- With the test key and both assets available, click the notification. Confirm that the update window opens in the foreground. Repeat after a restart with `CheckForUpdatesOnStartup` enabled. Note whether clicking the notification later in the Windows notification center does anything.
- With the same test release, verify that the menu opens the same window.
- With a signed test release, `Download` is enabled and `Install` is disabled at first. Check progress, target path and confirmation of both signature and SHA256.
- `Install` becomes available only after verification and starts setup after rechecking the signature and SHA256. **YTMPresence then exits by itself** (the installer no longer terminates the app by process name).
- The setup window stays visible after YTMPresence has exited.
- **The app exits by itself within a few seconds, without a Restart Manager dialog.** This checks that `GetInstanceKey` in the installer and `InstallerCoordination.GetInstanceKey` in the app produce the same key. CI also checks that the installed app receives the shutdown request during upgrade and uninstall. A Restart Manager dialog or shutdown timeout indicates a key mismatch, even if the update completes.
- Cancelling during the download removes the temporary files under `%TEMP%\YTMPresence\updates`.
- Closing the update window or shutting down the app aborts running downloads and attempts to remove their working directories.
- A missing or changed `SHA256SUMS.txt` or `SHA256SUMS.txt.sig` blocks installation. Repeat with a changed setup and matching changed checksum. The app must remain usable.
- A portable YTMPresence copy running in parallel from another folder in a different user session is left untouched by the installation.
- After installation the app reports the new version.

## Upgrade from 1.6.5

The automated upgrade uses a fresh build of [the 1.6.5 sources](https://github.com/Kentarohakase/YTMPresence/commit/929794cc288f1c1a6690989fb8fcfafa9ad88148). Repeat the steps below with the published installer and a browser profile that already has the extension.

On 2026-12-16, the maintainer reported that the mini player was gone. With all companion windows closed, the tray icon stayed visible and the extension stayed connected. Discord reflected track changes, pauses, resumes and seeks. Rich Presence returned automatically after a Discord restart during playback. When the maintainer restarted Discord while paused and then resumed playback, Discord showed the correct track again. Neither test required reloading YouTube Music. The browser and component versions were not recorded. The upgrade from 1.6.5 still needs a live check.

- In a test profile, finish setup in 1.6.5, move the mini player, enable **Top** and close it. Set a custom port in both the companion and extension. Play a track and confirm it appears in Discord.
- Update only the companion. Check that the existing extension reconnects on the same port without entering the token again. The setup guide should stay closed. Check autostart, Discord preferences and the update setting.
- Check that **Open YouTube Music** opens the site in the default browser. Open settings and diagnostics from the tray. There should be no mini-player entry.
- Close every companion window. Change tracks, pause, resume and seek in YouTube Music. Restart Discord during playback, then repeat while paused. Check the visible activity against the configured pause policy and the track in diagnostics. The tray icon should remain available throughout.
- Choose **Exit** in the tray menu. Verify that the process exits, the tray icon disappears and the companion releases its port.
- Close the YouTube Music tabs and restart the companion. Verify that setup stays closed. Before the first track arrives, diagnostics should show **No track** (**Kein Track** in German). Check that `PlayerWindow` is absent from `settings.json`. Keep that file private. The diagnostics ZIP should contain no settings file.
- Repeat with the 1.5.0 extension. Check that long cover URLs truncated by that version fall back to the configured image. Separately, pair the current extension with the 1.6.5 companion. Use the mini player in 1.6.5 to pause, resume and skip. Verify that only the selected tab responds, including after a worker restart. With all tabs closed, the commands should have no effect.

## 1.7.0 live checks

These checks are open for the current development build. The observations above cover an earlier build. Use a disposable Windows profile or VM with test credentials. Record the commit, Windows and Discord versions, browser and extension versions, installation type and results. Keep tokens out of screenshots and test notes.

### Browser and Discord

Run each case in Chrome, Edge and the packaged Firefox extension. Include the [multiple-tab checks](#multiple-tabs-in-one-browser-profile), [album art](#discord-album-art) and [Discord title link](#discord-title-link).

- Start with a new profile and no music. A successful connection test counts the extension once. Repeat it and wait for a keepalive. The tray should still be waiting for music, with no track age or successful Discord reply before the first command.
- Play a track, then turn off **Show in Discord** during a track change. Playback and local updates continue. Check from another account that the activity disappears. Repeat while Discord is unavailable. Check for an unconfirmed clear and a retry when Discord returns.
- While sharing is off, change tracks, play an ad, switch browsers and restart Discord and the companion. Verify that sharing stays off. Turn it back on during playback, after pausing, during an ad and after closing every source. Only current data allowed by the selected settings should appear. Repeat with rapid toggles.
- Play in two profiles. Disconnect the selected one with the other playing, paused or silent for more than 15 seconds after playing. Test the same song at different positions. Check the source, progress and link. A stale playing source must not take over. After the idle or pause timeout, restart Discord and check that the expired track stays gone.
- Copy a song link with playlist, time and tracking parameters. Expect only `https://music.youtube.com/watch?v=VIDEO_ID`. Try an ad, the home page, search results and a title without a valid watch link. Switch sources while the menu is open. An invalid or expired selection must leave the clipboard untouched. Check the error when another application holds the clipboard.

### Settings and reports

- On a fresh browser profile, check that the extension masks the token. Set a custom local path in the companion and extension. Verify that copied browser diagnostics omit that path and any query parameters.
- Start the companion with its configured port occupied. Free the port, save unchanged settings and confirm that the extension reconnects. Repeat in German and English.

- For each of **Show as ad**, **Ignore** and **Clear presence**, toggle **Only while playing** in the tray, restart and compare the selected values in both places. Check the effect during playback and ads.
- With Settings and the setup guide open, generate a new token from the tray. Copy the active token from each window and verify it through the extension's connection check. Save only a display option in Settings. Check that the connection stays open and the new token still works. Reopen Settings and confirm the token stayed masked throughout.
- Make the test settings file unwritable. Verify that failed saves show an error and retain the prior values. If turning off sharing fails to save, the companion must stop sending tracks for this session and warn that the choice may be lost on restart. Restore write access before continuing.
- Compare the copied Windows report with the ZIP's only entry, `diagnostics.txt`. They should have the same fields, though elapsed times can change. Check for versions, browser type and connection results. Neither report nor the archive names should include credentials, user or machine names, paths, track metadata, URLs, raw errors or logs.

### Windows display and input

Use German and English at 100%, 125%, 150%, 175% and 200% in a test environment. Repeat on a small work area and move each window between monitors with different scales. Record any unavailable hardware checks as open.

- In Settings, Diagnostics, Getting started and the update window, test long values, error messages and scrolling. Use Tab, Shift+Tab and Enter. Confirm that focus stays visible and all fields and buttons remain reachable.
- Open the tray menu with a long title. Use both the mouse and arrow keys, Enter and Escape. Check focus, the current ad choice, the separate token actions and the version. Confirm that normal actions dismiss the menu and the [update check](#update-test) keeps it open.

## Local updater hotfix test

Run this from a committed checkout on Windows with PowerShell 7.4 or newer, the .NET 10 SDK, Inno Setup 6 and Windows Sandbox. Close any existing sandbox first.

```powershell
pwsh -NoProfile -File ./scripts/test-signed-update.ps1
```

The script exports the current commit into two temporary folders. It builds a 1.6.99 client and the current target with the same disposable public key. The private key exists only in memory. The offline guest reads the packages from a read-only folder and sends progress and the final result to the host through a separate per-run folder. Keep the host terminal open. Only a final `[OK]` confirms success. If the run stops, check the last stage on the host and the error in the guest.

The automatic run uses the Core updater and the silent installer. To check the actual tray buttons, add `-Interactive`. Wait for the `tray` stage, then check for updates, download, install and launch the new app. Both modes check the new process, health endpoint, app, Core DLL, extension, Windows registration, pairing, port, privacy setting and cleanup. Close the sandbox before deleting the test folder printed by the script. Never distribute these installers.

### Existing test packages

- Build a release candidate with `.\scripts\package-release.ps1`.
- In an isolated checkout with a disposable test key, sign the local release candidate using the [signing helper](UPDATE_SIGNING.md). Install an older test build with that same public key.
- Run `.\scripts\test-update-flow.ps1 -SetupPath .\artifacts\release\YTMPresence-<version>-win-x64-setup.exe`.
- Complete the manual in-app update test described by the script.
- End the script with Enter and check that the original `settings.json` was restored.

## Silent installation test

- Only run this on a fresh Windows profile or in a VM.
- Run `.\artifacts\release\YTMPresence-<version>-win-x64-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-`.
- Check that `%LOCALAPPDATA%\Programs\YTMPresence\app\YTMPresence.exe` exists.
- Run `%LOCALAPPDATA%\Programs\YTMPresence\unins000.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.
- Check that the app folder, start menu entry and Windows uninstall entry were removed.

## Clean test

- Install on a fresh Windows profile or in a VM.
- Use a machine without any .NET runtime or SDK (`dotnet --list-runtimes` is not found or lists nothing). The self-contained setup starts the app there without further downloads.
- `.\scripts\test-clean-install.ps1 -SetupPath <new setup> -PreviousSetupPath <previous setup>` tests installation, startup, update with settings and token preserved, and uninstallation in Windows Sandbox without .NET or network access. It requires the "Windows Sandbox" feature. Perform the remaining checks manually.
- The getting-started window appears on first start.
- The guide shows the companion version and four steps: install extension, copy token, save and check, open YouTube Music. The Chrome/Edge store link, Firefox instructions and separate developer section are accessible.
- The token and custom companion URL can be copied. “Later” closes without completing setup; “Done” can complete it manually. If copying, saving or opening a link fails, the message explains the next step in the selected language.
- The extension connects only after the saved token has been accepted on its background socket; merely opening a socket never gives a green badge.
- The Chromium extension (Chrome/Edge) and the Firefox extension (`about:debugging`) both connect.
- With the browser and Windows set to English, the extension popup, options and tray windows appear in English. With both set to German, they appear in German.
- Launch without Discord running. Before the first command, diagnostics should show no reply yet. Play music, check that the companion reports Discord as unavailable, then start Discord and check for automatic recovery.
- The diagnostics window shows the status of the server, extension and Discord.
- Check both diagnostics reports as described under [Settings and reports](#settings-and-reports).

## Guided setup acceptance

See [2026-10-12 setup QA](SETUP_QA_2026-10-12.md) for the tested implementation and results. Record automated tests, direct observations and user-assisted checks separately; leave unperformed checks open.

- Use a fresh local Edge extension or dedicated test profile with only one YTMPresence installation enabled. Confirm “Local/unpacked” and the loaded source directory; an unreleased build can carry the same manifest version as the published one.
- With no token, both popup and options direct the user to copy it. Leave the default URL unchanged, and verify that custom URL controls are under Advanced settings.
- Enter a wrong token and choose **Save and check**. Expect **Saved – token rejected**, a non-green badge and instructions to copy the current token. Then use the real token without pasting it into the QA report.
- With no received track, confirm the companion connection and the instruction to open/reload YouTube Music. Do not accept this as evidence of visible Discord presence.
- Edit the options without saving. The unsaved notice must explain that status describes the saved connection. Popup **Test connection** must still check saved settings.
- After saving the correct token, reload an existing YouTube Music tab and start a track. Compare the track in the popup and diagnostics with the visible Discord presence.
- Stop the companion: popup/options must leave the connected state and provide a next action. Restart it without reloading YouTube Music; the selected playing track must return automatically. Repeat with a paused track and verify the existing pause/idle-clear policy still applies.
- Check the extension version and installation type in the popup and options, and the companion version in the setup guide. An older companion without the optional version field must remain connected and show **Not reported**. A packaged install must be called **Package installation**, without inferring a store origin.
- Repeat the workflow in German and English. Navigate options using Tab/Shift+Tab and Enter, expand Advanced settings with the keyboard, and check visible focus. In the setup guide, check scrolling at reduced window height, button focus, Later and manual Done. Use a suitable test profile or environment; do not change the user's system language for this check.
- Record storage failure, unreachable companion, timeout, token switch during checking and late-socket responses in automated regressions. Keep browser/OS live behavior separate from mock results.

## Multiple tabs in one browser profile

Run these checks in Chrome, Edge and the packaged Firefox variant, recording versions and results. Automated fixtures alone cannot confirm compatibility with live YouTube Music or Discord.

In the [2026-10-12 Edge / Discord QA](LIVE_QA_2026-10-12.md), the corrected local extension passed the Edge retest for single-tab commands, source switching, pause clearing, autoplay timing, reload, navigation and closure. The report distinguishes the initial Web Store run from the retest and lists untested scenarios and browsers. It is not a complete release sign-off.

For unpacked-extension testing, confirm the loaded directory is the repository's `YTMPresence/extension`, reload the extension after source changes, and reload the test tabs so their page/content scripts also update. Keep only one YTMPresence extension active in the test profile. The manifest version alone cannot distinguish an unreleased checkout from the published extension.

- Open two YouTube Music tabs with distinct tracks. Play in A and keep B paused. The extension popup, diagnostics and Discord continue to show A when B reports state or gains focus.
- Use the controls in A to pause, resume and skip tracks. Check the configured pause behavior in Discord. B stays paused.
- Pause A and start B. The popup, diagnostics and Discord switch to B.
- Where the browser permits simultaneous playback, keep both tabs playing. The selection stays stable; pausing the selected tab selects the other playing tab.
- Let autoplay advance to a new track. YouTube Music can keep a cumulative timeline across tracks. Compare the elapsed time and duration in diagnostics and Discord with the current track in YouTube Music. Progress should restart for each track and follow a seek within that track.
- Close, reload, navigate away from and discard the selected tab in separate checks. Confirm another available tab takes over. A normal in-page YouTube Music track change still updates the selected source.
- Restart the extension background worker with both tabs paused. Resume one tab and check that the popup identifies its track.
- Close all YouTube Music tabs. The popup clears the track and Discord clears after the configured idle timeout. Changing the token must not replay the closed track.
- These checks cover one browser profile. Since 1.6.0 the companion also selects one source across browsers and profiles; the [2026-11-12 live QA](LIVE_QA_2026-11-12.md) records the Chrome and Edge check.

## Discord album art

Unit tests cover which URL the companion sends, not how Discord renders it. Check the visible activity in the Discord desktop app, ideally also from a second account.

- Play an album track and a music video. The activity's large image shows each track's cover without a play/pause icon on top; the album hover text remains. For the music video, the image shows the video thumbnail without black bars at the top and bottom. Note how Discord fits the 16:9 image into its square frame.
- Change tracks and confirm the cover follows within one update interval. Pause and resume; the cover stays and the state line shows the paused state.
- Turn off **Show album art in Discord** and save. The YTM Presence logo with its play/pause icon returns within one update interval; turning the option on restores the cover.
- During an advertisement with **Show as ad**, the logo appears instead of a cover.
- If Discord rejects the activity, diagnostics show Discord's reason. Record the cover URL's host and length, not the full URL, when reporting it.

## Discord status line

Check from a second account or another device, since Discord shows your own status differently.

- While a track plays, the member list shows "Listening to <song title>". Change tracks; the status follows.
- Turn off **Show the song title in Discord's status line** and save. With the next update the member list shows "Listening to YouTube Music" again.
- During an advertisement with **Show as ad**, the status shows "Listening to YouTube Music".
- The profile card and "Active Now" show "Listening to YouTube Music" in their header, not the application name "YTM Presence"; only the status line changes with the option. The companion sends the name in the activity's `name` field. Record which places still show "YTM Presence" and the Discord client version; an older client may ignore the field.
- Confirm that Discord accepts the activity: diagnostics show the last result as accepted, not rejected.

## Discord title link

- From a second account, open the activity on the profile card and click the song title. YouTube Music opens the playing track.
- Play a track from a playlist or a shared link with extra parameters; the title still opens that track, and diagnostics show the activity as accepted.
- During an advertisement with **Show as ad**, the title is not a link.

## After pushing a release tag

- The GitHub Actions release workflow passes.
- The workflow creates a draft. Sign the reviewed workflow artifact locally, verify the draft assets and publish as described in [update signing](UPDATE_SIGNING.md). Confirm the published release is neither a draft nor a prerelease.
- The release notes match the changelog entry.
- The assets are present in the release and downloadable.
