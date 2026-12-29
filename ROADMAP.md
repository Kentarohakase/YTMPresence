# YTMPresence Roadmap

Updated 2026-12-29. **1.7.0 is in testing.** The versions below describe the order of work. Dates depend on test results and maintainer availability.

| Version | Main work |
| --- | --- |
| [1.7.0](#170-support-and-compatibility) | Verify upgrades, signing, privacy and the Windows tray |
| [1.8.0](#180-pairing-and-quick-controls) | Pair a browser, choose a source, pause sharing and preview a status |
| [1.9.0](#190-discord-appearance-and-filters) | Customize Discord activity and filter tracks |
| [1.10.0](#1100-performance-and-recovery) | Measure resource use, diagnose failures and recover settings or updates |
| [1.11.0](#1110-obs-and-local-outputs) | Add an optional OBS overlay, file exports and a local API |
| [1.12.0](#1120-profiles-and-automation) | Add local profiles, schedules, streamer mode and OBS scene rules |
| [2.0.0](#200-architecture-and-platform-support) | Separate playback sources from outputs and evaluate more music services |
| [2.1.0](#210-playback-speed-and-live-streams) | Adjust time remaining to playback speed and omit the countdown on open-ended streams |
| [2.2.0](#220-sharing-delay) | Keep tracks private while you skip through them |
| [2.3.0](#230-sharing-preview) | Check what Discord, OBS, files and the local API would show before going live |
| [2.4.0](#240-keyboard-and-screen-reader-access) | Complete setup and manage sharing with the keyboard and a screen reader |
| [2.5.0](#250-optional-second-music-service) | Try a second music service if the 2.0.0 review supports it |
| [3.0.0](#300-runtime-upgrade) | Benchmark the companion before and after the move to C# 15 and .NET 11 |

[Optional funding](#optional-funding) and [Windows code signing](#windows-code-signing) can proceed independently of these milestones. [Earlier releases](#release-history) and [store follow-up](#store-follow-up) are recorded below.

## Principles

- Keep settings local and require no account. Share playback only with the user's permission. Never store listening history. Any future telemetry would require explicit consent.
- Keep the tray app small. Playback stays in the music service. A mini player, a full music player and a UI rewrite are out of scope.
- Optional integrations start only when enabled. Leave no background service running for disabled features.
- Ship one version at a time. Pair changes across components with an automated test and a live check in [release QA](docs/RELEASE_QA.md).
- A manual privacy choice takes precedence over timers, profiles, reconnects and automation.
- For 2.1.0 through 2.5.0, use sample tracks, a controllable clock and simulated outputs in automated tests. Check each release with a second Discord account. Include keyboard navigation and accessible labels in each UI change.

## 1.7.0 Support and compatibility

The Windows and extension changes for 1.7.0 are unreleased. The popup and setup features shipped in 1.6.1.

- [x] Show a notice in the popup and options when the connected companion is older than the version the extension was tested with, or reports no version, with a link to the GitHub releases. Published in 1.6.1.
- [x] Add **Copy diagnostics** to the extension popup: versions, installation type, browser, connection and track state, without the token or track titles. When the clipboard is unavailable, show the text for manual copying. Published in 1.6.1.
- [x] Open the setup guide on first install when no token is stored; updates leave existing installations alone. Published in 1.6.1.
- [x] Add a bug-report issue template asking for both versions, the browser, reproduction steps and an optional redacted diagnostics export.
- [x] Set the Firefox minimum to 142 and check the extracted manifest for desktop-only compatibility.
- [x] Remove the Windows mini player and its saved window settings (unreleased). Playback controls stay in YouTube Music. The WebSocket protocol is unchanged. On 2026-12-16, the maintainer [confirmed](docs/RELEASE_QA.md#upgrade-from-165) that Discord followed track changes and seeks with all companion windows closed. After a Discord restart, Rich Presence returned during playback or when the maintainer resumed a paused track.
- [x] Put **Show in Discord**, **Copy song link** and **Open YouTube Music** at the top of the tray actions. Keep the local connection when sharing is off and retry unconfirmed clears.
- [x] Distinguish an authenticated extension, current playback and Discord's last reply. Check the original report time when changing sources.
- [x] Save tray and window changes independently. Include all three ad choices in the tray and keep the token masked in settings and setup.
- [x] Limit copied and exported Windows reports to the same diagnostic fields. Keep details such as track titles and paths out of bug reports.
- [x] Adapt settings, diagnostics, setup, the update window and tray menu for smaller work areas and higher display scales.
- [x] Verify signed update manifests before downloading or installing an update. A build without a usable public key can still announce releases.
- [x] Limit access to settings, temporary files and recovery copies on Linux and macOS. Run the settings tests on both platforms.
- [x] Pin release tools, check the exact packaged extension and separate the installer build from draft creation.
- [x] Run the [Windows and installer checks](docs/RELEASE_QA.md#automated-coverage) in CI, including a clean install, upgrade from 1.6.5 and removal. Check both setup languages.
- [x] Review reconnects, update handling, settings and logs. Cover interrupted Discord connections, paused seeks and recovery after browser storage errors.
- [x] Review German and English messages, check translation placeholders and remove the unused window and obsolete translations.
- [x] Check GitHub Actions, NuGet test dependencies and the Firefox linter weekly with [Dependabot](.github/dependabot.yml). Review pull requests before merging.
- [x] Update the [changelog](CHANGELOG.md#170---unreleased), privacy notice, setup instructions and release checks. Record the [funding proposal](docs/FUNDING.md) separately.

### Release preparation

- [ ] Follow the [update signing guide](docs/UPDATE_SIGNING.md) to create the project key locally if needed. Commit only the verified public key and rebuild. Keep the private key and its backup outside the repository and CI.
- [ ] Test a signed upgrade with a disposable key in an isolated checkout. Check missing or changed signatures, download cancellation and the first upgrade from a version that lacks signature checks. Document how to verify that first installer independently.

### Live checks before release

- [ ] [Upgrade from 1.6.5](docs/RELEASE_QA.md#upgrade-from-165) with the installed extension. Verify the token, autostart and preferences. Check an older store extension with the new companion and the reverse, including cover fallback for extensions before 1.6.0.
- [ ] Run the [1.7.0 live checks](docs/RELEASE_QA.md#170-live-checks) on the candidate build. Record versions and results under `docs/` for Chrome, Edge and Firefox, including source changes, ad and pause handling, Discord recovery and album art.
- [ ] Check the tray and all four windows in German and English using the keyboard and mouse at each display scale. Repeat the [earlier onboarding keyboard check](docs/SETUP_QA_2026-10-12.md) with the new layout. Record physical monitor changes separately from simulated layouts.
- [ ] Use the candidate for three to seven days during normal listening, gaming and streaming. Include sleep, wake, a network change and browser restarts. Record any failures, retest fixes and review the results before deciding on publication.

## 1.8.0 Pairing and quick controls

- [ ] Pair the extension without copying a token. Confirm a short-lived, single-use code in the companion, allow cancellation and revocation, and keep manual setup for older extensions.
- [ ] Let users prefer a browser or lock sharing to a single source. Show which source is active. When a locked source closes, clear the activity until the user switches or the source returns.
- [ ] Add a temporary private mode for 15, 30 or 60 minutes, or until the next app start. Show the remaining time and let users end it early. When the timer ends, resume only if **Show in Discord** is still enabled and no other rule blocks sharing.
- [ ] Add configurable global hotkeys for private mode and copying the song link. Report shortcut conflicts and let users disable individual bindings.
- [ ] Preview the current Discord activity locally, including paused and hidden states. Keep the preview separate from Discord's last confirmed reply.

**Check** that an expired pairing code fails, a second browser cannot take over a locked source and a private session stays private across reconnects.

## 1.9.0 Discord appearance and filters

- [ ] Offer editable status templates and presets for title, artist, album and playback state. Preview edits before saving and handle missing or long fields.
- [ ] Hide selected songs and artists. Apply filters before sending activity, cover art or links. Clear a previous activity when playback moves to a hidden track.
- [ ] Allow optional Discord buttons for the current song or artist where supported. Omit a button when its destination is unavailable.

**Check** the preview and the actual Discord display with a second account. Test filtered tracks, ads, pauses, missing album names, long titles and links.

## 1.10.0 Performance and recovery

- [ ] Recover after sleep, network changes, browser restarts and Discord interruptions. Reuse the current reconnect logic and discard stale playback reports.
- [ ] Reduce polling while idle. Compare startup time, CPU, memory, handles and reconnects against the previous build under the same workload. Run 24-hour and 72-hour tests including idle periods.
- [ ] Extend diagnostics with suggested fixes for common errors and explicit companion/extension compatibility checks. Distinguish an older working version from an incompatible protocol.
- [ ] Keep crash reports local and limited in number. Exclude credentials, paths and playback details. Let users inspect each report and decide whether to share or delete it.
- [ ] Back up the last working configuration automatically. Validate before restoring, preserve the current privacy choice and avoid restoring revoked tokens.
- [ ] Recover from failed upgrades using a verified previous build and compatible settings. Require confirmation for a rollback and keep the current signature checks in force.
- [ ] Offer separate stable and experimental update channels. Default to stable, require opt-in for previews and explain how to return to stable.
- [ ] Work toward reproducible builds. Compare two clean builds of the same commit before signing, explain any differences and generate a software bill of materials (SBOM) for each build.

**Check** that recovery leaves a working installation after an interrupted upgrade. Record resource usage for both test durations, account for any regression and document which build outputs reproduce byte for byte.

## 1.11.0 OBS and local outputs

- [ ] Provide an optional OBS browser source with a configurable **Now Playing** overlay for cover art, title, artist and progress.
- [ ] Offer automatic accent colors from available cover art with a readable fallback when artwork is missing or disabled.
- [ ] Export the current track to TXT and JSON for other tools. Replace files atomically, clear stale content and keep no track history.
- [ ] Expose an opt-in, read-only local playback API for Stream Deck and other integrations. Restrict it to loopback and give each integration revocable access separate from browser pairing.

**Check** an OBS recording through track changes, pauses, ads, privacy changes and a browser disconnect. Hidden tracks must disappear from the overlay, exports and API. With integrations disabled, verify that no extra listener, file writer or OBS connection runs.

## 1.12.0 Profiles and automation

- [ ] Add local profiles for everyday use, gaming and streaming. Support settings import and export with a preview of changes. Exclude tokens, signing keys and pairing data.
- [ ] Schedule visibility by weekday and local time. Handle overnight schedules, daylight saving changes and waking up during a private interval.
- [ ] Add streamer mode with separate choices for Discord and stream output. Keep filters and private listening in force across profiles.
- [ ] Detect OBS scene changes when enabled. Let users map scenes to profiles and visibility rules, see the active rule and return to manual control.

**Check** that switching scenes, losing OBS or importing a profile cannot undo a manual privacy choice. Repeat with schedules that overlap midnight.

## 2.0.0 Architecture and platform support

- [ ] Separate music service adapters, playback selection, privacy rules and outputs. Preserve the existing YouTube Music behavior with contract tests and migrate existing settings without losing user choices.
- [ ] Evaluate additional music services individually. Document demand, available interfaces, service terms, required permissions and maintenance cost before choosing a first adapter.
- [ ] Build and test a native Windows ARM64 package on appropriate hardware. Verify setup, browser pairing, Discord integration and architecture-specific updates.
- [ ] Add a portable mode to the existing ZIP distribution. Keep its configuration separate from installed copies, avoid startup or registry changes by default and handle read-only folders.

**Check** upgrades from 1.x, coexistence of portable and installed copies and the full YouTube Music flow with all optional adapters disabled.

## 2.1.0 Playback speed and live streams

- [ ] Let the extension report the playback rate and send changes as they happen. Assume normal speed when an older extension omits the rate.
- [ ] Divide the remaining media time by the playback rate to calculate when a podcast or video will end. Update the estimate after a seek, pause, resume or speed change.
- [ ] Omit the countdown for open-ended live streams. A missing duration alone cannot identify a live stream. Hide the progress bar if Discord cannot show it accurately.

**Check** a 60-minute episode at the 15-minute mark. At 0.75×, 1×, 1.5× and 2×, expect 60, 45, 30 and 22.5 minutes left, respectively. Allow one second of rounding in the calculated end time. Change speed during playback and check the result in Discord.

## 2.2.0 Sharing delay

- [ ] Keep immediate sharing as the default. Offer a delay of 5, 10 or 30 seconds. Count only time spent playing the selected source. Pausing stops the clock and seeking cannot skip the wait.
- [ ] With a delay enabled, restart the timer and clear the previous output as soon as the track or source changes. Retry unconfirmed clears. Withhold the new title, artist, artwork and link from every output until the delay expires.
- [ ] Discard pending tracks when an ad starts or private mode takes effect. Apply the same rules after reconnecting. Keep the delay separate from Discord's update interval.

**Check** a 10-second delay by playing 20 tracks for two seconds each. All outputs should stay empty. Play the next track for six seconds, pause for a minute and play four more seconds. Only then may the next permitted update share it. Repeat with a Discord restart and two sources playing tracks with identical titles.

## 2.3.0 Sharing preview

- [ ] Extend the [Discord preview](#180-pairing-and-quick-controls) with a local test using a sample track and a chosen [profile](#1120-profiles-and-automation). Show which fields Discord, OBS, file exports and the local API would receive and which rule decided each result.
- [ ] Run the same rules as live playback without switching profiles, changing playback or starting any disabled output.
- [ ] Test a streaming scene that sends only the title to OBS and leaves Discord, files and the API empty. A blocked artist must stay hidden everywhere.

**Check** each preview against its simulated output. Opening the preview must make no network requests, write no exports and leave Discord unchanged. When rules overlap, show why manual private mode takes precedence.

## 2.4.0 Keyboard and screen reader access

- [ ] Use the keyboard to pair a browser, choose a source, stop sharing, copy diagnostics and close settings. Keep focus visible and return it to the control that opened each dialog.
- [ ] Check the tray, companion dialogs, extension popup and options with Windows Narrator and contrast themes. Give status indicators text labels and keep masked tokens out of screen reader announcements.

**Check** all five tasks without a mouse in German and English at 100% and 200% scaling. Look for unreachable controls, trapped focus and clipped confirmation buttons. Record physical display tests separately from simulated layouts.

## 2.5.0 Optional second music service

- [ ] Use the [2.0.0 review](#200-architecture-and-platform-support) to choose one service with demonstrated demand, permitted access, reliable metadata and manageable upkeep. If none qualifies, proceed to 3.0.0 without adding a service.
- [ ] Leave the service off by default. Request access only when the user enables it. Declining or revoking access must leave YouTube Music working.
- [ ] Keep the current source while both services play. A manual source lock takes priority. If the locked source disappears, keep outputs empty until it returns or the user changes the selection.
- [ ] Discard late artwork, links and commands from the previous source. Keep YouTube Music connected if the other service fails.

**Check** 30 switches between services with matching titles, delayed artwork, pauses and browser restarts. Confirm the artwork and link belong to the selected source and only that source receives commands. Revoke access and verify that no further data arrives from the second service.

## 3.0.0 Runtime upgrade

- [ ] Move the companion and tests to C# 15 and .NET 11. Update the SDK in CI and the release workflow, then verify the runtime bundled with the installer and ZIP.
- [ ] Repeat the [1.10.0 measurements](#1100-performance-and-recovery) on the same PC before and after the migration. Compare startup time, idle and playback CPU use, memory use and package sizes. Measure further optimizations separately.
- [ ] Use C# 15 union types where they simplify Discord connection states or update results. Test reconnects, cancellations and failures.

**Check** a clean install without a separate .NET runtime and an upgrade from 2.x. Verify that settings, browser pairing and privacy choices survive the upgrade.

[Microsoft support for .NET 10 and .NET 11](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) ends on November 14, 2028. If the 3.0.0 schedule extends beyond that date, review the target runtime before support ends.

## Windows code signing

YTMPresence checks the [signature on the checksum manifest](docs/UPDATE_SIGNING.md) before installing updates. Authenticode identifies the publisher of Windows executables. Keep both checks independent. A paid certificate is optional for 1.7.0.

- [ ] Before ordering [Certum Open Source](https://shop.certum.eu/open-source-code-signing-on-simplysign.html), the preferred option, check renewal costs, the publisher name, [eligibility](https://support.certum.eu/en/code-signing-required-documents/) and the terms for voluntary contributions.
- [ ] If Certum does not fit the project, review the [SignPath Foundation terms](https://signpath.org/terms), build process, approval roles and public signing policy.
- [ ] Sign and timestamp the app before packaging, then sign and timestamp the finished installer. Verify both on a clean Windows system. Generate checksums only after the files are final and sign the reviewed manifest separately.
- [ ] Test installation and upgrade, record the displayed publisher and document renewal and key replacement. Record SmartScreen prompts separately from signature verification.

## Optional funding

The [GitHub Sponsors proposal](docs/FUNDING.md) covers one-time contributions for Windows signing and testing. Funding is inactive. Check the signing terms and obtain separate approval before adding any links. YTMPresence stays free under the [MIT license](LICENSE).

## Later, only with demand

| Opportunity | Start when |
| --- | --- |
| Signed Firefox add-on on addons.mozilla.org | Firefox users need a persistent installation and a maintainer can handle store review. |
| Sharper images for music videos | Test larger 16:9 thumbnails in the browser if the 320×180 images look too soft. Fall back when a larger image is unavailable. |
| Microsoft Edge Add-ons listing | Edge users need a separate listing and a maintainer can handle another store submission per release. |
| Smaller Windows downloads | If package size becomes an issue, measure the savings from replacing the ASP.NET Core WebSocket server with `HttpListener`. Check compatibility before removing `Microsoft.AspNetCore.App`. |
| Other operating systems | There is demand, test hardware and a plan for the desktop features that depend on Windows. |

## Keeping this roadmap current

After each release, move completed work to the changelog, update the QA record and review the remaining items. Track GitHub releases and store publication separately.

## Store follow-up

Check whether store users received the 1.6.0 extension and whether the store pages describe the current data flow.

- [x] Upload the 1.6.0 extension to the Chrome Web Store. Submitted for review on 2026-11-15, as reported by the maintainer.
- [ ] Check that the dashboard's data-flow text and privacy declarations match the English and German wording in [CHROME_WEB_STORE.md](docs/CHROME_WEB_STORE.md), which now names the cover URL passed to Discord. Not recorded with the submission.
- [ ] Confirm approval and publication of 1.6.0 and update the [release status table](docs/STORE_SUBMISSION_CHECKLIST.md#release-status).
- [ ] Confirm that the English store listing is visible to store users; this has been open since the 1.5.0 submission.
- [ ] Optionally replace the Discord screenshot on the store page with one that shows album art.
- [ ] Record browser, Discord, companion build and Windows versions at the next live check, as the [2026-11-12 live QA](docs/LIVE_QA_2026-11-12.md) asks.

Record the outcome in the [release status table](docs/STORE_SUBMISSION_CHECKLIST.md#release-status) and compare the listing with the [privacy notice](docs/EXTENSION_PRIVACY.md).

## Release history

<details>
<summary>Releases and project reviews through 1.6.5</summary>

This roadmap replaces the draft of 2026-10-12. The review on 2026-11-15 used 1.6.0 (`main` at `814028c`). The review on 2026-11-02 started from 1.4.0.

**Published on GitHub:** [1.5.0](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.5.0) and [1.5.1](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.5.1), both on 2026-11-02, and [1.6.0](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.0), [1.6.1](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.1), [1.6.2](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.2), [1.6.3](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.3) and [1.6.4](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.4), all on 2026-11-15, and [1.6.5](https://github.com/Kentarohakase/YTMPresence/releases/tag/v1.6.5) on 2026-11-16. The maintainer confirmed on 2026-11-12 that 1.5.0 is live in the Chrome Web Store. Version 1.5.1 changes only the companion; the maintainer reported submitting the 1.6.0 extension for store review on 2026-11-15. The 1.6.1 to 1.6.5 extensions have not been uploaded to the store. See the [store checklist](docs/STORE_SUBMISSION_CHECKLIST.md#release-status) for the evidence and its limits.

**Released in 1.4.0:** tray companion with mini player, diagnostics and verified updates; Chrome/Edge extension in the store; Firefox package for temporary loading; German and English interfaces and Discord text.

**Published on GitHub in 1.5.0:** the tab-selection branch, merged into `main` with [pull request #1](https://github.com/Kentarohakase/YTMPresence/pull/1).

- Within one browser profile, one YouTube Music tab supplies the presence and receives player commands. Selection follows defined rules on pause, close, reload, navigation, discard and background-worker restart.
- Autoplay progress is relative to the current track; the mini player and Discord no longer include the previous track's elapsed time.
- The green badge requires an accepted token on the current socket. Popup and options use the same status messages and next steps.
- Four-step setup guide with a store link, *Save and check*, and version and installation-type information. The remaining German-only onboarding strings are localized.
- The extension suite (92 tests, Node's built-in runner) runs alongside 208 Core tests in CI and the release workflow.
- Live checks in Edge passed; see the [live QA](docs/LIVE_QA_2026-10-12.md) and [setup QA](docs/SETUP_QA_2026-10-12.md) records.

**Published on GitHub in 1.6.0:** one source across browsers and profiles, with player commands sent only to that source; Discord's answer to each update, the selected source and the extension version in diagnostics; clear messages for an occupied port and a closed Discord; the track's cover as the Discord image. Discord reply matching and the READY fix shipped early in 1.5.1. Multi-browser and recovery checks passed on 2026-11-12 (see the [live QA](docs/LIVE_QA_2026-11-12.md)), album covers and music videos on 2026-11-14; the maintainer reported both results. Details are in the [changelog](CHANGELOG.md#160---2026-11-15).

**Published on GitHub in 1.6.1 on 2026-11-15:** the three finished extension items from the 1.7.0 plan above (companion version notice, **Copy diagnostics**, welcome page on first install), the shorter Discord status line and the cover host check in the mini player; see the [changelog](CHANGELOG.md#161---2026-11-15). The live checks from [release QA](docs/RELEASE_QA.md) are not recorded for this release.

**Published on GitHub in 1.6.2 on 2026-11-15:** the song title in Discord's status line and the new logo for companion, extension and installer; see the [changelog](CHANGELOG.md#162---2026-11-15). On 2026-11-15 the maintainer reported that the member list shows the song title. The new tray and setup icons have not been checked live.

**Published on GitHub in 1.6.3 on 2026-11-15:** a corrected tooltip for the status line option; see the [changelog](CHANGELOG.md#163---2026-11-15). On the same day the Discord application was renamed to "YTM Presence" and its icon and the `ytm_large`, `play` and `pause` images were replaced in the Developer Portal; that applies to all versions. The 1.6.3 extension is identical to 1.6.2 apart from its version number.

**Published on GitHub in 1.6.4 on 2026-11-15:** the song title in Discord links to the track; the tray menu stays open during the update check, and the update notification opens the update window; the presence returns after a Discord restart during a pause, and seeks reach Discord's progress bar right away; German texts address the user as "du". See the [changelog](CHANGELOG.md#164---2026-11-15). On 2026-11-15 the maintainer reported that a local test build of the update menu, the update notification and the title link worked. The reconnect and seek fixes have no recorded live check for the 1.6.4 release.

**Published on GitHub in 1.6.5 on 2026-11-16:** Discord shows "Listening to YouTube Music" instead of "Listening to YTM Presence"; the companion sends the name in the activity's `name` field because the verified Discord application can no longer be renamed freely. See the [changelog](CHANGELOG.md#165---2026-11-16). On 2026-11-15 the maintainer reported that a local test build showed "Listening to YouTube Music" in Discord. A second account and older Discord clients were not checked. The 1.6.5 extension is identical to 1.6.4 apart from its version number.

**Problems identified on 2026-11-02 and their release status:**

| # | Problem | User impact | Priority |
| --- | --- | --- | --- |
| 1 | The 1.4.0 setup (2.2 MB) is framework-dependent and checks no prerequisites. It needs the .NET 10 Desktop Runtime **and** the ASP.NET Core Runtime (`Microsoft.AspNetCore.App` in [Core](YTMPresence.Core/YTMPresence.Core.csproj)). The README names both since pull request #1. **Published in 1.5.0: self-contained setup and ZIP, with a clean install test passed without .NET.** | Users installing 1.4.0 still need both runtimes; 1.5.0 and later include them. | P0 |
| 2 | The finished work above is published on GitHub in 1.5.0. **The maintainer confirmed on 2026-11-12 that 1.5.0 is live in the Chrome Web Store.** | GitHub and store users can get the fixes. | P0 |
| 3 | In 1.5.1, `CompanionServer.SendPlayerCommandAsync` sends every command to all authenticated connections. **Fixed and published in 1.6.0.** | With two browsers or profiles on 1.5.1, one mini-player click controls both. | P1 |
| 4 | In 1.5.0, Discord `ERROR` replies were only logged ([DiscordIpcClient](YTMPresence.Core/DiscordIpcClient.cs)). Replies were not matched to the request nonce, and success was assumed once the frame was written. **Published in 1.5.1:** reply matching and waiting for READY before sending, which fixes the lost first presence after each connection. | Older companions can report success while Discord shows nothing. | P1 |
| 5 | During 1.5.0 preparation, the release workflow ran both test suites but omitted the extension archive check and `web-ext lint`, which ran only in CI. Both workflows pinned Node 20, which reached end of life in April 2026. **Fixed and published in 1.5.0.** | Earlier release workflows could publish an archive that CI would have rejected. | P2 |
| 6 | Firefox Desktop supports `data_collection_permissions` from version 140. The linter also checks Android, where the key requires version 142. The 1.7.0 package sets the shared minimum to 142 and keeps the desktop target. | Firefox still requires a temporary installation. | P2 |
| 7 | The store listing was originally submitted only in German, although the extension defaults to English. **The 2026-11-02 record says an English listing was added to the 1.5.0 submission.** See [CHROME_WEB_STORE.md](docs/CHROME_WEB_STORE.md); current publication of that submission is unverified. | Confirm that the submitted English listing is available to store users. | P2 |

### Completed preparation

- [x] Push the tab-selection branch to GitHub and open [pull request #1](https://github.com/Kentarohakase/YTMPresence/pull/1) into `main`.
- [x] List both runtimes and their download link in the README's installation section until the self-contained 1.5.0 setup is released.
- [x] Merge pull request #1 once CI passes.

### 1.5.0 installation and packaging

Goal: release the completed branch work to store and GitHub users, and let new users start the app without installing runtimes separately.

- [x] Complete the remaining setup QA checks: German extension with English companion, a fresh browser profile, and one Chrome smoke run covering tab selection and setup. Passed on 2026-11-12 as reported by the maintainer; see the [live QA](docs/LIVE_QA_2026-11-12.md).
- [x] Build the release setup self-contained (`package-release.ps1 -SelfContained` in the release workflow and CI). Measured on 2026-11-02: setup 61.8 MB instead of 2.2 MB, ZIP 88.7 MB, about 200 MB installed; well within the updater's 300 MB limit and 30-minute download timeout.
- [x] Test on a clean Windows VM without .NET: fresh install, update from 1.4.0 keeping settings and token, uninstall. Passed in Windows Sandbox with `scripts/test-clean-install.ps1`; see the [clean install QA](docs/CLEAN_INSTALL_QA_2026-11-02.md).
- [x] Translate the remaining German messages found in the sandbox log: update-check errors in `UpdateChecker.cs` and the logger's first line. Download, checksum and setup-start messages are also now English, and tray errors no longer repeat the update prefix.
- [x] Translate the exception messages in `DiscordIpcClient.cs` (`Discord IPC nicht erreichbar`, `Discord IPC nicht verbunden`). The hard-coded German status texts in the settings, diagnostics and mini-player windows go through `UiText` now as well.
- [x] Add the archive check and `web-ext lint` to the release workflow; move both workflows to a supported Node LTS.
- [x] Raise the Firefox `strict_min_version` to 140, which removes the desktop lint warning, and state the supported browser minimums in the README (Chrome/Edge 116+ for the WebSocket keepalive, Firefox 140+).
- [x] Bump to 1.5.0 and finish the changelog.
- [x] Tag `v1.5.0`; the release workflow published the GitHub release on 2026-11-02. All four artifacts match `SHA256SUMS.txt`; the setup has 61.7 MB.
- [x] Upload the extension to the Chrome Web Store and add the English listing. Submitted on 2026-11-02; GitHub and store status are recorded separately in the [store checklist](docs/STORE_SUBMISSION_CHECKLIST.md).
- [x] Verify store approval and publication of 1.5.0; update the status table. The maintainer confirmed publication on 2026-11-12. The English listing is not yet confirmed separately.

**Done when:** 1.5.0 is live on GitHub and in the store; a clean VM reaches onboarding with the setup alone; updating from 1.4.0 keeps settings and token; `main` contains the branch work.

</details>
