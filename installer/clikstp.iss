; CLIKSTP installer (Inno Setup 7; 6.3 or later also compiles it). Built by build-release.ps1, which stages the files first:
;   ISCC /DAppVersion=1.2.3 /DStageDir=..\artifacts\stage /DOutDir=..\artifacts clikstp.iss
;
; Per user, no administrator rights: the app goes in %LOCALAPPDATA%\Programs\CLIKSTP, and everything it touches
; (MSFS's exe.xml and Community folder, the Run key, %APPDATA%\CLIKSTP) belongs to the user who runs setup, so an
; elevated setup can't put them in the wrong profile. The sim work itself is done by the app:
; CLIKSTP.exe --setup-msfs / --remove-msfs (src\Clikstp.Config\MsfsSetup.cs), which the Start menu offers too, and
; --setup-xplane / --remove-xplane for the X-Plane 12 panel plugin (src\Clikstp.Config\XPlaneSetup.cs).
;
; Run again over an installed copy, setup offers to remove it first (program folder, MSFS add-ons, X-Plane plugin,
; exe.xml entry, and optionally the settings), or to update it in place.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef StageDir
  #define StageDir "..\artifacts\stage"
#endif
#ifndef OutDir
  #define OutDir "..\artifacts"
#endif

#define AppName "CLIKSTP"
#define AppExe "CLIKSTP.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

; The X-Plane plugin is in a release unless it was built with -NoXPlane.
#if DirExists(StageDir + "\xplane\CLIKSTP")
  #define XPlaneShipped "True"
#else
  #define XPlaneShipped "False"
#endif

[Setup]
; Never change AppId: it's how an update finds the copy it replaces.
AppId={{93AC2AA6-0CCA-44FA-BE5A-C47B411F1774}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=CLIKSTP
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
OutputDir={#OutDir}
OutputBaseFilename=CLIKSTP-{#AppVersion}-setup
SetupIconFile=..\src\Clikstp.App\icons\clikstp.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
; An update closes a running CLIKSTP (it's a tray app, so it may need forcing); the last page offers to start it again.
CloseApplications=force
RestartApplications=no

[Tasks]
Name: startwithsim; Description: "Start CLIKSTP when MSFS 2024 starts"; Check: WantsMsfsAddons
Name: xplaneplugin; Description: "Install the CLIKSTP panel plugin in X-Plane 12"; Check: XPlanePluginAvailable
Name: startwithwindows; Description: "Start CLIKSTP when I sign in to Windows"; Flags: unchecked
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; The add-on packages and plugin shipped with the app: always this version's, nothing left from an older one.
Type: filesandordirs; Name: "{app}\msfs"
Type: filesandordirs; Name: "{app}\xplane"

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{group}\Set up MSFS add-ons"; Filename: "{app}\{#AppExe}"; Parameters: "--setup-msfs"; Comment: "Install or update CLIKSTP's MSFS 2024 bridge and toolbar panel"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; The same value the tray menu's "Start with Windows" sets and reads (src\Clikstp.App\Tray\Autostart.cs).
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Flags: uninsdeletevalue; Tasks: startwithwindows

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start CLIKSTP"; Flags: postinstall nowait skipifsilent

[Code]
const
  SimRunningCode = 2;
  NoSimCode = 3;
  { Must match AppId above (without its doubled brace): where an installed copy registers its uninstaller. }
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{93AC2AA6-0CCA-44FA-BE5A-C47B411F1774}_is1';

var
  AddonsPage: TInputOptionWizardPage;
  AddonsDirPage: TInputDirWizardPage;

{ MSFS 2024 writes UserCfg.opt on its first start: Steam's copy, or the Microsoft Store / Xbox app's. }
function MsfsFound: Boolean;
begin
  Result := FileExists(ExpandConstant('{userappdata}\Microsoft Flight Simulator 2024\UserCfg.opt')) or
            FileExists(ExpandConstant('{localappdata}\Packages\Microsoft.Limitless_8wekyb3d8bbwe\LocalCache\UserCfg.opt'));
end;

procedure InitializeWizard;
var
  Note: String;
  Choice: Integer;
begin
  Note := 'CLIKSTP comes with two MSFS 2024 add-ons: the WASM bridge, which many aircraft''s knobs and buttons need, ' +
          'and the CLIKSTP toolbar panel.';
  if not MsfsFound then
    Note := Note + #13#10#13#10 + 'MSFS 2024 wasn''t found for this Windows user. If you fly it, start it once and close it, ' +
            'then use "Set up MSFS add-ons" in the Start menu (or run this setup again).';

  AddonsPage := CreateInputOptionPage(wpSelectDir, 'Microsoft Flight Simulator 2024',
    'Where should CLIKSTP''s MSFS add-ons go?', Note, True, False);
  AddonsPage.Add('In MSFS 2024''s Community folder (recommended)');
  AddonsPage.Add('In a folder I choose: I manage my add-ons with a program (such as MSFS Addons Linker)');
  AddonsPage.Add('Don''t install them: I fly X-Plane only, or I''ll install them myself');

  Choice := StrToIntDef(GetPreviousData('MsfsAddons', ''), -1);
  if (Choice < 0) or (Choice > 2) then
  begin
    if MsfsFound then Choice := 0 else Choice := 2;
  end;
  AddonsPage.SelectedValueIndex := Choice;

  AddonsDirPage := CreateInputDirPage(AddonsPage.ID, 'Microsoft Flight Simulator 2024',
    'Choose the folder for CLIKSTP''s MSFS add-ons',
    'Setup puts the bridge and panel packages in this folder, and updates them there. Point your add-on manager at it.',
    False, '');
  AddonsDirPage.Add('');
  AddonsDirPage.Values[0] := GetPreviousData('MsfsAddonsDir', ExpandConstant('{userdocs}\MSFS Addons\CLIKSTP'));
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = AddonsDirPage.ID) and (AddonsPage.SelectedValueIndex <> 1);
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'MsfsAddons', IntToStr(AddonsPage.SelectedValueIndex));
  SetPreviousData(PreviousDataKey, 'MsfsAddonsDir', AddonsDirPage.Values[0]);
end;

function WantsMsfsAddons: Boolean;
begin
  Result := AddonsPage.SelectedValueIndex <> 2;
end;

{ X-Plane 12's installer lists its installs in this file; the plugin is offered only when it's there. }
function XPlanePluginAvailable: Boolean;
begin
  Result := {#XPlaneShipped} and FileExists(ExpandConstant('{localappdata}\x-plane_install_12.txt'));
end;

{ A folder as one command-line argument. A trailing backslash would escape the closing quote, so it goes. }
function DirArg(Dir: String): String;
begin
  Dir := RemoveBackslashUnlessRoot(Dir);
  if Copy(Dir, Length(Dir), 1) = '\' then Dir := Dir + '.';
  Result := AddQuotes(Dir);
end;

function RunExe(const Exe, Params: String): Integer;
var
  Code: Integer;
begin
  if not Exec(Exe, Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := 1;
  Result := Code;
end;

function RunClikstp(const Params: String): Integer;
begin
  Result := RunExe(ExpandConstant('{app}\{#AppExe}'), Params);
end;

{ Runs a setup command of the app at Exe, asking to close the sim and retry while it runs (unless Silent).
  Returns the final exit code. }
function RunWithRetry(const Exe, Params, SimName: String; Silent: Boolean): Integer;
begin
  repeat
    Result := RunExe(Exe, Params);
    if (Result <> SimRunningCode) or Silent then break;
  until MsgBox(SimName + ' is running, so CLIKSTP''s files in it can''t be changed now.' + #13#10#13#10 +
               'Close it and click Retry, or click Cancel to skip this.', mbError, MB_RETRYCANCEL) <> IDRETRY;
end;

function SetupLog: String;
begin
  Result := ExpandConstant('{userappdata}\CLIKSTP\logs\setup.log');
end;

procedure SetUpMsfs;
var
  Params: String;
  Code: Integer;
begin
  if not WantsMsfsAddons then
  begin
    { Takes away add-ons an earlier install put in place, if any. }
    RunClikstp('--remove-msfs --quiet');
    exit;
  end;

  Params := '--setup-msfs --quiet';
  if WizardIsTaskSelected('startwithsim') then
    Params := Params + ' --start-with-sim'
  else
    Params := Params + ' --no-start-with-sim';
  if AddonsPage.SelectedValueIndex = 1 then
    Params := Params + ' --addons ' + DirArg(AddonsDirPage.Values[0])
  else
    Params := Params + ' --addons community';

  Code := RunWithRetry(ExpandConstant('{app}\{#AppExe}'), Params, 'Microsoft Flight Simulator 2024', WizardSilent);
  if Code = SimRunningCode then
  begin
    if not WizardSilent then
      MsgBox('The MSFS add-ons weren''t set up. Use "Set up MSFS add-ons" in the Start menu after closing the sim.',
             mbInformation, MB_OK);
    exit;
  end;

  if WizardSilent or (Code = 0) then exit;
  if Code = NoSimCode then
    MsgBox('MSFS 2024 wasn''t found for this Windows user, so its add-ons weren''t installed.' + #13#10#13#10 +
           'If you fly it: start it once, close it, then use "Set up MSFS add-ons" in the Start menu.',
           mbInformation, MB_OK)
  else
    MsgBox('Part of the MSFS add-on setup didn''t work. What happened is in ' + SetupLog + '.' + #13#10#13#10 +
           'You can try again with "Set up MSFS add-ons" in the Start menu.', mbError, MB_OK);
end;

procedure SetUpXPlane;
var
  Code: Integer;
begin
  if not (XPlanePluginAvailable and WizardIsTaskSelected('xplaneplugin')) then
  begin
    RunClikstp('--remove-xplane --quiet');   { an earlier install's plugin, if any }
    exit;
  end;
  Code := RunWithRetry(ExpandConstant('{app}\{#AppExe}'), '--setup-xplane --quiet', 'X-Plane', WizardSilent);
  if WizardSilent or (Code = 0) then exit;
  if Code = SimRunningCode then
    MsgBox('The X-Plane plugin wasn''t installed. Run this setup again after closing X-Plane.', mbInformation, MB_OK)
  else if Code <> NoSimCode then
    MsgBox('The X-Plane plugin couldn''t be installed. What happened is in ' + SetupLog + '.', mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    SetUpMsfs;
    SetUpXPlane;
  end;
end;

{ ---- run again over an installed copy ---- }

procedure StopClikstp;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM CLIKSTP.exe /IM ClikstpRecon.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
end;

{ Offers to remove an installed copy before installing: its add-ons (MSFS, X-Plane), exe.xml entry and program
  folder, and if asked the settings. No: setup updates it in place, as before. False quits setup. }
function InitializeSetup: Boolean;
var
  Uninstaller, Version, Location, OldExe: String;
  Answer, Code: Integer;
  DeleteSettings: Boolean;
begin
  Result := True;
  if WizardSilent then exit;
  if not RegQueryStringValue(HKCU, UninstallKey, 'UninstallString', Uninstaller) then exit;
  Uninstaller := RemoveQuotes(Uninstaller);
  if not FileExists(Uninstaller) then exit;
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Version) then Version := '';
  if not RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Location) then
    Location := ExtractFileDir(Uninstaller);

  Answer := MsgBox('CLIKSTP ' + Version + ' is already installed in ' + RemoveBackslash(Location) + '.' + #13#10#13#10 +
    'Remove it before installing? That deletes its program folder, its MSFS add-ons (from the Community folder or ' +
    'the folder you chose), its X-Plane plugin, and its start-with-MSFS entry.' + #13#10#13#10 +
    'Yes: remove it, then install' + #13#10 +
    'No: install over it (an update that keeps your choices)' + #13#10 +
    'Cancel: quit setup', mbConfirmation, MB_YESNOCANCEL);
  if Answer = IDCANCEL then
  begin
    Result := False;
    exit;
  end;
  if Answer <> IDYES then exit;

  DeleteSettings := MsgBox('Also delete your CLIKSTP settings, tools and logs?' + #13#10 +
    ExpandConstant('{userappdata}\CLIKSTP') + #13#10#13#10 +
    'Keep them to carry them over to the new install.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;

  StopClikstp;
  { The installed app takes its add-ons away (it knows where it put them), asking to close a running sim. }
  OldExe := AddBackslash(Location) + '{#AppExe}';
  if FileExists(OldExe) then
  begin
    RunWithRetry(OldExe, '--remove-msfs --quiet', 'Microsoft Flight Simulator 2024', False);
    RunWithRetry(OldExe, '--remove-xplane --quiet', 'X-Plane', False);
  end;

  { Then its own uninstaller, quietly: files, shortcuts, Start with Windows. }
  if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
  begin
    MsgBox('The installed copy couldn''t be removed (code ' + IntToStr(Code) + '). Setup will install over it.', mbError, MB_OK);
    exit;
  end;

  { Anything left in its folder (files it wrote after install). Only a folder named CLIKSTP: never a folder like
    D:\Games that someone installed straight into. }
  if DirExists(Location) and (CompareText(ExtractFileName(RemoveBackslash(Location)), '{#AppName}') = 0) then
    DelTree(RemoveBackslash(Location), True, True, True);

  if DeleteSettings then
    DelTree(ExpandConstant('{userappdata}\CLIKSTP'), True, True, True);
end;

{ ---- uninstall ---- }


procedure RemoveAddons;
begin
  RunWithRetry(ExpandConstant('{app}\{#AppExe}'), '--remove-msfs --quiet', 'Microsoft Flight Simulator 2024', UninstallSilent);
  RunWithRetry(ExpandConstant('{app}\{#AppExe}'), '--remove-xplane --quiet', 'X-Plane', UninstallSilent);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    StopClikstp;
    RemoveAddons;
    { "Start with Windows", whether setup or the tray menu turned it on. }
    if RegQueryStringValue(HKCU, '{#RunKey}', '{#AppName}', Value) and
       (Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0) then
      RegDeleteValue(HKCU, '{#RunKey}', '{#AppName}');
  end;

  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
    { A line can't start with #13#10 here: the preprocessor would take it for one of its directives. }
    if MsgBox('Also delete your CLIKSTP settings, tools and logs?' + #13#10 + ExpandConstant('{userappdata}\CLIKSTP') + #13#10#13#10 +
              'Keep them if you''ll install CLIKSTP again.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\CLIKSTP'), True, True, True);
end;
