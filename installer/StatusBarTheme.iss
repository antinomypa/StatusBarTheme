; Status Bar Theme - per-user installer (Inno Setup 6.3+)
;
; Build with: scripts\installer.ps1
; The script publishes a self-contained x64 build to artifacts\app first.

#define MyAppName "Status Bar Theme"
#define MyAppPublisher "Antinomy"
#define MyAppExeName "StatusBarTheme.exe"
#define MyAppId "{{D559E315-5398-497E-9FC6-064BF47BB9BD}"

#ifndef MyAppVersion
  #define MyAppVersion "0.3.0"
#endif

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\StatusBarTheme
DefaultGroupName={#MyAppName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
CloseApplications=no
RestartApplications=no
AllowNoIcons=yes
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=StatusBarTheme-Setup-{#MyAppVersion}-x64
SetupIconFile=..\design\StatusBarTheme.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
LicenseFile=..\LICENSE.md
UsePreviousAppDir=no
UsePreviousTasks=no
SetupLogging=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "languages\ChineseSimplified.isl"

[CustomMessages]
en.PreviousVersionDetected=An existing installation was detected. It will be uninstalled first; your profiles and settings will be kept.
zh.PreviousVersionDetected=检测到已安装的旧版本，将先卸载旧版（保留配置档和设置），然后安装新版本。
en.UninstallOldFailed=Could not uninstall the previous version. Please uninstall it from Windows Settings, then run this installer again.
zh.UninstallOldFailed=无法卸载旧版本。请在 Windows 设置中手动卸载旧版本，然后重新运行安装程序。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.zh-CN.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[Registry]
; The app writes this value itself when the user enables launch at startup.
; Register it for removal on uninstall without creating it during setup.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "StatusBarTheme"; Flags: uninsdeletevalue

[Code]
const
  UninstallKey =
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{D559E315-5398-497E-9FC6-064BF47BB9BD}_is1';

var
  PreviousVersion: String;

function GetPreviousUninstallString(): String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU, UninstallKey, 'UninstallString', Value) then
    Result := Value
  else if RegQueryStringValue(HKLM, UninstallKey, 'UninstallString', Value) then
    Result := Value;
end;

function GetPreviousVersion(): String;
var
  Value: String;
begin
  Result := '';
  if RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Value) then
    Result := Value
  else if RegQueryStringValue(HKLM, UninstallKey, 'DisplayVersion', Value) then
    Result := Value;
end;

procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  { A forced stop is safe: the taskbar TAP component restores the default
    appearance when the process dies, and all settings are already on disk. }
  Exec(
    ExpandConstant('{sys}\taskkill.exe'),
    '/F /IM StatusBarTheme.exe',
    '',
    SW_HIDE,
    ewWaitUntilTerminated,
    ResultCode);
  Sleep(500);
end;

function WaitForPreviousUninstall(const UninstallExe: String): Boolean;
var
  Attempts: Integer;
begin
  Attempts := 0;
  while (Attempts < 480)
    and (FileExists(UninstallExe)
      or RegKeyExists(HKCU, UninstallKey)
      or RegKeyExists(HKLM, UninstallKey)) do
  begin
    Sleep(250);
    Attempts := Attempts + 1;
  end;

  { The uninstall registry key is removed at the end of a successful
    uninstall, so it is the reliable signal that the old version is gone. }
  Result := not RegKeyExists(HKCU, UninstallKey)
    and not RegKeyExists(HKLM, UninstallKey);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  UninstallString: String;
  UninstallExe: String;
  ResultCode: Integer;
begin
  Result := '';
  NeedsRestart := False;

  { Always close a running copy first, including one started from the old
    portable publish folder that has no uninstall entry. }
  StopRunningApp;

  UninstallString := GetPreviousUninstallString();
  if UninstallString = '' then
  begin
    Log('No previous installation found.');
    Exit;
  end;

  PreviousVersion := GetPreviousVersion();
  Log('Previous installation found: ' + PreviousVersion + ' (' + UninstallString + ')');

  if not WizardSilent then
    MsgBox(
      ExpandConstant('{cm:PreviousVersionDetected}') + #13#10 + PreviousVersion,
      mbInformation,
      MB_OK);

  UninstallExe := RemoveQuotes(UninstallString);
  if not FileExists(UninstallExe) then
  begin
    Log('Previous uninstaller not found: ' + UninstallExe);
    Result := ExpandConstant('{cm:UninstallOldFailed}');
    Exit;
  end;

  Log('Running previous uninstaller: ' + UninstallExe);
  if not Exec(
      UninstallExe,
      '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART',
      '',
      SW_HIDE,
      ewWaitUntilTerminated,
      ResultCode) then
  begin
    Log('Failed to start the previous uninstaller.');
    Result := ExpandConstant('{cm:UninstallOldFailed}');
    Exit;
  end;

  Log('Previous uninstaller exit code: ' + IntToStr(ResultCode));

  if not WaitForPreviousUninstall(UninstallExe) then
  begin
    Log('Timed out waiting for the previous uninstaller to finish.');
    Result := ExpandConstant('{cm:UninstallOldFailed}');
    Exit;
  end;

  Log('Previous version uninstalled. User data in %APPDATA%\StatusBarTheme is kept.');
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp;
  Result := True;
end;
