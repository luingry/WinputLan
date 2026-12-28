# SwissTechKnife module (`winput-lan`)

`src/WinputLan.Module` packages Winput LAN as a [SwissTechKnife](https://github.com/luingry/SwissTechKnife) module: `IBackgroundModule`, `activation: startup`, `loadMode: memory`. The module is a thin supervisor in the host process; the app itself runs in its own process in **hosted mode**, so input hooks, `SendInput`, sockets and WebView2 never touch the host's UI thread and an app crash never takes the host down.

```powershell
powershell -File scripts/pack-module.ps1   # artifacts\winput-lan-<VERSION>.zip + sha256/size
```

Package layout (module version = `VERSION`):

```text
module.json, WinputLan.Module.dll       loaded by the host (depends only on SwissTechKnife.Sdk, never packaged)
app/WinputLan.Hosted.exe (+ .config)    the regular WinputLan.exe, renamed so it is never mistaken for the standalone app
app/WinputLan.Launcher.exe              native: what the elevated task runs
app/WinputLan.AdminSetup.exe            native: what the user confirms in the UAC prompt; carries the SHA-256 list
                                        of every other file in app/ (scripts/build-launcher.ps1 -Package)
app/WinputLan.Core.dll, Microsoft.Web.WebView2.*.dll, app/runtimes/win-*/native/WebView2Loader.dll
```

`loadMode` stays `memory`: the module assembly references nothing but the SDK, and WebView2 (with its native loader) is loaded only by the child process from `app/`, so the host never needs `Assembly.Location` or side-by-side native DLLs for this module. Memory mode also keeps the package folder unlocked, so uninstall/update apply at once.

`src/WinputLan.Module/lib/SwissTechKnife.Sdk.dll` is a compile-only reference copied from a SwissTechKnife build. STK's `scripts/pack-modules.ps1` picks up `artifacts/winput-lan-<version>.zip` for local feed testing. Every repack changes the hash (zip timestamps), so publish exactly the zip whose hash is in the catalog.

## Hosted mode

`WinputLan.Hosted.exe --hosted --data "<module data folder>" --parent <host pid> [--show]`

- Data (config, pairings, device identity `identity.pfx.dpapi`, WebView2 report profile) lives in the module data folder. The first hosted run copies `config.json` and the identity from `%LOCALAPPDATA%\WinputLan` once (marker `.migrated`), so paired PCs keep recognizing this one. The standalone files are never modified.
- No tray icon, no update check/install, no Run-key or logon-task registration, no "continue in background" option: closing the window only hides it; the module page's **Abrir Winput LAN** brings it back.
- Exits (normal cleanup) when the module sets `Local\WinputLan.Hosted.Exit` or the host process ends.
- Same single-instance mutex as the standalone app (`Local\WinputLan.<sid>.Instance`): standalone and hosted never run together. A hosted start that loses the mutex exits with code 3; the module shows **Aberto fora do SwissTechKnife** and takes over when the standalone app exits. Before starting anything, the module checks whether an app already runs (its activation event exists); if it is its own app, found by the published pid and file path, the module watches it instead of starting another.
- Writes its pid to `hosted.pid` in its settings folder (the module needs it when the task scheduler started the process).
- Started through the elevated task, it gets `--admin-state` instead of `--data`: the settings folder is then `%ProgramFiles%\Winput LAN (SwissTechKnife)\data\<user sid>\` (see *Elevation*).

Exit codes the module understands: `3` another instance runs, `4` restart requested (administrator control changed), anything else unexpected (such as `6`, settings that could not be read) is a crash (restarted after 0/1/2 s, at most 3 times a minute, then **Parado** until the user opens it).

Standalone behavior is unchanged when `--hosted` is absent.

## Elevation

The STK host runs non-elevated and must never show a UAC prompt on startup. The standalone app has two elevated pieces: the installer's firewall rule (program-scoped to `Program Files\Winput LAN\WinputLan.exe`) and the opt-in **Permitir controlar apps de administrador**, which relaunches through UAC and uses a highest-privileges logon task for auto-start. Neither fits the module: the package folder is per-user, writable and changes with every version (`Modules\winput-lan\<version>\`).

Decision:

| Piece | Hosted design |
|---|---|
| Normal run | The module runs a **stable copy** of the package in `<data>\runtime\` (refreshed silently when the package changes). Non-elevated, so a user-writable location is fine. |
| Firewall | Rule `Winput LAN (SwissTechKnife, LAN TCP)`: the configured TCP port, remote addresses on the local subnet only, every network profile (a Private-only rule does nothing on a network Windows marks Public), scoped to `<data>\runtime\WinputLan.Hosted.exe` and to the admin-only copy. Because the runtime path is stable, it is created once, not per update. The module checks for it read-only (`netsh ... show rule`) after each start; when it is missing the page shows **Permitir conexões de rede**, which runs the administrator setup with `network` (one UAC prompt, on that click). The setup also deletes the earlier `Winput LAN (SwissTechKnife, Private TCP)` rule and every other inbound rule for those two programs, including the allow-all or block rules Windows adds from its firewall alert; after an update from that rule the page asks for this click once. Until the rule exists, Windows may show its own firewall alert the first time the app listens. |
| Admin control on | The app's checkbox, in hosted mode, starts `WinputLan.AdminSetup.exe enable "<data>"` with UAC (that click is the only prompt). The package folder is user-writable, so the setup trusts nothing in it: it copies the files on its built-in list into a new folder under `%ProgramFiles%\Winput LAN (SwissTechKnife)\` (only administrators and SYSTEM can change it), hashing the bytes as it writes them, moves the folder to `app\` when every hash matches, and runs `app\WinputLan.Hosted.exe --hosted-admin enable` from there. That step seeds the elevated settings, registers the trigger-less task `Winput LAN (SwissTechKnife)` through the Task Scheduler COM API (`InteractiveToken`, `HighestAvailable`, no time limit, normal priority, parallel instances) and creates the firewall rules. Then the app exits with code 4. `--hosted-admin` works only as the first argument and only from that folder. |
| What the task runs | `app\WinputLan.Launcher.exe --task $(Arg0) $(Arg1)`. Any program of the user may run the task and choose the two values, so the launcher accepts a numeric pid and `--show`/`--hidden` and nothing else. It checks that its folder and everything in it can be changed by administrators only, builds the environment from Windows itself (nothing from the user's variables), and starts the app next to it with fixed arguments. It waits for the app, so the task counts as running. |
| Elevated settings | Config, trusted PCs, identity, WebView2 profile and temporary files of the elevated app live in `data\<user sid>\`, which users can read but not change. They are seeded from the module data folder in the confirmed setup (parsed and validated, not copied); what the elevated app saves later stays there. When the app runs non-elevated again, it takes over the elevated settings if they are newer, so pairings are not lost. |
| Startup with admin control | The module sees the task (Task Scheduler COM, read-only), that it runs the launcher, and an up-to-date Program Files copy, and runs the task with `RunEx`: `$(Arg0)` = host pid, `$(Arg1)` = `--show`/`--hidden`. Running a task the user registered needs no elevation, so there is no UAC prompt. The app then publishes its pid in `data\<user sid>\hosted.pid`. |
| Stopping an elevated copy | A normal process cannot terminate or fully open an elevated one. The module creates and keeps the exit event (an event created by the elevated process would not be signalable), waits on the process with `SYNCHRONIZE | PROCESS_QUERY_LIMITED_INFORMATION` only, and the app also exits when the host process ends. The app creates the same event with a user/medium-integrity DACL when it gets there first. |
| After a module update | The Program Files copy is older than the package, so the module runs the new version non-elevated and the page shows **Confirmar permissão de administrador** (one UAC prompt on that click refreshes the copy, then the module restarts the app elevated). It never runs a stale elevated copy. The same happens with a task of 0.7.1 or older, which ran the app directly: it is never started, and the confirmation replaces it. |
| Admin control off | The elevated app deletes the task and its firewall rule itself (no prompt) and exits with code 4; the module restarts it non-elevated. The Program Files copy stays, inert without the task. |

The standalone app follows the same rules with its own folders: the UAC prompt and the logon task start `WinputLan.Launcher.exe` next to `WinputLan.exe`, and its elevated settings are in `%ProgramFiles%\Winput LAN Data\<user sid>\` (removed by the uninstaller). When it is installed in a folder that users can change, no logon task is registered and Windows asks for the confirmation at sign-in.

Limits: the binaries are not signed. A program that already runs as the user can replace what a UAC prompt is about to start, and only the person confirming the prompt can refuse it; an Authenticode signature is what would make the difference visible. Uninstalling the module from STK cannot remove the task, the Program Files copy or the firewall rules (the SDK has no uninstall hook and removing them needs elevation). Turning admin control off first removes the task; the rest is inert. The task name is shared too, so one user of the PC at a time can have admin control on; the Program Files copy is shared by all users of the PC.

## Release

`.github/workflows/release.yml` runs `scripts/pack-module.ps1` on every `v<VERSION>` tag and attaches the zip to that same app release. The job fails if the zip is missing and writes its sha256 and size to the job summary for the host catalog:

`https://github.com/luingry/WinputLan/releases/download/v<VERSION>/winput-lan-<VERSION>.zip`

The catalog entry must move to the new URL, sha256 and size whenever a new app version is released. Its sync runs on the host repository's schedule, hours after a publish in practice; the release cleanup never deletes the release the catalog names, so the URL an install downloads keeps working.
