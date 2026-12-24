; The Windows installer. Built by .github/workflows/downloads.yml, which lays the
; published programs out in the Source folder first:
;   App  Companion  DataManager  Phone  Server
;
; Installs for one user and needs no administrator. ADA Setup, which opens at the
; end, does everything that involves a choice.

#ifndef Version
  #define Version "0.1.0"
#endif
#ifndef Source
  #define Source "..\..\dist"
#endif

#define SetupProgram "{app}\DataManager\ADA-MKII-DataManager.exe"

[Setup]
AppId={{7B0E7C0B-6C9B-4E0B-9C57-3D1C5A0E2F41}
AppName=ADA
AppVersion={#Version}
AppPublisher=Travis Wylie
AppPublisherURL=https://github.com/Justiphi/ADA-MKII
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\ADA
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputBaseFilename=ADA-Setup
Compression=lzma2/max
SolidCompression=yes
; The programs share most of the .NET runtime. A window this wide stores it once.
LZMADictionarySize=262144
LZMAUseSeparateProcess=yes
WizardStyle=modern
UninstallDisplayName=ADA
UninstallDisplayIcon={app}\App\ADA-MKII-UI.exe
; ADA's own programs are stopped by PrepareToInstall below.
CloseApplications=no

[InstallDelete]
; An update must not leave behind files that the new version no longer has.
Type: filesandordirs; Name: "{app}\App"
Type: filesandordirs; Name: "{app}\Companion"
Type: filesandordirs; Name: "{app}\DataManager"
Type: filesandordirs; Name: "{app}\Phone"
Type: filesandordirs; Name: "{app}\Server"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\ADA"; Filename: "{app}\App\ADA-MKII-UI.exe"
Name: "{autoprograms}\ADA Setup"; Filename: "{#SetupProgram}"; Parameters: "--setup"
Name: "{autoprograms}\ADA accounts"; Filename: "{#SetupProgram}"
Name: "{autoprograms}\ADA companion"; Filename: "{app}\Companion\ADA-MKII-Companion.exe"

[Registry]
; The programs themselves write these. Listed so that uninstalling removes them.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "ADA server"; Flags: uninsdeletevalue dontcreatekey
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "ADA companion"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{#SetupProgram}"; Parameters: "--setup"; Description: "Set up ADA"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{#SetupProgram}"; Parameters: "--stop"; RunOnceId: "StopAda"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Installed: String;
  ExitCode: Integer;
begin
  Result := '';
  Installed := ExpandConstant('{#SetupProgram}');

  if FileExists(Installed) then
    if not Exec(Installed, '--stop', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
      Result := 'ADA is still running and could not be stopped. Restart this PC, then run the installer again.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    MsgBox('ADA is removed. Your conversations, notes and settings are still on this PC, in case you install her again.'
      + #13#10#13#10 + 'To delete those too, see deploy/PC-AND-PHONE.md.', mbInformation, MB_OK);
end;
