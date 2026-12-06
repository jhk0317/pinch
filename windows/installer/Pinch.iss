; Pinch for Windows: the per-user installer (Inno Setup 6). Built by windows/tools/build-installer.ps1, which publishes
; the app to build/win/publish and runs:
;   ISCC.exe /DAppVersion=<version> /DNumericVersion=<a.b.c> /DPublishDir=<dir> /DOutputDir=<dir> windows\installer\Pinch.iss
; Installs to %LOCALAPPDATA%\Programs\Pinch without admin rights. Silent install or upgrade:
;   Pinch-<version>-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS
; Uninstall (Windows "Installed apps", or unins000.exe) first runs "Pinch.exe --uninstall-quiet": Pinch's hooks and
; status line out of every environment, open at login off, the data folder %LOCALAPPDATA%\Pinch removed, the settings
; backups kept. If the hooks can't come out of a settings file, the uninstall stops with nothing removed. Pinch's own
; "Uninstall Pinch…" has done that work already and starts this uninstaller with /FROMPINCH, which skips it.
; This file is UTF-8 with a BOM (the copyright sign and the Korean messages).

#ifndef AppVersion
  #error Pass /DAppVersion=<version> (windows/tools/build-installer.ps1 does)
#endif
#ifndef NumericVersion
  #define NumericVersion AppVersion
#endif
#ifndef PublishDir
  #define PublishDir "..\..\build\win\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\build\win\installer"
#endif

[Setup]
; The installer's identity in Windows ("Installed apps", upgrades). Never change it: a new AppId installs a second,
; separate Pinch next to the old one instead of upgrading it.
AppId={{B8AECFB3-1877-4352-A547-F64BAC70A216}
AppName=Pinch
AppVersion={#AppVersion}
AppVerName=Pinch {#AppVersion}
AppPublisher=Jinho Kim
AppPublisherURL=https://github.com/jhk0317/pinch
AppSupportURL=https://github.com/jhk0317/pinch/issues
AppUpdatesURL=https://github.com/jhk0317/pinch/releases
AppCopyright=© 2026 Jinho Kim. MIT License. Not affiliated with Anthropic.
VersionInfoVersion={#NumericVersion}
VersionInfoProductName=Pinch
; The binary versions take numbers only (a pre-release VERSION such as 0.5.0-beta.1 gives 0.5.0 here). The string
; ProductVersion, which Windows shows and Pinch's updater reads to check that a signed installer is the version the feed
; says (UpdateFeed.AcceptVersion), is VersionInfoProductTextVersion: VERSION as it is. CI checks it on every push.
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
VersionInfoCompany=Jinho Kim
VersionInfoCopyright=© 2026 Jinho Kim. MIT License. Not affiliated with Anthropic.
VersionInfoDescription=Pinch Setup
; Per user, no admin: %LOCALAPPDATA%\Programs\Pinch and the user's own Start menu.
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\Pinch
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DefaultGroupName=Pinch
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
; An upgrade closes the running Pinch (Restart Manager) and starts it again afterwards (Pinch registers for restart).
CloseApplications=yes
RestartApplications=yes
SetupIconFile=Pinch.ico
UninstallDisplayIcon={app}\Pinch.exe
UninstallDisplayName=Pinch
WizardStyle=modern
ShowLanguageDialog=no
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename=Pinch-{#AppVersion}-setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"

[CustomMessages]
en.RunPinch=Run Pinch
ko.RunPinch=Pinch 실행
en.HooksStayed=Pinch couldn't remove its hooks from %1; fix it and uninstall again.%n%n%2
ko.HooksStayed=Pinch가 %1에서 훅을 제거하지 못했습니다. 문제를 해결한 뒤 다시 제거해 주세요.%n%n%2
en.SomeSettingsFile=a Claude Code settings file
ko.SomeSettingsFile=Claude Code 설정 파일

[Files]
Source: "{#PublishDir}\*"; Excludes: "*.pdb"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Pinch"; Filename: "{app}\Pinch.exe"

[Run]
; "Run Pinch" on the last page, checked. --after-install: no "already running" message if the copy this upgrade closed
; has been started again already.
Filename: "{app}\Pinch.exe"; Parameters: "--after-install"; Description: "{cm:RunPinch}"; Flags: nowait postinstall skipifsilent

[Code]
{ Started by Pinch's own "Uninstall Pinch…" (unins000.exe /SILENT /FROMPINCH), which has done Pinch's part already. }
function StartedByPinch: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/FROMPINCH') = 0 then
      Result := True;
end;

{ Pinch's part of the uninstall, once the user has confirmed and before any file goes: "Pinch.exe --uninstall-quiet".
  Exit 1 means the hooks couldn't come out of a settings file (or a WSL distro didn't answer): nothing was removed, and
  neither is anything here (the hooks would point at a missing helper). Pinch wrote where it stopped (first line) and
  why (the rest) to the message file. }
procedure RunPinchUninstall;
var
  Exe, MessageFile, Place, Details: String;
  Lines: TArrayOfString;
  Code, I: Integer;
begin
  Exe := ExpandConstant('{app}\Pinch.exe');
  if not FileExists(Exe) then
  begin
    Log('No ' + Exe + ': nothing of Pinch''s own to remove');
    Exit;
  end;
  MessageFile := AddBackslash(GetTempDir) + 'pinch-uninstall-' + GetDateTimeString('yyyymmddhhnnss', #0, #0) + '.txt';
  DeleteFile(MessageFile);
  Log('Running ' + Exe + ' --uninstall-quiet');
  if not Exec(Exe, '--uninstall-quiet "' + MessageFile + '"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
  begin
    { Pinch can't run: the app goes, the data folder (with the helper the hooks run) stays. }
    Log('Could not run Pinch.exe: ' + SysErrorMessage(Code));
    Exit;
  end;
  Log('Pinch.exe --uninstall-quiet exit code ' + IntToStr(Code));
  if Code = 0 then
    Exit;
  Place := '';
  Details := '';
  if LoadStringsFromFile(MessageFile, Lines) and (GetArrayLength(Lines) > 0) then
  begin
    Place := Lines[0];
    if (Length(Place) > 0) and (Ord(Place[1]) = $FEFF) then
      Delete(Place, 1, 1);
    for I := 1 to GetArrayLength(Lines) - 1 do
    begin
      if Details <> '' then
        Details := Details + #13#10;
      Details := Details + Lines[I];
    end;
  end;
  DeleteFile(MessageFile);
  if Place = '' then
    Place := CustomMessage('SomeSettingsFile');
  SuppressibleMsgBox(FmtMessage(CustomMessage('HooksStayed'), [Place, Details]), mbCriticalError, MB_OK, IDOK);
  Abort;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if StartedByPinch then
      Log('Started by Pinch (/FROMPINCH): its hooks, login item and data folder are gone already')
    else
      RunPinchUninstall;
  end;
end;
