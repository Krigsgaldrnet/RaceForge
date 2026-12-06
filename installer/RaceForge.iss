; RaceForge Studio installer (Inno Setup 6). Build it with installer\build-installer.ps1.
; Installs for the current user only, into %LOCALAPPDATA%\Programs\RaceForge Studio, so no admin rights are
; needed and the in-app Update button can write over the files.
; Optional WoW folder page: retail World of Warcraft or the user's own client, or Skip. The choice is handed to
; the app through installer-wow-folder.txt in its data folder, which the app reads once on its next start.
; Silent installs take /WOWFOLDER="C:\path" or /SKIPWOW.

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\win-x64"
#endif
#define AppName "RaceForge Studio"
#define AppExe "RaceForge.Studio.exe"

[Setup]
AppId={{6F1C5E2A-8B4D-4C3E-9A71-2D5B0E7F4A19}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=ilusixn
AppPublisherURL=https://github.com/ilusixn/RaceForge
AppSupportURL=https://discord.gg/CkV2EYxfMj
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Honor /DIR= even when an older copy is registered under AppId. In-app Update passes the folder the
; running exe is in (which may be on another drive). The default yes ignored /DIR and wrote to the
; previous folder, then the script restarted the old exe.
UsePreviousAppDir=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
SetupIconFile=..\src\RaceForge.Studio\Assets\raceforge.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
OutputDir=..\artifacts
OutputBaseFilename=RaceForge-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

[Code]
var
  WowPage: TInputDirWizardPage;
  SkipButton: TNewButton;
  SkipWow: Boolean;

{ The app's data folder: the same rule as AppPaths.Root in the app (RACEFORGE_APPDATA wins, for tests). }
function DataFolder(): String;
begin
  Result := GetEnv('RACEFORGE_APPDATA');
  if Result = '' then
    Result := ExpandConstant('{localappdata}\RaceForgeStudio');
end;

{ A retail install keeps .build.info in its top folder; people often pick _retail_ inside it, so step up. }
function NormalizeWow(Path: String): String;
begin
  Result := RemoveBackslashUnlessRoot(Trim(Path));
  if (Result <> '') and not FileExists(AddBackslash(Result) + '.build.info')
     and FileExists(AddBackslash(ExtractFileDir(Result)) + '.build.info') then
    Result := ExtractFileDir(Result);
end;

function LooksLikeWow(Path: String): Boolean;
var
  Dir: String;
begin
  Dir := AddBackslash(Path);
  Result := FileExists(Dir + '.build.info') or FileExists(Dir + 'Wow.exe') or FileExists(Dir + 'Ascension.exe')
    or FileExists(Dir + 'CoACustomRace.exe') or FileExists(Dir + 'CoA64.exe') or DirExists(Dir + 'Data');
end;

function DefaultWow(): String;
begin
  Result := '';
  if FileExists(ExpandConstant('{commonpf32}\World of Warcraft\.build.info')) then
    Result := ExpandConstant('{commonpf32}\World of Warcraft')
  else if FileExists(ExpandConstant('{commonpf64}\World of Warcraft\.build.info')) then
    Result := ExpandConstant('{commonpf64}\World of Warcraft');
end;

procedure SkipClick(Sender: TObject);
begin
  SkipWow := True;
  WizardForm.NextButton.OnClick(WizardForm.NextButton);
end;

procedure InitializeWizard();
begin
  SkipWow := WizardSilent() and (ExpandConstant('{param:WOWFOLDER|}') = '');
  if ExpandConstant('{param:SKIPWOW|0}') <> '0' then
    SkipWow := True;
  WowPage := CreateInputDirPage(wpSelectTasks,
    'Your World of Warcraft folder',
    'Where should RaceForge Studio read game models and textures from?',
    'Pick your retail World of Warcraft folder (the one the Battle.net launcher installed), or the folder of your own client ' +
    '(3.3.5a, Ascension, CoA, or another private server client).' + #13#10#13#10 +
    'You do not need to do this now: press Skip and set it later in the app under Settings.',
    False, '');
  WowPage.Add('WoW folder (retail or your own client):');
  WowPage.Values[0] := ExpandConstant('{param:WOWFOLDER|' + DefaultWow() + '}');

  SkipButton := TNewButton.Create(WowPage);
  SkipButton.Parent := WowPage.Surface;
  SkipButton.Caption := 'Skip';
  SkipButton.Width := ScaleX(90);
  SkipButton.Height := WizardForm.NextButton.Height;
  SkipButton.Top := WowPage.Edits[0].Top + WowPage.Edits[0].Height + ScaleY(16);
  SkipButton.Left := WowPage.Edits[0].Left;
  SkipButton.OnClick := @SkipClick;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  { Coming back to the page undoes an earlier Skip; silent installs keep what the command line said. }
  if (CurPageID = WowPage.ID) and not WizardSilent() then
    SkipWow := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Path: String;
begin
  Result := True;
  if (CurPageID <> WowPage.ID) or SkipWow then
    exit;
  Path := NormalizeWow(WowPage.Values[0]);
  if Path = '' then
  begin
    SkipWow := True;
    exit;
  end;
  if not DirExists(Path) then
  begin
    MsgBox('That folder does not exist. Pick another one, or press Skip.', mbError, MB_OK);
    Result := False;
  end
  else if not LooksLikeWow(Path) then
    Result := MsgBox('No WoW game files were found in' + #13#10 + Path + #13#10#13#10 +
      'Use this folder anyway?', mbConfirmation, MB_YESNO) = IDYES;
  if Result then
    WowPage.Values[0] := Path;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := MemoDirInfo + NewLine + NewLine;
  if MemoTasksInfo <> '' then
    Result := Result + MemoTasksInfo + NewLine + NewLine;
  Result := Result + 'WoW folder:' + NewLine + Space;
  if SkipWow or (Trim(WowPage.Values[0]) = '') then
    Result := Result + 'skipped (set it later in Settings)'
  else
    Result := Result + WowPage.Values[0];
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Lines: TArrayOfString;
begin
  if (CurStep <> ssPostInstall) or SkipWow or (Trim(WowPage.Values[0]) = '') then
    exit;
  ForceDirectories(DataFolder());
  SetArrayLength(Lines, 1);
  Lines[0] := NormalizeWow(WowPage.Values[0]);
  SaveStringsToUTF8File(AddBackslash(DataFolder()) + 'installer-wow-folder.txt', Lines, False);
end;
