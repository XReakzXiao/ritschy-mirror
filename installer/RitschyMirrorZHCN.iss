; ============================================================================
;  RitschyMirrorZHCN - Inno Setup installer
;  Offline Simplified-Chinese fork of RitschyMirror (upgraded from upstream 1.3.2).
;
;  Installation under the current user's LocalAppData, but Setup AND the app
;  require administrator elevation (UAC) per the 1.3.3 release requirement:
;    %LOCALAPPDATA%\Programs\RitschyMirrorZHCN
;  The application, templates and uninstaller live in one writable folder.
;  Installing or updating never overwrites an existing user configuration.
;
;  Build (Inno Setup 7 or 6):
;    "C:\Program Files\Inno Setup 7\ISCC.exe" RitschyMirrorZHCN.iss
; ============================================================================

#define MyAppName "RitschyMirrorZHCN"
#define MyAppVersion "1.3.3"
#define MyAppPublisher "RitschyMirrorZHCN Contributors"
#define MyAppExeName "RitschyMirrorZHCN.exe"
; Project root relative to this .iss file (it lives in installer\).
#define SrcDir SourcePath + ".."

[Setup]
; New product identity for the renamed fork; do not reuse the upstream AppId.
AppId={{DBBD96C3-4A74-42B3-9E01-A15D447029EE}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoCompany={#MyAppPublisher}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} 安装程序

DefaultDirName={localappdata}\Programs\{#MyAppName}
DisableProgramGroupPage=yes
DefaultGroupName={#MyAppName}
AllowNoIcons=yes

; Both Setup.exe and the installed application start elevated (UAC).
PrivilegesRequired=admin

; Self-contained win-x64 build only.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; Let Restart Manager close an old copy of this renamed app during upgrade.
CloseApplications=yes
RestartApplications=no

OutputDir={#SrcDir}\installer\out
OutputBaseFilename={#MyAppName}-Setup-{#MyAppVersion}
SetupIconFile={#SrcDir}\assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
LicenseFile={#SrcDir}\LICENSE
InfoBeforeFile={#SrcDir}\installer\OFFLINE_NOTICE.zh-CN.txt

; Show a clean Simplified-Chinese wizard without asking the user to pick a language.
ShowLanguageDialog=no
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "{cm:AutoStartProgram,{#MyAppName}}"; GroupDescription: "{cm:AutoStartProgramGroupDescription}"

[Files]
Source: "{#SrcDir}\publish\RitschyMirrorZHCN.exe"; DestDir: "{app}"; Flags: ignoreversion
; Only create the template if no config exists; updates keep the user's settings.
Source: "{#SrcDir}\installer\default_config\mirror_config.json"; DestDir: "{app}"; Flags: onlyifdoesntexist

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "RitschyMirrorZHCN 离线屏幕镜像工具"
Name: "{group}\{#MyAppName} 设置"; Filename: "{app}\{#MyAppExeName}"; Parameters: "--settings"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Per-user login autostart. Same HKCU Run entry managed by the app's Settings checkbox.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; \
  ValueName: "{#MyAppName}"; ValueData: """{app}\{#MyAppExeName}"""; Tasks: autostart; \
  Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Program-created config/settings/log and folder are removed on uninstall.
Type: filesandordirs; Name: "{app}"
