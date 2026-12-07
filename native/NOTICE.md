# Third-party notices

## ExplorerTAP.dll

`native/ExplorerTAP.dll` is the native TAP helper from the open-source
**TranslucentTB** project:

- Project: https://github.com/TranslucentTB/TranslucentTB
- Version: 2026.4.0.0 (built 2026-11-26)
- License: GPLv3 (see the repository root `LICENSE.md`)

On Windows 11 22H2 and later the taskbar is a XAML UI. Microsoft does not
provide a public API to restyle it; the supported-by-the-community approach is
to inject a small helper into `explorer.exe` through XAML Diagnostics and
replace the taskbar background brush. This DLL is that helper.

Status Bar Theme does **not** use TranslucentTB.exe, its settings file, its
tray icon, or its running process. The helper is loaded directly by the
standalone Status Bar Theme process and exposed through the
`ITaskbarAppearanceService` COM interface.

If you need a completely independent native engine with no TranslucentTB code,
the next step is to rebuild this helper from the upstream sources (or a fork)
with Visual Studio C++/WinRT and replace `native/ExplorerTAP.dll`. The rest of
this project is structured so that only this native component needs to change.
