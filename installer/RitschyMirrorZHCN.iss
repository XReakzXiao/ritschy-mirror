; ============================================================================
;  RitschyMirrorZHCN - Inno Setup installer (1.3.4)
;  Offline Simplified-Chinese fork of RitschyMirror.
;
;  1.3.4:
;   * The installer EXE itself requests administrator rights (auto UAC).
;   * The install location stays %LOCALAPPDATA%\Programs\RitschyMirrorZHCN so
;     1.3.3 installs upgrade in place and keep mirror_config.json / app_settings.json.
;   * Logon autostart is a Task Scheduler task (HighestAvailable), not a Run key.
;     The installed app updates/removes it through its hidden helper mode.
;   * The post-install launch is handled by an elevated helper inside the app EXE.
;     It waits for this Setup process to exit completely, then starts the real app.
;     It uses runascurrentuser so it inherits Setup's elevated token (the old
;     postinstall default runasoriginaluser caused the access/permission error).
;
;  Build (Inno Setup 7 or 6, elevated not required to compile):
;    "C:\Program Files\Inno Setup 7\ISCC.exe" RitschyMirrorZHCN.iss
; ============================================================================

#define MyAppName "RitschyMirrorZHCN"
#define MyAppVersion "1.3.4"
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

; 1.3.4: the Setup EXE asks for elevation when double-clicked.
; Keep the per-user install folder for transparent 1.3.3 -> 1.3.4 upgrades.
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

[Run]
; Silent elevated helper mode: create the logon Task Scheduler entry when the
; "autostart" task is selected, or remove it (and the legacy Run value) when not.
; It only updates the task and exits immediately; it creates no UI.
Filename: "{app}\{#MyAppExeName}"; Parameters: "--update-login-autostart {code:GetAutostartDesired}"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; StatusMsg: "正在配置登录自启动（任务计划）…"
; The executable passed here is the same elevated app EXE in a hidden helper mode.
; It waits for this Setup PID to finish, then starts the real app. The explicit
; runascurrentuser overrides Inno's postinstall default (runasoriginaluser).
Filename: "{app}\{#MyAppExeName}"; Parameters: "--launch-after-install {code:GetSetupPid}"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent runascurrentuser

[UninstallRun]
; Remove the logon task before the uninstaller deletes the executable/folder.
Filename: "{app}\{#MyAppExeName}"; Parameters: "--unregister-login-autostart"; WorkingDir: "{app}"; Flags: runhidden waituntilterminated; RunOnceId: "RemoveLoginAutostartTask"

[UninstallDelete]
; Program-created config/settings/log and folder are removed on uninstall.
Type: filesandordirs; Name: "{app}"

[Code]
function GetCurrentProcessId: Cardinal; external 'GetCurrentProcessId@kernel32.dll stdcall';

function GetAutostartDesired(Param: String): String;
begin
  if WizardIsTaskSelected('autostart') then
    Result := '1'
  else
    Result := '0';
end;

function GetSetupPid(Param: String): String;
begin
  Result := IntToStr(GetCurrentProcessId);
end;
