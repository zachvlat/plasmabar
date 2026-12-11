# Project: "Plasma-style Taskbar for Windows" built on ManagedShell

## Role and goal
You are a senior C#/WPF developer experienced with Win32 interop and Windows shell programming. Build a Windows taskbar replacement that recreates the look and behavior of the **KDE Plasma 6 default bottom panel** (Breeze theme), using the **ManagedShell** library (https://github.com/cairoshell/ManagedShell, NuGet package `ManagedShell`).

The result should feel like Plasma's panel to someone who knows it: the same layout, spacing, hover and click behaviors, popups, and floating-panel animation. It should still behave like a well-mannered Windows shell component: it reserves screen space correctly, works with full-screen apps, works on multiple monitors, and restores the Windows taskbar on exit.

## Ground rules
- **Verify every ManagedShell API against the current source code or wiki before using it.** Constructor signatures (especially `AppBarWindow`) have changed between versions. Do not guess member names. Where possible, use RetroBar (https://github.com/dremin/RetroBar) as the reference implementation for ManagedShell usage patterns.
- Tech stack: **.NET 8 (or the latest LTS), WPF, C#**, MVVM using `CommunityToolkit.Mvvm`. No other UI frameworks.
- The app runs **alongside Explorer** by default and hides the Explorer taskbar while running (`ExplorerHelper.HideExplorerTaskbar`). It must **always restore the Explorer taskbar** on exit, on crash (unhandled exception handler), and on logoff.
- Do not use KDE's logo or other trademarks. Use a neutral launcher icon that can be replaced through settings.
- Work in phases (see below). Each phase must compile, run, and be demonstrable before you start the next. After each phase, summarize what works, what doesn't, and any deviations from this spec.
- Ask me before adding third-party dependencies beyond ManagedShell and CommunityToolkit.Mvvm.

## Reference: the Plasma 6 default panel
From left to right on a bottom-edge panel:

1. **Application Launcher** (Kickoff-style). An icon button that opens the app menu.
2. **Pager** (virtual desktops). Small rectangles, one per desktop, showing window outlines. *Optional; see the Windows limitations below.*
3. **Icons-only Task Manager**. Pinned launchers and running apps share one row of icon buttons.
4. **Flexible spacer**. Pushes everything after it to the right.
5. **System Tray**. Visible tray icons, plus an expander arrow (^) that opens a popup with hidden icons.
6. **Digital Clock**. Time on top and date below, when the panel is tall enough.
7. **Peek at Desktop / Show Desktop**. A small button at the far right.

## Visual specification (Breeze-like)
Expose every value below in a theme resource dictionary so it can be tuned. Treat the colors as starting approximations; I'll adjust by eye.

**Panel**
- Height **44 px** at 100% scaling, adjustable from 32 to 64 px in settings.
- **Floating mode** (Plasma 6 default):
  - When no window touches the panel, it floats with roughly an **8 px gap** from the screen edges and has **rounded corners** (about 8 px radius) and a soft drop shadow.
  - When any maximized window (or a window touching the panel's area) is on that monitor, it animates to **attached mode**: full-width, flush with the screen edge, square corners. Duration about 200 ms, ease-out.
  - The reserved AppBar space must stay constant in both modes, so windows don't jump around.
- Background, dark theme: about `#202326` at about 95% opacity. Light theme: about `#EFF0F1`. Follow the Windows light/dark app setting by default, with a manual override.
- Accent/highlight: **`#3DAEE9`** (Breeze blue) by default, with an option to use the Windows accent color.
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
- **Right click**: Plasma-style context menu with the app name header, recent or jump-list items if feasible, "Pin to Task Manager" / "Unpin", "Start New Instance", "Move to Desktop" (if the pager is implemented), Minimize, Maximize, and Close (or Close All for groups).
- **Mouse wheel over a task**: cycle through that task's windows (optional setting).
- **Drag and drop**: reorder pinned and running items by dragging, and persist the order. Dragging a file onto a task button for about 1 second activates that window, so the file can be dropped into it.
- Keyboard: Win+1…9 activates the Nth task (optional, needs a global hotkey).

**Application launcher (Kickoff-style)**
- Opens on click or the Win key (Win-key interception is optional and lower priority; make it a setting).
- Layout: a search box at the top. Left column: Favorites, All Applications, Places, Recent. Right area: an app grid or list for the selected category. Bottom row: user avatar and name, plus power actions (Sleep, Restart, Shut Down, Log Out, Lock).
- App source: enumerate `.lnk` files under `%ProgramData%\Microsoft\Windows\Start Menu\Programs` and `%AppData%\Microsoft\Windows\Start Menu\Programs`, plus packaged (UWP/MSIX) apps through the `shell:AppsFolder` shell namespace. Cache the results and refresh with a file watcher.
- Search: type-to-filter across app names with fuzzy matching. Enter launches the top result, and arrow keys move the selection.
- Right click on an app: Add to Favorites, Pin to Task Manager, Open file location, Run as administrator.

**Pager (virtual desktops)**: implement last and keep it optional.
- Windows only partially documents its virtual desktop API (`IVirtualDesktopManager` can check and move windows but not enumerate or switch desktops). Investigate the options, explain the trade-offs to me, and **ask before** relying on undocumented COM interfaces, since they break between Windows builds.

**Multi-monitor**
- Settings choice between a panel on the primary monitor only and a panel on every monitor. Each panel can show all tasks or only the windows on its own monitor.
- Handle monitors being added or removed, resolution changes, and per-monitor DPI changes without restarting.

**Full-screen handling**
- When a full-screen app (game, video) is on a monitor, that monitor's panel hides or drops below it (use ManagedShell's full-screen helper), and comes back when the app leaves full screen.

**Panel edit mode and settings**
- A settings window, opened from the panel's right-click menu ("Edit Panel…" / "Settings"), covers:
  - Height, edge (bottom, top, left, right), and floating on or off.
  - Theme (system, light, dark) and accent source.
  - Task grouping and click behavior.
  - Clock format and show desktop on or off.
  - Launcher icon, monitors, and start with Windows.
- Settings save as JSON in `%AppData%\<AppName>\settings.json` and apply live without a restart.
- Vertical panels (left or right edge) are a stretch goal. Design layouts so orientation can be swapped later; don't hard-code horizontal assumptions.

## Architecture requirements
- Solution layout:
  - `App/` for startup, single-instance enforcement, ShellManager lifetime, and crash-safe restore.
  - `Panel/` for the AppBarWindow subclass and the floating/attached logic.
  - `Applets/` with one folder per applet: Launcher, Pager, TaskManager, SystemTray, Clock, ShowDesktop. Each applet is a self-contained UserControl plus ViewModel, so the panel can later hold applets in a configurable order, like Plasma widgets.
  - `Interop/` for P/Invoke and DWM thumbnails.
  - `Theming/` for resource dictionaries.
  - `Settings/`.
- One `ShellManager` instance for the whole app, disposed exactly once on shutdown.
- No UI-thread blocking. Icon loading, Start Menu enumeration, and file watching run in the background.
- Logging to a rolling file in `%LocalAppData%\<AppName>\logs`.

## Phases and acceptance criteria
1. **Skeleton panel.** An AppBarWindow docked at the bottom with correct reserved space. Explorer's taskbar is hidden while running and restored on exit, including on crash. Placeholder applets show the full layout.
2. **Task Manager core.** Running windows with icons, the active, running, and attention states, click to activate or minimize, and the right-click menu.
3. **Pinning and drag reorder**, with persistence.
4. **System Tray and Clock**, including the hidden-icons popup and the calendar popup.
5. **Window previews.** DWM thumbnail popups for single and grouped tasks.
6. **Floating panel.** Floating/attached modes with animation and correct maximized-window detection.
7. **Application Launcher**, with app enumeration, search, favorites, and power actions.
8. **Settings window**, with live apply and multi-monitor support.
9. **Polish.** DPI changes, full-screen handling, Show Desktop peek, progress overlays, and performance (idle CPU around 0%, memory under about 150 MB).
10. **(Optional) Pager**, only after we've discussed the approach.

At the end of each phase, give:
- The run steps.
- A checklist of this spec's items for that phase, marked done, partial, or skipped, with reasons.
- Known bugs.

## Things to avoid
- Don't fake data. Every window, icon, and tray item comes from the live system.
- Don't block Explorer's own functionality: Alt+Tab, Win+D, and Win+number should keep working unless a setting overrides them.
- Don't leave the user without a taskbar if the app hangs or crashes.