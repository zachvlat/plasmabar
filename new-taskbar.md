# Project: "Plasma-style Windows shell" built on ManagedShell

## Role and goal
You are a senior C#/WPF developer experienced with Win32 interop and Windows shell programming. Build a **replacement for the Windows shell (Explorer's desktop and taskbar)** that recreates the look and behavior of KDE Plasma 6 (Breeze theme), using the **ManagedShell** library (https://github.com/cairoshell/ManagedShell, NuGet package `ManagedShell`).

PlasmaBar owns the panel, desktop, launcher and session controls. **It is not a file manager**: folders open in rustyfiles, which the user already has.

The user must never be left without a usable desktop. If PlasmaBar cannot run, Explorer takes over.

## Ground rules
- **Verify every ManagedShell API against the current source code or wiki before using it.** Constructor signatures (especially `AppBarWindow`) have changed between versions. Do not guess member names. Where possible, use RetroBar (https://github.com/dremin/RetroBar) as the reference implementation for ManagedShell usage patterns.
- Tech stack: **.NET 8 (or the latest LTS), WPF, C#**, MVVM using `CommunityToolkit.Mvvm`. No other UI frameworks.
- Two ways to run:
  - **Shell mode** (the goal): Explorer is not running. `PlasmaBar.Guard.exe` starts `PlasmaBar.exe --shell`, restarts it after a crash, and starts Explorer after repeated crashes or when the user exits.
  - **Bar mode**: runs alongside Explorer and hides its taskbar, for development. It must always restore the Explorer taskbar on exit, on crash, and on logoff.
- Never change the registered Windows shell without the user asking. Test in a VM or a second Windows account before registering PlasmaBar.
- Do not use KDE's logo or other trademarks. Use a neutral launcher icon that can be replaced through settings.
- Work in phases (see below). Each phase must compile, run, and be demonstrable before you start the next. After each phase, summarize what works, what doesn't, and any deviations from this spec.
- Ask me before adding third-party dependencies beyond ManagedShell and CommunityToolkit.Mvvm.

## Reference: the Plasma 6 default panel
From left to right on a bottom-edge panel:

1. **Application Launcher** (Kickoff-style). An icon button that opens the app menu.
2. **Icons-only Task Manager**. Pinned launchers and running apps share one row of icon buttons.
3. **Flexible spacer**. Pushes everything after it to the right.
4. **System Tray**. Visible tray icons, plus an expander arrow (^) that opens a popup with hidden icons.
5. **Digital Clock**. Time on top and date below, when the panel is tall enough.
6. **Peek at Desktop / Show Desktop**. A small button at the far right.

## Visual specification (Breeze-like)
Expose every value below in a theme resource dictionary so it can be tuned. Treat the colors as starting approximations; I'll adjust by eye.

**Panel**
- Height **44 px** at 100% scaling, adjustable from 32 to 64 px in settings.
- Background, dark theme: about `#202326` at about 95% opacity. Light theme: about `#EFF0F1`. Follow the Windows light/dark app setting by default, with a manual override.
- Accent/highlight: the Windows accent color by default, which also tints surfaces, borders and highlights. Breeze blue (`#3DAEE9`) is an option.
- Font: Noto Sans 10 pt if installed, otherwise Segoe UI 9–10 pt.
- Spacing: about 4 px between task buttons and about 2–4 px of padding inside items.

**Task Manager buttons**
- Square hit area equal to the panel's height minus a small inset. Icon at about **60–70%** of the button's height, rendered crisply. Use high-resolution icons; never upscale 16 px icons.
- States:
  - *Pinned, not running*: icon only, no background.
  - *Running*: a subtle frame background and a **thin indicator line (about 3 px)** along the edge facing the screen edge, in a muted color.
  - *Active (focused)*: a stronger background, with the indicator line in the accent color.
  - *Hover*: a light highlight background, fading in over about 100 ms.
  - *Attention / flashing*: a pulsing orange-tinted background (about `#F67400`) until the window is focused.
  - *Multiple windows*: a small window-count badge in a corner, or stacked indicator dashes.
- **Progress overlay**: when an app reports taskbar progress (`ITaskbarList3`, which ManagedShell exposes on its window objects if available), draw a progress fill behind or below the icon in the accent color. Use red for the error state and yellow for paused.
- **Audio indicator**: optional and lower priority. A small speaker glyph on tasks that are playing audio, using the Windows Core Audio session APIs.

**Tooltips and window previews**
- On hovering a task for about 500 ms, show a Plasma-style popup above the button:
  - Single window: the app name, the window title, a **live thumbnail** using the DWM thumbnail API (`DwmRegisterThumbnail`), and a close (×) button on hover.
  - Grouped windows: thumbnails side by side, each with its own title and close button. Clicking a thumbnail activates that window.
- The popup animates in (fade plus a slight slide up, about 150 ms). It stays open while the mouse moves from the button into the popup, and closes about 300 ms after the mouse leaves both.
- Hovering a thumbnail for about 500 ms is an optional bonus: temporarily make all other windows transparent ("highlight windows"), as Plasma does.

**System tray**
- Shows ManagedShell's pinned or visible tray icons at about 16–22 px, scaled with the panel's height.
- The expander arrow opens a Plasma-style popup above it, with hidden icons in a grid and a header row.
- Forward left, right, middle, and double clicks, plus mouse-over, to the tray icon owners correctly (use ManagedShell's tray icon methods). Balloon notifications appear as Plasma-style toast popups above the tray.

**Digital clock**
- Two lines (time on top, date below) when the panel is 40 px or taller; one line otherwise. Uses the system time and date formats.
- Click opens a calendar popup: month view with week numbers, today highlighted in the accent color, and previous/next month navigation. Clicking again or pressing Esc closes it.

**Show Desktop**
- A narrow button at the far right with a desktop glyph. Click toggles show desktop. An optional "peek on hover" setting temporarily shows the desktop while hovering.

**Popups in general**
- Same background as the panel, about 8 px rounded corners, a 1 px subtle border, and a drop shadow. Open anchored to the triggering item, clamped to the monitor's work area.
- Only one popup is open at a time. Clicking outside or pressing Esc closes it.

## Behavior specification

**Task Manager**
- Data source: ManagedShell's tasks service (grouped windows collection). Filter it to taskbar-eligible windows the same way RetroBar does.
- Pinned launchers persist in settings as shortcut paths or AppUserModelIDs. Running windows match to pinned launchers by AppUserModelID first, then by executable path.
- **Left click**: activate the window. If it's already active, minimize it. For a group, open the thumbnail popup (configurable: popup, cycle through windows, or show all).
- **Middle click**: launch a new instance.
- **Right click**: Plasma-style context menu with the app name header, recent or jump-list items if feasible, "Pin to Task Manager" / "Unpin", "Start New Instance", Minimize, Maximize, and Close (or Close All for groups).
- **Mouse wheel over a task**: cycle through that task's windows (optional setting).
- **Drag and drop**: reorder pinned and running items by dragging, and persist the order. Dragging a file onto a task button for about 1 second activates that window, so the file can be dropped into it.
- Keyboard: Win+1…9 activates the Nth task (optional, needs a global hotkey).

**Application launcher (Kickoff-style)**
- Opens on click or the Win key (Win-key interception is optional and lower priority; make it a setting).
- Layout: a search box at the top. Left column: Favorites, All Applications, Places, Recent. Right area: an app grid or list for the selected category. Bottom row: user avatar and name, plus power actions (Sleep, Restart, Shut Down, Log Out, Lock).
- App source: enumerate `.lnk` files under `%ProgramData%\Microsoft\Windows\Start Menu\Programs` and `%AppData%\Microsoft\Windows\Start Menu\Programs`, plus packaged (UWP/MSIX) apps through the `shell:AppsFolder` shell namespace. Cache the results and refresh with a file watcher.
- Search: type-to-filter across app names with fuzzy matching. Enter launches the top result, and arrow keys move the selection.
- Right click on an app: Add to Favorites, Pin to Task Manager, Open file location, Run as administrator.

**Multi-monitor**
- Settings choice between a panel on the primary monitor only and a panel on every monitor. Each panel can show all tasks or only the windows on its own monitor.
- Handle monitors being added or removed, resolution changes, and per-monitor DPI changes without restarting.

**Full-screen handling**
- When a full-screen app (game, video) is on a monitor, that monitor's panel hides or drops below it (use ManagedShell's full-screen helper), and comes back when the app leaves full screen.

**Panel edit mode and settings**
- A settings window, opened from the panel's right-click menu ("Edit Panel…" / "Settings"), covers:
  - Height, edge (bottom, top, left, right).
  - Theme (system, light, dark) and accent source.
  - Task grouping and click behavior.
  - Clock format and show desktop on or off.
  - Launcher icon, monitors, and start with Windows.
- Settings save as JSON in `%AppData%\<AppName>\settings.json` and apply live without a restart.
- Vertical panels (left or right edge) are a stretch goal. Design layouts so orientation can be swapped later; don't hard-code horizontal assumptions.

## Architecture requirements
- Solution layout:
  - `App/` for startup, shell mode, single-instance enforcement, ShellManager lifetime, and crash-safe restore.
  - `Panel/` for the AppBarWindow subclass.
  - `Applets/` with one folder per applet: Launcher, TaskManager, SystemTray, Clock, ShowDesktop. Each applet is a self-contained UserControl plus ViewModel, so the panel can later hold applets in a configurable order, like Plasma widgets.
  - `Interop/` for P/Invoke and DWM thumbnails.
  - `Theming/` for resource dictionaries.
  - `Settings/`.
- `PlasmaBar.Guard` is a separate project with no WPF and no packages, so a broken PlasmaBar build cannot break it.
- One `ShellManager` instance for the whole app, disposed exactly once on shutdown.
- No UI-thread blocking. Icon loading, Start Menu enumeration, and file watching run in the background.
- Logging to a rolling file in `%LocalAppData%\<AppName>\logs`.

## Phases and acceptance criteria
Phases 1-5 (panel, tasks, pinning, tray and clock, previews) are done. The original phases 6-10 were cancelled on 2026-12-26 and replaced by these. The floating panel is dropped. The pager was dropped too, but came back later as an option.

- **S1. Shell mode and safety.** PlasmaBar runs without Explorer. The guard restarts it after a crash or a 20-second freeze and falls back to Explorer after 3 crashes in 2 minutes. Still open: test the Explorer fallback and a real sign-in in a VM. Next to Explorer, the guard restores the taskbar when PlasmaBar is killed.
- **S2. Desktop.** Built: wallpaper, live icons, selection, saved icon positions, rename, clipboard, right-click menus, and file drops. Icons are on the primary monitor; the wallpaper, menu and drops are on all of them. Still open: a different wallpaper per monitor, slideshows, shortcut arrows on icons, and testing with several monitors.
- **S3. Session basics.** Built: launcher with search and favorites, Run dialog, power, lock and sign out, Show Desktop, Win / Win+S, D, R, E, I, 1-9, and startup apps once per sign-in. Still open: "Pin to Task Manager" and "Open file location" in the launcher, Win+arrow window snapping, Alt+F4 on the desktop, and testing startup apps at a real sign-in.
- **S4. System controls.** Built: one panel button and popup for volume (with default devices and per-app volume), brightness, Wi-Fi, Bluetooth, battery and notifications, with banners when Explorer is not the shell, Do not disturb, volume keys, and Win+A / Win+N. Still open: switching between two real playback devices (untested, one device here), an on-screen volume display, media play/pause keys, notification buttons, and live tests of joining a network, switching radios, and changing the accent while running.
- **S5. Install and uninstall.** Built: `publish.ps1` builds both programs self-contained and packs them into `PlasmaBar-Setup.exe`. The guard installs for the current user only, registers itself as the shell only when asked, saves the previous value, and restores it on uninstall. Still open: registering and signing in for real in a VM or spare account, and signing the programs so that SmartScreen does not warn.
- **S6. Finish.** Built: settings window with live apply, panel on any screen edge, everything on the panel scaling with its size, custom launcher icon, Win key setting, panel on all monitors or the main one, tasks per monitor, rebuild on monitor changes, window titles on task buttons, all tray icons on the panel, virtual desktop buttons next to Explorer, End task, Task Manager in the panel menu with a choice of program, per-monitor DPI, panel behind full-screen apps, progress overlays, and lower memory use (about 134 MB private and about 1% of one core or less when idle, release build). Still open: testing with several monitors and mixed scaling, and virtual desktops in shell mode (Explorer provides them, so PlasmaBar would need its own).

At the end of each phase, give:
- The run steps.
- A checklist of this spec's items for that phase, marked done, partial, or skipped, with reasons.
- Known bugs.

## Things to avoid
- Don't fake data. Every window, icon, and tray item comes from the live system.
- Don't block Explorer's own functionality: Alt+Tab, Win+D, and Win+number should keep working unless a setting overrides them.
- Don't leave the user without a taskbar if the app hangs or crashes.