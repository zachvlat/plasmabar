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

## Screenshot
<img width="720" alt="2026-12-28_09-09" src="https://github.com/user-attachments/assets/0ef1fffe-8950-48db-bbb1-64662ea852eb" />
