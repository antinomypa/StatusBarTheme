[English](README.md) | [简体中文](README.zh-CN.md)

# Status Bar Theme

A **standalone** Windows taskbar theming tool built with **WinUI 3 / Fluent Design**. It does not require TranslucentTB to be installed or running. It includes multiple profiles, taskbar tinting, dynamic modes, Windows system appearance integration, and automatic switching by time or sunrise/sunset.

> On Windows 11 22H2 and later, the taskbar is a XAML surface and Microsoft does not expose a public API for recoloring it. Status Bar Theme manages the taskbar itself: it injects a TAP component through XAML Diagnostics on XAML taskbars and falls back to `SetWindowCompositionAttribute` on classic taskbars. It does not depend on the TranslucentTB process or read its runtime configuration; the profile format remains compatible, so existing TranslucentTB settings can be imported.

## Tech Stack

- **UI**: C# / .NET 10, WinUI 3, Windows App SDK 2.x, Fluent Design
- **System integration**: Win32 P/Invoke, COM Interop, WinRT (`Windows.Devices.Geolocation`)
- **Taskbar engine**: XAML Diagnostics TAP injection (`native\ExplorerTAP.dll`) with a `SetWindowCompositionAttribute` fallback
- **Tray**: `H.NotifyIcon.WinUI`
- **Configuration**: `System.Text.Json`, compatible with TranslucentTB `settings.json`
- **Theme**: Mica / Acrylic system backdrops, light/dark follows Windows
- **Deployment**: unpackaged, x64, self-contained Windows App SDK

## Origin and Acknowledgements

This project is derived from the following two open-source projects and reimplemented on top of their ideas:

