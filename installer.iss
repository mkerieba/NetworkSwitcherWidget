; Network Switcher Widget - Inno Setup installer script
; Compile with: "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer.iss

#define MyAppName "Network Switcher Widget"

; The version can be overridden from CI:  ISCC.exe /DMyAppVersion=1.2.3 installer.iss
#ifndef MyAppVersion
  #define MyAppVersion "1.11.0"
#endif

#define MyAppPublisher "Eng. Mohamed Khairy"
#define MyAppExeName "NetworkSwitcherWidget.exe"
#define MyAppId "{8A2C5F1E-3D4B-4E6A-9F7C-1B2A3D4E5F60}"

[Setup]
AppId={{#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={commonpf}\NetworkSwitcherWidget
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=installer
OutputBaseFilename=NetworkSwitcherWidget-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\{#MyAppExeName}
PrivilegesRequired=admin
SetupIconFile=logo.ico
ArchitecturesInstallIn64BitMode=x64compatible
ArchitecturesAllowed=x64compatible
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoCompany={#MyAppPublisher}
; The updater closes itself and the installer relaunches the new build
; explicitly (see [Code]). Never let Windows Restart Manager restart the app:
; it would do so without elevation and fail with error 740.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "arabic";  MessagesFile: "compiler:Languages\Arabic.isl"
Name: "french";  MessagesFile: "compiler:Languages\French.isl"
Name: "german";  MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "publish\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion
Source: "logo.ico"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\logo.ico"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; IconFilename: "{app}\logo.ico"; Tasks: desktopicon

[Code]
var
  HadPreviousInstall: Boolean;

function InitializeSetup(): Boolean;
var
  PrevVersion: String;
begin
  // Detect an in-place upgrade (any previously registered version), so a
  // silent install performed by the updater knows it must relaunch the app.
  HadPreviousInstall :=
    RegQueryStringValue(HKLM64,
      'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1',
      'DisplayVersion', PrevVersion) or
    RegQueryStringValue(HKLM,
      'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#MyAppId}_is1',
      'DisplayVersion', PrevVersion);
  Result := True;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ErrCode: Integer;
  AppPath: String;
  AutoLaunch: Boolean;
begin
  if CurStep = ssPostInstall then
  begin
    AppPath := ExpandConstant('{app}\{#MyAppExeName}');
    AutoLaunch :=
      (ExpandConstant('{param:AUTOLAUNCH|0}') = '1') or
      (WizardSilent and HadPreviousInstall);

    if AutoLaunch then
      // The installer is already elevated, so CreateProcess inherits the
      // administrator token and the app starts with no UAC prompt.
      Exec(AppPath, '', '', SW_SHOWNORMAL, ewNoWait, ErrCode)
    else if not WizardSilent then
      // Interactive install: launch elevated explicitly so the app does not
      // fail with error 740 after install.
      ShellExec('runas', AppPath, '', '', SW_SHOWNORMAL, ewNoWait, ErrCode);
  end;
end;