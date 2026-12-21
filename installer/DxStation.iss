; Installer di DxStation (Inno Setup 6.3 o successivo)
; Compilare con build.ps1, che passa AppDir e OutDir.

#define AppName "DxStation"
#define AppVer "2.3.0"
#ifndef AppDir
  #define AppDir "..\build\publish\DxStation\release_win-x64"
#endif
#ifndef OutDir
  #define OutDir "..\dist"
#endif

[Setup]
AppId={{5E0C9B47-82D1-4B6F-A3C5-71D9E84F2A60}
AppName={#AppName}
AppVersion={#AppVer}
AppVerName={#AppName} {#AppVer}
AppPublisher=DxStation
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#OutDir}
OutputBaseFilename=DxStation_setup
SetupIconFile=..\src\App\app.ico
UninstallDisplayIcon={app}\DxStation.exe
UninstallDisplayName={#AppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
CloseApplications=no
VersionInfoVersion={#AppVer}.0
VersionInfoDescription=Installazione di DxStation

[Languages]
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\DxStation.exe"
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\DxStation.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\DxStation.exe"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; dopo un aggiornamento chiesto dal programma, DxStation si riapre da solo
Filename: "{app}\DxStation.exe"; Flags: nowait runasoriginaluser; Check: AutoUpdate

[Code]
const
  OldKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B7A4D2E6-3C51-4F0A-9E8D-6A1F2C3B4D5E}_is1';

function AutoUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:AUTOUPDATE|0}') = '1';
end;

{ DxStation e il vecchio MyDxLog devono essere chiusi: durante un aggiornamento si aspetta che il programma finisca }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var i: Integer;
begin
  Result := '';
  for i := 1 to 60 do begin
    if not CheckForMutexes('DxStation.SingleInstance,MyDxLog.SingleInstance') then exit;
    if not AutoUpdate() and (i > 8) then break;
    Sleep(250);
  end;
  if ActiveLanguage() = 'italian' then Result := 'Chiudi DxStation (o MyDxLog) e riprova.' else Result := 'Close DxStation (or MyDxLog) and try again.';
end;

{ DxStation prende il posto di MyDxLog: il vecchio programma si disinstalla, i suoi dati restano dove sono }
procedure RemoveOld(Root: Integer);
var u: String; r: Integer;
begin
  if RegQueryStringValue(Root, OldKey, 'UninstallString', u) and (u <> '') then
    Exec(RemoveQuotes(u), '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, r);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DxStation');
end;

function WebView2Installed(): Boolean;
var v: String;
begin
  Result :=
    (RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0')) or
    (RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0')) or
    (RegQueryStringValue(HKCU, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', v) and (v <> '') and (v <> '0.0.0.0'));
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if IsAdminInstallMode() then RemoveOld(HKLM);
    RemoveOld(HKCU);
  end;
  if (CurStep = ssPostInstall) and (not WebView2Installed()) and (not WizardSilent()) then
    MsgBox('DxStation usa Microsoft Edge WebView2 Runtime, che su questo PC non risulta installato.' + #13#10 + #13#10 +
           'Scaricalo gratuitamente da:' + #13#10 + 'https://developer.microsoft.com/microsoft-edge/webview2/', mbInformation, MB_OK);
end;
