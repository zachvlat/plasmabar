# PlasmaBar

A KDE Plasma 6-style taskbar replacement for Windows, built on
[ManagedShell](https://github.com/cairoshell/ManagedShell).

Status: **Phase 3 - pinning and drag reorder** (of the plan in `new-taskbar.md`).

## Requirements

- Windows 10 or 11
- .NET SDK 10 or newer (the project targets `net10.0-windows`)
- NuGet packages restore automatically: `ManagedShell` 0.0.379, `CommunityToolkit.Mvvm` 8.4.2

## Build and run

```powershell
dotnet build PlasmaBar.sln -c Debug
dotnet run --project src\PlasmaBar\PlasmaBar.csproj
```

Or run the built executable directly:

```powershell
src\PlasmaBar\bin\Debug\net10.0-windows\PlasmaBar.exe
```

### Portable single-file build

Creates one self-contained `PlasmaBar.exe` (~73 MB) that runs on another
Windows 10/11 x64 PC with no .NET runtime installed:

```powershell
dotnet publish src\PlasmaBar\PlasmaBar.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None -p:DebugSymbols=false -o dist\win-x64
```

Copy `dist\win-x64\PlasmaBar.exe` (or `dist\PlasmaBar-win-x64.zip`) to the
other PC and run it. Windows SmartScreen may warn because the exe is unsigned;
choose "More info → Run anyway". SmartScreen only appears for downloaded
files, not for files copied from a USB drive or network share.

The Explorer taskbar is hidden while PlasmaBar runs. **Always quit from the
panel's right-click menu → “Exit PlasmaBar”** so the taskbar is restored
gracefully. Killing the process from Task Manager cannot run any shutdown code.


## Test hooks

```powershell
# Start the full app, then shut down gracefully after 10 seconds.
PlasmaBar.exe --smoke-test=10

# Start the full app, then throw on the UI thread after 8 seconds.
# Verifies the crash-safe taskbar restore path (exit code 1 expected).
PlasmaBar.exe --crash-test=8
```

## Where things live

- Settings: `%AppData%\PlasmaBar\settings.json` (not written until settings UI lands)
- Logs: `%LocalAppData%\PlasmaBar\logs\plasmabar-YYYYMMDD.log`
- Single instance mutex: `Local\PlasmaBar-9B3D2C47-…`

## Project layout

```
src/PlasmaBar/
  App/       startup, single instance, ShellManager lifetime, crash-safe restore, logging
  Panel/     PanelWindow (AppBarWindow subclass) + PanelRoot visual + panel view model
  Applets/   Launcher (placeholder), Pager (placeholder), TaskManager (live), SystemTray (placeholder), Clock, ShowDesktop (placeholder)
  Interop/   (empty; DWM thumbnails arrive in Phase 5)
  Theming/   Breeze dark/light resource dictionaries + ThemeManager
  Settings/  AppSettings model + JSON persistence
```

The architecture spec describes these as projects; Phase 1 keeps them as
folders inside one WPF executable to avoid cross-project XAML packaging noise.
They can be split into assemblies later without changing the namespaces.

## Phase 1 status

Done:

- AppBarWindow docked at the bottom, reserving 44 px of work area on every monitor.
- Explorer taskbar hidden while running; restored on exit, crash and session end.
- Placeholder applets in Plasma order: launcher, pager, task manager, spacer,
  tray, clock, show desktop.
- Live clock (real system time/date), Breeze dark/light palettes following the
  Windows app theme, Breeze blue accent, Noto Sans detection.
- Single-instance enforcement, settings load/normalize, rolling file logs.
- Smoke/crash verification switches.

## Phase 2 status

Done:

- Icon-only task buttons fed live by ManagedShell's task list. Buttons are
  stable while windows come and go, and every monitor shows the running apps.
- Grouping by `AppUserModelID`, then by executable path; groups show a
  window-count badge and a tooltip listing their window titles.
- Running, active and attention states: subtle fill plus a muted 3 px indicator
  for running windows, a stronger fill plus the accent indicator for the focused
  window, and a pulsing orange fill for flashing/attention requests.
- Hover highlight fades in and out (100/150 ms). Tooltips appear above the
  button with the window title (or app name plus every window title for groups).
- Left click activates a window, or minimizes it when it is already active.
  Grouped buttons cycle through their windows until Phase 5 previews arrive.
  Middle click starts a new instance.
- Right-click menu: header, Restore, Minimize (all), Maximize, Start New
  Instance, and Close (Close all windows for groups).
- The panel window uses `WS_EX_NOACTIVATE`, so task clicks never steal focus.
  Context menus are still dismissed with Esc or a click outside.
- Task icons use ManagedShell's large (32 px) icons, rendered at 24 px
  (two thirds of the 36 px button). An icon that is only 16 px renders at 16 px
  instead of being upscaled.

Not yet (by phase):

- Thumbnail previews, per-window popups, and per-window context menus (Phase 5).
- Progress and audio overlays, keyboard task shortcuts, dropping files on tasks
  (later phases).
- Per-monitor task filtering and the panel placement setting (Phase 8).
- Tray icons, floating/attached animation, launcher, settings window, pager,
  Show Desktop; those applets still show themed placeholders labelled in their
  tooltips.

## Phase 3 status

Done:

- Pinned launchers are stored in `%AppData%\PlasmaBar\settings.json` as the
  executable path (or `appx:<AUMID>` for packaged apps) plus the grouping key,
  display name and match metadata. They survive restarts.
- "Pin to Task Manager" / "Unpin from Task Manager" in the task context menu.
- A pinned app that is not running shows its icon only: no running fill, no
  indicator line, and no window badge. Click (or menu → Launch) starts it.
- Running windows match pins by `AppUserModelID` first, then by executable path,
  so the same button switches between pinned-only, running and grouped states.
- Drag a task button onto another to reorder it. Pinned and unpinned buttons
  share one persisted left-to-right order in `TaskOrder`.
- One task view model is shared by all panels, so pin/unpin and reorder update
  every monitor immediately.

Not yet / limitations:

- Drag-and-drop only reorders existing buttons. Dragging a file onto a task to
  activate its window is deferred.
- Win+1…9 task shortcuts are not implemented.
- Pin metadata is captured when pinning; moving or renaming the executable
  makes the pin stale (it stays visible, but launching fails until unpinned).
- Pinned buttons have no separate "pinned" dot marker while running; the state
  still shows running/active exactly like an unpinned task.

## Phase 2 known limitations

- Grouping is a heuristic. Host processes such as `ApplicationFrameHost` and
  `RuntimeBroker` only group correctly when they publish an AUMID; some apps
  may still produce one button per window.
- A single-window button minimizes on a second click. A grouped button cycles
  its windows instead of minimizing the whole group; the menu provides
  "Minimize all windows".
- Restore and Maximize are single-window commands. The group menu only offers
  Minimize, Start New Instance and Close All, because window show-state is not
  observable through ManagedShell.
- Jump lists, recent items and "Move to Desktop" are deferred (the pager does
  not exist yet).
- Task buttons have no keyboard navigation yet. Elevated processes can refuse
  activation or new-instance requests because of UIPI.
