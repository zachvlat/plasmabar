# PlasmaBar

A KDE Plasma 6-style shell for Windows, built on
[ManagedShell](https://github.com/cairoshell/ManagedShell). It is growing from a
taskbar replacement into a full replacement for Explorer's desktop and taskbar.

Status: **Phase S6 - finish** (of the plan in `new-taskbar.md`). In shell
mode PlasmaBar has a desktop, panel, launcher, system controls and Windows-key shortcuts. The
Explorer fallback and a real sign-in are untested, so do not register it as your
Windows shell yet, except in a VM or on a spare account.

## Requirements

- Windows 10 or 11
- .NET SDK 10 or newer (the project targets `net10.0-windows10.0.22621.0`)
- NuGet packages restore automatically: `ManagedShell` 0.0.379, `CommunityToolkit.Mvvm` 8.4.2

## Build and run

```powershell
dotnet build PlasmaBar.sln -c Debug
dotnet run --project src\PlasmaBar\PlasmaBar.csproj
```

Or run the built executable directly:

```powershell
src\PlasmaBar\bin\Debug\net10.0-windows10.0.22621.0\PlasmaBar.exe
```

### Release build

Creates `dist\PlasmaBar-Setup.exe`, the one file to give to people, and the two
programs it contains: `PlasmaBar.exe` (~203 MB) and `PlasmaBar.Guard.exe` (~74 MB) in
`dist\win-x64`. They run on another Windows 10/11 x64 PC with no .NET installed:

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
```

The two programs are not compressed on purpose: that would save disk space but cost about
85 MB of memory while running.

To try PlasmaBar without installing it, only `PlasmaBar.exe` is needed.
Copy it to the other PC and run it. Windows SmartScreen may warn because the exe is unsigned;
choose "More info → Run anyway". SmartScreen only appears for downloaded
files, not for files copied from a USB drive or network share.

The Explorer taskbar is hidden while PlasmaBar runs. **Always quit from the
panel's right-click menu → “Exit PlasmaBar”** so the taskbar is restored
gracefully. If PlasmaBar is killed or crashes, `PlasmaBar.Guard.exe` next to it brings
the taskbar back. Without that file, a killed PlasmaBar leaves the taskbar hidden.


## Install and uninstall

Run `PlasmaBar-Setup.exe`. It installs for your account only and offers to start
PlasmaBar. Replacing the Windows desktop is an extra option that is off by default.
`PlasmaBar-Setup.exe --quiet` installs without a window.

Without the setup, keep both programs in one folder and run:

```powershell
PlasmaBar.Guard.exe --install
```

This copies them to `%LocalAppData%\Programs\PlasmaBar` and adds PlasmaBar to the
Start menu and to Windows' Apps list. It then asks whether PlasmaBar should
also become your Windows shell. No administrator rights are needed, and other
accounts are not affected. Install again to update; exit PlasmaBar first.

Uninstall from Settings > Apps. That puts your previous shell back, or the normal
Windows desktop if there was none or its program no longer exists. If you chose
another shell in the meantime, that choice is kept. Windows' selection colours are put
back too. Settings and logs stay.

| Argument | Action |
|---|---|
| `--install` | Install or update |
| `--register-shell` | Make the installed copy the shell from the next sign-in |
| `--unregister-shell` | Put the previous shell back, keep PlasmaBar installed |
| `--uninstall` | Put the previous shell back and remove PlasmaBar |
| `--quiet` | With any of these: no questions or messages |

If the desktop does not appear after signing in, press Ctrl+Shift+Esc, choose
"Run new task" and enter:

```
"%LocalAppData%\Programs\PlasmaBar\PlasmaBar.Guard.exe" --unregister-shell
```


## Shell mode

`PlasmaBar.Guard.exe` starts `PlasmaBar.exe --shell` and watches it:

- After a crash, or when PlasmaBar does not react for 20 seconds, it restarts PlasmaBar.
- After 3 crashes within 2 minutes, or after "Exit to Explorer", it starts Explorer.
- Explorer only becomes the desktop when it is the registered shell. If your user
  has another shell registered, the guard switches that registry value to
  `explorer.exe` until Explorer's taskbar appears, then puts it back.

Shell mode adds the desktop and these shortcuts:

| Shortcut | Action |
|---|---|
| Win, Win+S | Launcher |
| Win+D | Show desktop |
| Win+R | Run dialog |
| Win+E | Home folder, in your default file manager |
| Win+I | Settings |
| Win+A, Win+N | System controls and notifications |
| Volume keys | Volume up, down and mute |
| Win+1 to Win+9 | The first nine task buttons |

The user's startup apps run once per sign-in, and only when the guard is the
registered Windows shell. The launcher and Show Desktop buttons also work next to Explorer.

If another taskbar is already running, `--shell` is ignored and PlasmaBar runs
alongside it as before. Building the solution puts the guard next to `PlasmaBar.exe`.

Not yet: the Explorer fallback and a real sign-in are untested.

## System controls

The button next to the clock shows network, volume, battery and the number of
notifications. Scroll on it to change the volume. Click it for:

- Volume and mute of the default playback device. The arrow next to it opens the Sound
  page: choose the default output and input device, and set the volume of each app.
  Windows has no public way to change the default device, so this uses an undocumented
  interface (`IPolicyConfig`). If that ever fails, Windows' sound settings open instead.
- Brightness of a built-in screen. External monitors are not supported.
- Wi-Fi on/off, nearby networks, joining and disconnecting. Networks that need a
  user name open Windows Settings.
- Bluetooth on/off and paired devices. Pairing and connecting open Windows Settings.
- Battery level.
- Windows' notifications, with Do not disturb. PlasmaBar shows banners itself only
  when Explorer is not the shell, because Windows shows none then.

Opening a notification starts its app, but cannot jump to the message it is about.
Its buttons and reply boxes are not shown. The list is read every 3 seconds.

## Settings

Right-click the panel and choose "Settings…". Changes apply at once:

- Theme, accent colour, and a lighter version of it for the highlight behind selected
  items and the active window's button.
- The box dragged over desktop icons: Windows' colours or a lighter accent. This changes
  Windows' own highlight colours, also for selected text in older programs, and lasts
  after PlasmaBar exits. Choose Windows to get the original colours back.
- Which program "Task Manager" in the panel menu opens (the Windows one by default).
- Panel size (32 to 64), any screen edge, all monitors or only the main one,
  Show Desktop button, start with Windows (when PlasmaBar is not the shell).
- Your own picture for the launcher button, and whether tapping the Windows key
  opens the launcher (only when PlasmaBar is the shell).
- Window titles next to the task icons (top and bottom panels).
- All tray icons on the panel, or some of them behind an arrow.
- Buttons for virtual desktops: click to switch, "+" to add one, middle-click or
  right-click to delete one. Windows moves the windows of a deleted desktop to its
  neighbour. Explorer provides these desktops, so they are not available while
  PlasmaBar is the shell.
- One button per app or per window, what a click on a group does, and whether
  each panel lists only the windows on its own monitor.
- Time format, seconds and date.

Panels are rebuilt when monitors are added, removed or changed, and each uses its
own monitor's scaling. A panel moves behind a full-screen app on its monitor, and
notification banners wait until it closes. Multiple monitors are not tested yet.

Right-click a task button and choose "End task" to stop a program at once, also when
it is frozen. Unsaved work is lost. It is disabled for Explorer, which also provides
the desktop, and for PlasmaBar itself.

Task buttons fill up with the progress an app reports: accent colour normally,
yellow when paused, red after an error, pulsing when the amount is unknown.

## Colours

Everything follows the Windows accent colour, including changes while running.
Settings offers Breeze blue instead. The accent is adjusted when needed so that it stays visible and text stays readable.

## Test hooks

```powershell
# Release builds log only important events. Add details, including window titles:
PlasmaBar.exe --verbose

# Start the full app, then shut down gracefully after 10 seconds.
PlasmaBar.exe --smoke-test=10

# Start the full app, then throw on the UI thread after 8 seconds.
# Verifies the crash-safe taskbar restore path (exit code 1 expected).
PlasmaBar.exe --crash-test=8

# Test the guard without starting Explorer. Other arguments go to PlasmaBar.
PlasmaBar.Guard.exe --no-fallback --crash-test=2
PlasmaBar.Guard.exe --no-fallback --hang-test=2
```

## Where things live

- Settings: `%AppData%\PlasmaBar\settings.json` (pinned tasks and task order are written on change)
- Logs: `%LocalAppData%\PlasmaBar\logs\plasmabar-YYYYMMDD.log` (the guard writes `plasmabar-guard-YYYYMMDD.log`)
- Single instance mutex: `Local\PlasmaBar-9B3D2C47-…`

## Project layout

```
src/PlasmaBar/
  App/       startup, shell mode, single instance, ShellManager lifetime, crash-safe restore, logging
  Panel/     PanelManager (one panel per monitor), PanelWindow, PanelRoot, sizes, popups
  Applets/   TaskManager, SystemTray, SystemControls, Clock, buttons for Launcher and ShowDesktop
  Interop/   Win32/DWM interop: popup dismissal hooks, live thumbnail hosts
  Theming/   Breeze dark/light resource dictionaries, accent palette, ThemeManager
  SystemControls/  volume, brightness, network, Bluetooth, battery, notifications
  Desktop/   wallpaper, desktop icons, menus and file drops (shell mode)
  Launcher/  installed apps, search, favorites, power menu
  Session/   Windows-key shortcuts, Show Desktop, lock and power, startup apps
  Settings/  settings window, AppSettings model, JSON persistence
src/PlasmaBar.Guard/   restarts PlasmaBar in shell mode, falls back to Explorer, restores the taskbar, installs and uninstalls
src/PlasmaBar.Setup/   PlasmaBar-Setup.exe: packs both programs and starts the guard's installer
publish.ps1            builds the release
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
  Windows app theme, Noto Sans detection.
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
  Grouped buttons cycle through their windows; hovering opens the window
  preview (Phase 5). Middle click starts a new instance.
- Right-click menu: header, Restore, Minimize (all), Maximize, Start New
  Instance, and Close (Close all windows for groups).
- The panel window uses `WS_EX_NOACTIVATE`, so task clicks never steal focus.
  Context menus are still dismissed with Esc or a click outside.
- Task icons use ManagedShell's large (32 px) icons, rendered at 24 px
  (two thirds of the 36 px button). An icon that is only 16 px renders at 16 px
  instead of being upscaled.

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
- Pin metadata is captured when pinning; moving or renaming the executable
  makes the pin stale (it stays visible, but launching fails until unpinned).
- Pinned buttons have no separate "pinned" dot marker while running; the state
  still shows running/active exactly like an unpinned task.

## Phase 4 status

Done:

- Live notification icons hosted by ManagedShell's tray service, shared by every
  panel. Icons pinned by Windows (`NotificationArea.DEFAULT_PINNED`) show in the
  panel row at 19 px; everything else is kept in a hidden-icon grid.
- The `^` expander appears only when there are hidden icons. It opens a
  Plasma-style popup above the panel with a header and an icon grid; it never
  takes focus from the foreground window.
- Left, right, middle and double clicks, context-menu messages and mouse-over
  (move/hover/popup open) are forwarded to each icon's owner with ManagedShell's
  `NotifyIcon` methods. The icon's screen rectangle and the panel's tray-host
  rectangle are updated before forwarding so owner menus appear next to the
  panel.
- Balloon notifications from tray owners render as Plasma-style toasts above the
  tray. The owner is told the balloon was shown, clicking the toast forwards the
  click and reports it handled, and the toast times out after the requested
  duration (clamped to 3–60 s).
- Digital clock with time on top and date below (date hidden on short panels).
  Clicking it opens a calendar popup: Monday-first month grid with ISO week
  numbers, today highlighted in the accent colour, previous/next month and
  Today navigation.
- Only one panel popup is open at a time. Esc and clicks anywhere outside a
  popup close it, including clicks that land on another applet or on the
  popup's own toggle button (so the button still toggles).
- Notification-area failure is logged at startup if ManagedShell cannot host
  tray icons.

Not yet / limitations:

- Which icons are in the visible row follows Windows' pinned-icon list, unless all are shown.
- The hidden-icon popup closes after a single click on an icon, matching
  Explorer's overflow behaviour, so double-click is aimed at visible icons only.
- Balloon toasts are text-only (title and body). Icon artwork from
  `NIIF_USER` balloons is not drawn yet.
- The tray-host rectangle is refreshed on every icon interaction and at startup;
  it is not re-measured during a live DPI or monitor-layout change while no icon
  is being clicked.

## Phase 5 status

Done:

- Hovering a running task button for 500 ms opens a preview above it. The
  preview fades its content in over 150 ms and slides up 8 DIP into place; it
  closes 300 ms after the pointer leaves both the button and the preview.
- A single-window preview shows the app icon and name, the window title, a live
  DWM thumbnail, and a close button that appears while the pointer is inside.
- A grouped preview shows one card per window side by side in a horizontal
  scroller. Each card has its own title, live thumbnail and close button.
- Clicking a card or its thumbnail activates that exact window; the close button
  closes that window. The preview closes after either action.
- Thumbnails are live, not screenshots: DWM renders the source window's client
  area into small top-level popup windows owned by the preview. The aspect ratio
  is preserved and letterboxed with the theme thumbnail background.
- The preview never activates and never steals focus from the foreground window.
  Moving the pointer from the task button into the preview keeps it open.
- Esc and clicks outside the preview close it through the shared
  `PopupCoordinator`; only one panel popup or preview is open at a time.
- Group membership changes (a window opens or closes) close the preview instead
  of showing stale cards. Pinned-but-not-running tasks never open a preview.
- A failure to register a thumbnail is logged and degrades to an empty themed
  card; it cannot crash the panel.

Not yet / limitations:

- Only one preview per task applet (per monitor) and one shared popup across the
  whole panel. Multi-monitor preview behaviour is not visually tested on this
  machine (single monitor at 125% DPI).
- Thumbnail popups are clipped to the card scroller viewport when a group has
  more windows than fit on screen, but they do not implement the optional
  500 ms "highlight windows" hover effect.
- Per-window context menus are not implemented; the card offers activation and
  close only.
- Some windows cannot provide a DWM thumbnail (for example, windows using
  certain protected or layered surfaces). The preview still opens with the
  header, title and close button over the themed thumbnail background.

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
- There are no jump lists, recent items or "Move to Desktop".
- Task buttons have no keyboard navigation yet. Elevated processes can refuse
  activation or new-instance requests because of UIPI.
