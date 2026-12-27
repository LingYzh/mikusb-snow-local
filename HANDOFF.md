# Local workspace handoff

Updated 2026-12-28 (UTC+8) · Launcher 2.4.1 · Lua SDK 0.4.1 · CG gallery 1.1.1

## Current result

The local client can start and log in again. The project is being reshaped so a clone plus an already-installed normal client can recreate the local two-process setup without committing the client, downloaded resources, runtime database, packet captures, PAK experiments or tools.

The authoritative source tree is `MikuSB\`. `Server\` and `data\` are local runtime directories and are intentionally ignored.

## Reproducible deployment

Use `Setup-LocalWorkspace.ps1 -ClientRoot <normal-client-root>` from the repository root. It publishes:

- `Server\MikuSB.exe` — local server;
- `Server\SnowLauncher.exe` — injected client launcher;
- `Server\Patch\MikuSB-Patch.dll` — tracked patch payload;
- `SnowbreakLocalLauncher.exe` — GUI launcher.

It creates an ignored `Server\Config\Config.json` and inserts only the supplied client path. At first start, the server retrieves its publicly hosted resource archive when needed.

The GUI is published first under the ignored `Server\LocalLauncher` directory and then copied to the repository root. Publishing it directly to the root causes a .NET/MSBuild entry-point failure in this workspace layout.

The WPF launcher uses a per-installation, same-user status pipe. The host binds the four port preferences (24130, 31443, 21500, 18888) before publishing them, and the client receives their actual values in its own process environment. Do not run the legacy `Configure-LocalLoginRouting.ps1` as part of normal startup. Existing OS routing is left untouched. The GUI, server, loader, companion client launcher and local endpoint adapter must be updated together.

## Verified/local behavior

The Windows client uses the explicit per-session engine proxy when `Loader.UseLocalLoginProxy` and `Proxy.Enabled` are enabled. The existing `Loader.SetAllProxy` setting controls the child environment independently. The engine can otherwise ignore environment proxy settings. The local proxy maps the SDK's fixed loopback login aliases to the running HTTPS port. The launcher checks this local path without submitting login data. The user confirmed an in-game login with this loopback configuration before the integrated console change.

- The launcher runs `MikuSB.exe --launcher` without a shell or a redirected console. The direct batch entries remain interactive. The status pipe stays read-only. The separate current-user control pipe validates both executable paths and the live session ID. It supports local structured requests and dispatches commands through the registered command handlers. It does not interpret shell commands.
- Ctrl+K opens the visual command forms. The selectors use the active player list and local template and language files. Keep the launcher at the workspace root and the server under `Server` so each peer can verify the other's path. Ship the GUI together with `MikuSB.dll`, `MikuCommon.dll` and `MikuGameServer.dll`.
- Test the paired client dispatch independently from in-game login. The isolated automated tests use a test game adapter and never launch the production game.
- Launcher search accepts qualified player and owned-character identifiers, space-separated terms, complete four-part templates and six labelled local aliases from the profile catalog.
- Offline handlers cover chapter, trial, daily, house, progression, inventory, collection and selected solo event requests. Network-only matches, server-hosted battles, external entitlements and unavailable client menus remain outside the tested offline flows.
- Keep the runtime manifests and SQLite native libraries paired with their managed assemblies. Both test and production installs use the same local overlay but keep their saves, configuration and logs separate.
- Game exit and GUI exit intentionally do **not** stop the server. Only an explicitly confirmed save-and-stop request can shut it down from the GUI. The host rejects shutdown while clients are connected or a save fails.

## Release checks

- **Session ownership.** Start the service as administrator, close the GUI and reopen it normally from the same installation and Windows account. The [read-only view](MikuSB/Common/Configuration/LocalEndpoint.Status.cs) exposes the service phase, elevation flag and four bound ports. The operator verified the read-only indication and unchanged ports. One server start and a clean shutdown were recorded. Management requires reopening at the service's privilege level.
- **Gallery audio.** In the isolated game session, four cutscenes finished and one was interrupted. Five pauses paired with five `restore main` events. The operator confirmed the original lobby track by ear. The [player](MikuSB/ModSDK/native/movie_player.inc.lua) keeps one pause across clip and version changes. The native replay tests also cover custom music, interactive skins, interruptions and leaving the lobby.
- **Build and regression.** A clean checkout passed 712 server tests, the published launcher's `--check-ui` check and the [35 WPF preview states](MikuSB/MikuSB.LocalLauncher.Preview/docs/index.html). Of 153 SDK tests, 149 ran without local game data. All 153 passed with the local tables and picture index. All 99 generated scripts matched the tested overlay byte for byte.
- **Separate open issue.** Following playback, two shop callbacks reached `uw_shop_monthcard.lua:112` with a missing `ListItem`. Recheck the monthly card page on first open and after goods refresh. No playback callback appeared in either stack.

## Client overlay

Build the [local overlay](MikuSB/ClientPatch/README.md) separately with matching client inputs. Back up the previous custom package before replacing it. Keep the official packages intact. The [center](MikuSB/ModSDK/docs/Center.md) provides access to 24 activity periods and the native current, permanent and historical recruitment pages. The [gallery](MikuSB/ModSDK/docs/Movies.md) uses installed media. Of 192 pool slots, 190 have a matching clip. The other two retain their original display.

## PowerShell/launcher constraints

- Keep `.cmd`, `.bat` and PowerShell filenames ASCII when Windows PowerShell 5.1 is involved; use BOM if such source needs Chinese text.
- Invoke PowerShell from batch via its absolute `System32\WindowsPowerShell\v1.0\powershell.exe` path and `-EP Bypass`.
- Do not assign automatic PowerShell variables such as `$Host` or `$PID`.
- Do not use transient process names, PIDs or WMI alone to decide when to shut down the server.
- Parenthesize PowerShell pipeline results before combining them with `-join`.
- `New-Item` uses `-Path`, not `-LiteralPath`.

The older `MikuSB\HANDOFF.md` remains a historical handoff from before this root-level migration; this file is the current one.