- **[Auto Dark Mode for Windows](https://github.com/AutoDarkMode/Windows-Auto-Night-Mode)**  
  Product ideas for automatic switching, sunrise/sunset and time schedules, and Windows system appearance switching.

- **[TranslucentTB](https://github.com/TranslucentTB/TranslucentTB)**  
  The taskbar engine, the XAML Diagnostics TAP injection approach, and `native\ExplorerTAP.dll` come from this project. The profile format is also compatible with TranslucentTB `settings.json`. The DLL is GPLv3; see `native\NOTICE.md`.

This project was developed and assisted by **OpenCode + DeepSeek**.

## Localization

The UI supports **Chinese / English**:

- Defaults to the current Windows display language; falls back to English when the system language is not Chinese.
- Switch between **Follow system / Chinese / English** under **Settings → Interface language**.
- Changes apply immediately without restarting the app.
- Profile names, sample profile filenames, and JSON fields are user content and are not translated automatically.

Implementation: `LocalizationService` uses a runtime translation table plus visual-tree localization. Static XAML text, status/error/dialog text in code, and the tray menu all use the same translation layer.

## UI Structure

The main window has three top-level tabs:

- **Profiles**: profile list and profile editor; the editor has **Appearance** and **JSON** tabs. The Appearance tab also covers Windows appearance and the Windows mouse pointer.
- **Schedule**: automatic switching, sunrise/sunset, and location.
- **Settings**: interface language, launch at startup, apply profile on startup, global hotkeys, and switch notifications.

The top-right area contains the profiles folder, data folder, and exit buttons. The bottom status bar shows the taskbar engine state, reconnect, and restore system default.

## Features

- **Chinese / English UI**: interface, status messages, errors, and tray menu; defaults to the Windows display language.
- **Multiple profiles**: each profile is a complete taskbar JSON configuration stored in `%APPDATA%\StatusBarTheme\profiles`.
- **Direct apply**: switching a profile takes effect immediately through the app's own taskbar engine, without TranslucentTB.
- **Taskbar appearance**:
  - Normal / Opaque / Clear / Blur / Acrylic
  - Color `#RRGGBBAA`, opacity, and blur radius
  - Taskbar divider
  - Windows 10 desktop peek button (classic taskbar)
- **Dynamic modes**:
  - Desktop
  - Visible window
  - Maximized window
  - Start menu open
  - Battery saver
  - Search and Task View fields are preserved in profiles; they are not wired up in this demo yet (marked in the UI).
- **Windows system appearance** (optional, per profile):
  - Apps light/dark mode
  - System/taskbar light/dark mode
  - System accent color (custom or follow taskbar color)
  - Color prevalence / accent on taskbar and Start
  - Automatically disables Windows' "Automatically pick an accent color from my background" so the accent is not overridden by the wallpaper
  - Some effects need an Explorer restart; the UI provides a one-click restart button
  - **Restore system default** restores the original system appearance captured before the first run
- **Windows mouse pointer** (optional, per profile):
  - Switch to any pointer scheme installed for the current user (including the Windows default)
  - Pointer size 1–15 (32–256 px)
  - Applies immediately through `HKCU\Control Panel\Cursors`; no administrator rights required
  - **Restore system default** also restores the pointer settings captured before the first change
- **Launch at startup**:
  - Starts minimized to the tray after Windows sign-in
  - Uses the `--startup` argument
  - Starting the app again brings up the existing window instead of reporting "already running"
- **Scheduled switching**:
  - **Fixed time**: for example, switch to the day profile at 07:00 and the night profile at 19:00 every day
  - **Sunrise/sunset**: calculates local sunrise/sunset with the NOAA algorithm using latitude/longitude and the system time zone
  - Sunrise/sunset offset in minutes (for example, switch 30 minutes before sunset)
  - One-click Windows location lookup, or manual latitude/longitude
  - Shows the current period, sunrise/sunset, and next switch time in the UI
  - After a manual profile switch, the schedule takes over at the next switch point
- **Window rules**: override appearance by window class, title, or process name; supports the `inactive` state.
- **Visual editor + full JSON editor**.
- **Tray and hotkeys**:
  - Tray menu to switch profiles, toggle the schedule, and toggle launch at startup
  - `Ctrl+Alt+1…9` applies the Nth profile
  - `Ctrl+Alt+Shift+R` cycles to the next profile
- **Safe exit**: exiting restores the default taskbar; the TAP component also restores the default appearance if the process dies.
- Single instance, light/dark follows Windows, and profile import/duplicate/delete.
- **Switch notification toggle**: enables or disables the bottom-right notification for manual, hotkey, tray, and scheduled profile switches.

## Requirements

- Windows 10 1809 / Windows 11 (x64)
- .NET 10 Desktop Runtime (to run) or .NET 10 SDK (to build)
- The publish folder includes the Windows App SDK runtime (`WindowsAppSDKSelfContained`); no separate Windows App Runtime installation is required
- TranslucentTB is not required
- Sunrise/sunset and system location require Windows location services; if location is unavailable, latitude/longitude can be entered manually

## Build and Run

If PowerShell blocks local scripts, allow them for the current terminal:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
```

Then:

```powershell
# Build and run Debug
.\scripts\run.ps1

# Build Release
.\scripts\build.ps1 -Configuration Release
.\src\StatusBarTheme\bin\Release\net10.0-windows10.0.19041.0\win-x64\StatusBarTheme.exe

# Publish (framework-dependent .NET 10 + self-contained Windows App SDK, output to publish\)
.\scripts\publish.ps1
```

You can also use `dotnet` directly:

```powershell
dotnet build .\src\StatusBarTheme\StatusBarTheme.csproj -c Release
dotnet publish .\src\StatusBarTheme\StatusBarTheme.csproj -c Release -r win-x64 --self-contained false -o .\publish
```

> A ready-to-run `publish\StatusBarTheme.exe` is already generated in this directory.
>
> The project targets x64: `native\ExplorerTAP.dll` is x64 native, so the app must also run as x64.
>
> If there is no global .NET 10 SDK, the local `.dotnet\` folder can be used; the scripts prefer it.
>
> Some Windows App SDK versions omit the app `.pri` during `dotnet publish`. This project keeps `EnableMsixTooling=true` so `StatusBarTheme.pri` is included; otherwise the published app fails with a XAML parse error at startup.
>
> The publish folder is about 160 MB because Windows App SDK is self-contained. If the target machine already has Windows App Runtime installed, set `WindowsAppSDKSelfContained` to `false` in the csproj to reduce the size significantly.

If `dotnet` is not on `PATH`, set `DOTNET_EXE` to `dotnet.exe`, or put the SDK in the project-local `.dotnet\` folder:

```powershell
$env:DOTNET_EXE='C:\path\to\dotnet.exe'
.\scripts\build.ps1 -Configuration Release -Publish
```

### Installer

Build a single-file, per-user setup executable:

```powershell
# Requires Inno Setup 6.3+ (winget install JRSoftware.InnoSetup)
.\scripts\installer.ps1

# Reuse an existing artifacts\app publish output
.\scripts\installer.ps1 -SkipPublish
```

Output:

```text
dist\StatusBarTheme-Setup-<version>-x64.exe
dist\StatusBarTheme-Setup-<version>-x64.exe.sha256
```

- Publishes a **.NET self-contained** x64 build first, so the target PC does not need the .NET 10 Desktop Runtime.
- Installs per user to `%LOCALAPPDATA%\Programs\StatusBarTheme`; no administrator rights or UAC prompt.
- x64 only. ARM64 Windows is rejected because `native\ExplorerTAP.dll` must match Explorer's architecture.
- On install, a previous version is detected through its uninstall entry. The running app is closed, the old version is silently uninstalled, and the new version is installed. `%APPDATA%\StatusBarTheme` (profiles, settings, and backups) is **never deleted**.
- Upgrades use the same installer; there is no built-in auto-update. Uninstalling also keeps user data.
- The installer is unsigned, so Windows SmartScreen may show a warning.
- The Chinese installer translation is vendored in `installer\languages\ChineseSimplified.isl`.

### First Run

1. **Exit TranslucentTB** if it is running. Both apps modify the taskbar background and will compete; the app also detects and warns about this at startup.
2. Start `StatusBarTheme.exe`.
3. The app connects to the taskbar engine in the background; the top-right badge shows `Connected · XAML / TAP`.
4. Select a profile on the left; double-click it or click **Apply**.
5. If connection fails, click **Reconnect** at the bottom; restart Explorer if necessary.

## Launch at Startup

Enable **Launch at sign-in (minimize to tray)** on the **Settings** page, or right-click the tray icon and choose **Launch at startup**.

Implementation:

- Writes to HKCU `Software\Microsoft\Windows\CurrentVersion\Run`
- Value name `StatusBarTheme`, command `"<exe path>" --startup`
- With `--startup`, the window stays hidden and only the tray icon appears
- Detects executable path changes and updates the registry automatically
- Starting the app manually again brings up the existing instance's main window

## Scheduled Switching

Configure on the **Schedule** page:

### Fixed Time

- Select **Fixed time**
- Set the day and night start times (`HH:mm`)
- Supports crossing midnight, for example day at 22:00 and night at 06:00

### Sunrise / Sunset

- Select **Sunrise/sunset (local day/night)**
- Click **Use system location** to fill latitude/longitude automatically, or enter them manually
- Sunrise/sunset offsets in minutes are supported
- Uses the NOAA solar position algorithm with the system time zone and latitude/longitude
- Falls back to fixed time during polar day/night or invalid location

### Profile Selection

- Day profile: for example `Catppuccin Latte`
- Night profile: for example `Catppuccin Macchiato`
- The next switch time and current period are shown at the bottom of the Schedule page
- After a manual profile switch, the schedule waits until the next switch point instead of taking over immediately

### Location Notes

**Use system location** uses `Windows.Devices.Geolocation`. The first use may trigger a Windows location permission prompt. If permission is denied or location fails, enter latitude/longitude manually. Enter the location where you are; the app uses the system local time zone.

## Data Directory

```text
%APPDATA%\StatusBarTheme\
├─ profiles\                 Profiles (one JSON file per profile)
├─ appsettings.json          Active profile, schedule, startup, and other settings
├─ system-original.json      Windows appearance backup captured before the first run
├─ cursor-original.json      Mouse pointer backup captured before the first change
└─ statusbar-theme.log       Runtime log (connection, apply, schedule, restore, etc.)
```

The sample profiles shipped with the repository are in `profiles\`. They are copied to the output directory during the build and seeded into the user data directory on first run.

## Profile Format

Profiles are compatible with TranslucentTB `settings.json`, so existing TranslucentTB configurations can be imported directly. The app does not add private fields (`system_appearance` and `cursor_appearance` are extension sections).

```json
{
  "$schema": "https://TranslucentTB.github.io/settings.schema.json",
  "desktop_appearance": {
    "accent": "acrylic",
    "color": "#24273AFF",
    "show_peek": false,
    "show_line": true,
    "blur_radius": 9.0
  },
  "visible_window_appearance": { "...": "..." },
  "maximized_window_appearance": { "...": "..." },
  "start_opened_appearance": { "...": "..." },
  "battery_saver_appearance": { "...": "..." },
  "system_appearance": {
    "enabled": true,
    "apps_theme": "dark",
    "system_theme": "dark",
    "accent_color": "#8AADF4",
    "color_prevalence": true
  },
  "cursor_appearance": {
    "enabled": true,
    "scheme": "Catppuccin-Mocha-Dark-Cursors",
    "size": 3
  }
}
```

`system_appearance` fields:

| Field | Values | Description |
| --- | --- | --- |
| `enabled` | `true` / `false` | Whether this profile modifies the Windows system appearance |
| `apps_theme` | `dark` / `light` / `unchanged` | Apps light/dark mode |
| `system_theme` | `dark` / `light` / `unchanged` | System/taskbar light/dark mode |
| `accent_color` | `#RRGGBB` / `taskbar` / `unchanged` | System accent color; `taskbar` follows the current taskbar color |
| `color_prevalence` | `true` / `false` / `null` | Whether the accent appears on the taskbar/Start; `null` leaves it unchanged |

When a custom accent color is set, the app also disables Windows' **Automatically pick an accent color from my background** (`AutoColorization=0`) and writes `AccentPalette` in RGBA order, avoiding automatic color override or BGR byte-order issues. System accent and light/dark changes use non-blocking broadcasts, so profile switches usually return immediately.

`cursor_appearance` fields:

| Field | Values | Description |
| --- | --- | --- |
| `enabled` | `true` / `false` | Whether this profile changes the Windows mouse pointer |
| `scheme` | scheme name / `system` / `""` | Installed pointer scheme; `system` = Windows default; empty = do not change the scheme |
| `size` | `0`–`15` | Pointer size slider: `0` = do not change, `1`–`15` map to 32–256 px |

The scheme list comes from `HKCU\Control Panel\Cursors\Schemes`, so it reflects the pointer sets installed for the current user. If a profile references a scheme that is not installed on this PC, the app keeps the current pointer instead of failing. Size changes use the same live path as Windows Settings; on older builds that lack it, the new size applies after signing out.

## Architecture

```text
StatusBarTheme.exe (C# / WinUI 3, x64)
├─ MainWindow                 Fluent UI, profile management, schedule, startup
├─ Styles/FluentTheme.xaml    Fluent resources, status colors, common styles
├─ TaskbarEngine              Dedicated DispatcherQueue thread for injection and COM calls
│  ├─ XAML taskbar             ExplorerTAP.dll → ITaskbarAppearanceService
│  └─ Classic taskbar          SetWindowCompositionAttribute
├─ TaskbarStateEvaluator      Dynamic mode state machine
├─ ScheduleEvaluator          Fixed time / sunrise-sunset state machine
├─ SolarCalculator            NOAA sunrise/sunset algorithm
├─ SystemAppearanceService    Windows light/dark and accent registry
├─ CursorAppearanceService    Windows mouse pointer scheme and size
├─ AutostartService           HKCU Run startup
├─ TaskbarNative              Win32 / COM / window enumeration
├─ TrayIconService            H.NotifyIcon.WinUI tray and menu
├─ HotkeyService              RegisterHotKey + window subclassing
├─ LocalizationService        Runtime Chinese/English localization
└─ native\ExplorerTAP.dll     XAML Diagnostics TAP component
```

### WinUI 3 / Fluent Notes

- The main window uses `MicaBackdrop`, with a `DesktopAcrylicBackdrop` fallback on Windows 10.
- Light/dark follows Windows; WinUI `ThemeResource` refreshes when the system theme changes.
- The top **Profiles / Schedule / Settings** tabs and inner **Appearance / JSON** tabs use Fluent `TabView`.
- The profile list, editor, and schedule page use Fluent cards, inputs, toggles, and the system accent color.
- The tray icon is provided by `H.NotifyIcon.WinUI`; the menu uses `MenuFlyout` + `ICommand`.
- Close/minimize to tray, single instance, global hotkeys, and taskbar TAP injection keep their existing behavior.

### Windows 11 XAML Taskbar

Since Windows 11 22H2, the taskbar background is a XAML element and the old `SetWindowCompositionAttribute` no longer affects it. Status Bar Theme handles it as follows:

1. Detect whether Explorer has loaded `Taskbar.dll` and whether the taskbar contains a XAML island.
2. Copy `native\ExplorerTAP.dll` to `%TEMP%\StatusBarTheme`.
3. Inject it into Explorer through `InjectExplorerTAP` to initialize XAML Diagnostics.
4. Replace the taskbar background brush and divider visibility through the COM `ITaskbarAppearanceService` interface.
5. Call `RestoreAllTaskbarsToDefaultWhenProcessDies` so the taskbar recovers if the app crashes.

### Classic / Mixed Taskbar

If no XAML taskbar is detected, or TAP injection fails, the app falls back to `SetWindowCompositionAttribute` (Windows 10 and classic taskbars) and also handles `WorkerW` dividers and the Aero Peek button.

## Native Component and License

`native\ExplorerTAP.dll` comes from the open-source **TranslucentTB** 2026.4 project (GPLv3) and is used to replace the background brush through XAML Diagnostics on the Windows 11 XAML taskbar. See `native\NOTICE.md` for details.

This app does not use TranslucentTB.exe, its tray process, its `settings.json`, or its profile-switching logic. Because the DLL is GPLv3, the project as a whole is released under GPLv3; see the root `LICENSE.md`.

If you want to remove TranslucentTB code completely, the next step is to rebuild this TAP component with your own C++/WinRT project (or fork it); the `native` directory is the only part that needs replacing.

## Known Limitations

- This demo **does not implement** the Search open and Task View dynamic modes; profile fields are preserved and marked in the UI.
- Dynamic modes are currently **global**, so all monitors use the same appearance; per-monitor rules are not implemented yet.
- Window rules support class, title, process name, and `inactive`, but matching priority and z-order details are simpler than TranslucentTB.
- Pointer scheme names are machine-local: a profile moved to another PC keeps the name, and if that scheme is not installed the current pointer is left unchanged.
- Windows Insider builds may change the taskbar XAML structure and break TAP injection; restart Explorer and click **Reconnect**, or wait for an updated native component.
- Running as administrator may cause XAML Diagnostics connection failures; the app defaults to `asInvoker`, so run it as a normal user.
- Taskbar auto-hide, fullscreen apps, and other system states affect the visible result; the engine log records connection and apply results.
- **System appearance is a persistent user setting**: exiting only restores the default taskbar, not Windows light/dark or accent colors. To roll back, click **Restore system default**, which uses the first-run backup in `system-original.json`.
- Windows 11 accent colors involve registry values such as `AccentPalette`; some apps or the taskbar may still need an Explorer restart or sign-out to refresh fully. The UI provides a **Restart Explorer** button.
- Sunrise/sunset uses the system local time zone; if the latitude/longitude are in a different time zone, results will be off. Enter a local location.
- The UI supports Chinese / English; profile names, sample profile filenames, and JSON fields are user content and stay in their original language.
- This is a **WinUI 3 unpackaged** app with no MSIX package identity; startup still uses HKCU Run, and the data directory is still `%APPDATA%\StatusBarTheme`.
- Light/dark follows Windows; there is no forced in-app theme. Use the Windows appearance section of a profile or Windows Settings to change it.
- The tray icon is provided by `H.NotifyIcon.WinUI`; if Windows hides it in the overflow area, pin it in taskbar settings.
- The old WPF version is kept in `legacy/StatusBarTheme.Wpf` for reference and is not built; only the WinUI version in `src/StatusBarTheme` is maintained.

## Verified

Verified after the WinUI 3 migration:

- Windows 11 build 26300, `net10.0-windows10.0.19041.0` / WinUI 3 builds and starts successfully
- Taskbar type detected as `XAML / TAP`; `TAP service connected successfully`
- Acrylic profiles `#24273ACC` / `#EFF1F5CD` applied through TAP
- Light/dark follows the system: applying `Catppuccin Latte` switched Windows to Light and the WinUI UI updated; restoring `Catppuccin Macchiato` returned to Dark
- Mica / Acrylic backdrops, Fluent cards, TabView, and system accent display correctly
- The system title bar and minimize/maximize/close buttons follow light/dark; no more light title bar over dark content
- The exe, title bar, app header, and tray use the new circular Fluent icon; the crescent moon uses a vector arc path with no aliasing
- Window size and layout work at 125% DPI; DPI changes recalculate the window size
- Single instance: launching again brings up the existing window
- Close/minimize to tray: the window hides and the tray icon remains; launching again restores the window
- Global hotkey: `Ctrl+Alt+1` switches profiles successfully
- Profile list, appearance editor, JSON editor, Schedule page, ContentDialog, and ColorPicker open correctly
- Chinese/English switching: switching English/Chinese on the Settings page applies immediately; Profiles, Schedule, Settings, status bar, dialogs, and tray menu all update
- Default language follows the system; non-Chinese systems fall back to English
- Launch at startup: HKCU Run is written with the current exe and `--startup`
- Sunrise/sunset algorithm: Wuhan / Beijing / London / New York / Sydney results match local dates (original engine logic)
- Release build and publish output run independently; profile CRUD logic is inherited from the original engine
- Installer: silent upgrade test (0.0.1 → 0.0.2) detected and uninstalled the previous version, kept `%APPDATA%\StatusBarTheme`, and uninstalled cleanly

## Project Structure

```text
StatusBarTheme/
├─ README.md / README.zh-CN.md          English / Chinese README
├─ src/StatusBarTheme/
│  ├─ App.xaml(.cs)                     WinUI app entry point, single instance
│  ├─ MainWindow.xaml(.cs)              Fluent UI, profiles, schedule, startup
│  ├─ Models/
│  │  ├─ Profile.cs                     Profile file model
│  │  ├─ ThemeSettings.cs               Appearance/rules/dynamic mode models
│  │  └─ AppSettings.cs                 App settings + schedule settings
│  ├─ Services/
│  │  ├─ TaskbarEngine.cs               Taskbar engine (DispatcherQueue + COM + TAP)
│  │  ├─ TaskbarNative.cs               Win32 / COM / window enumeration
│  │  ├─ TaskbarStateEvaluator.cs       Dynamic mode state machine
│  │  ├─ ScheduleEvaluator.cs           Fixed time / sunrise-sunset state machine
│  │  ├─ SolarCalculator.cs             NOAA sunrise/sunset
│  │  ├─ SystemAppearanceService.cs     Windows light/dark and accent
│  │  ├─ CursorAppearanceService.cs     Windows mouse pointer scheme and size
│  │  ├─ AutostartService.cs            HKCU Run startup
│  │  ├─ ProfileStore.cs                Profile file management
│  │  ├─ ProfileDocument.cs             JSON parsing/templates/dynamic mode helpers
│  │  ├─ TrayIconService.cs             H.NotifyIcon.WinUI tray and menu
│  │  ├─ HotkeyService.cs               RegisterHotKey + window subclassing
│  │  ├─ LocalizationService.cs         Runtime Chinese/English localization
│  │  ├─ ColorUtil.cs                   #RRGGBBAA / Windows.UI.Color conversion
│  │  └─ AppPaths.cs / Log.cs
│  ├─ Converters/                       Bool→Visibility, Hex→Brush
│  ├─ Styles/FluentTheme.xaml           Fluent resources, status colors, common styles
│  └─ Assets/StatusBarTheme.ico / -256.png  App and UI icons
├─ design/                              Fluent icon preview and generator
├─ legacy/StatusBarTheme.Wpf/           Old WPF version (reference, not built)
├─ native/
│  ├─ ExplorerTAP.dll                   XAML taskbar TAP component
│  └─ NOTICE.md                         Third-party notices
├─ profiles/                            Sample profiles
├─ schema/settings.schema.json          Configuration schema
├─ installer/
│  ├─ StatusBarTheme.iss                Inno Setup installer script
│  └─ languages/ChineseSimplified.isl   Installer Chinese translation
├─ scripts/                             Build/run/publish/installer scripts
├─ artifacts/                           Self-contained publish staging (generated)
└─ dist/                                Installer output (generated)
```

## Roadmap

- Integrate `ShellViewCoordinator` for Search and Task View
- Per-monitor taskbar appearance
- More complete window-rule z-order and ignored-window handling
- More schedule periods (morning/afternoon/work/game) and holiday exceptions
- Profile naming, descriptions, thumbnails, and drag reordering
- Replace `native\ExplorerTAP.dll` with an in-house C++/WinRT TAP component
- More detailed startup/update/diagnostics UI
