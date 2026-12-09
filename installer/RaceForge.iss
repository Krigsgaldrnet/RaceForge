; RaceForge Studio installer (Inno Setup 6). Build it with installer\build-installer.ps1.
; Installs for the current user only, into %LOCALAPPDATA%\Programs\RaceForge Studio, so no admin rights are
; needed and the in-app Update button can write over the files.
; Optional WoW folder page: retail World of Warcraft or the user's own client, or Skip. The choice is handed to
; the app through installer-wow-folder.txt in its data folder, which the app reads once on its next start.
; Silent installs take /WOWFOLDER="C:\path" or /SKIPWOW, and /LANG=fr (or another [Languages] name) to set the language.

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
; Language dialog at the start. The pick also sets the app's language (installer-language.txt), except on
; silent installs without /LANG=, so an in-app Update keeps the language the user already chose.
ShowLanguageDialog=yes
UsePreviousLanguage=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "ptBR"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "sv"; MessagesFile: "compiler:Languages\Swedish.isl"
Name: "nb"; MessagesFile: "compiler:Languages\Norwegian.isl"
Name: "da"; MessagesFile: "compiler:Languages\Danish.isl"
; Inno Setup has no Chinese messages file: the setup pages stay English, the app itself is in Chinese.
Name: "zh"; MessagesFile: "compiler:Default.isl"
Name: "ja"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "ar"; MessagesFile: "compiler:Languages\Arabic.isl"

[LangOptions]
zh.LanguageName=中文
zh.LanguageID=$0804

[CustomMessages]
WowTitle=Your World of Warcraft folder
WowSub=Where should RaceForge Studio read game models and textures from?
WowText=Pick your retail World of Warcraft folder (the one the Battle.net launcher installed), or the folder of your own client (3.3.5a, Ascension, CoA, or another private server client).
WowLater=You do not need to do this now: press Skip and set it later in the app under Settings.
WowLabel=WoW folder (retail or your own client):
WowSkip=Skip
fr.WowTitle=Votre dossier World of Warcraft
fr.WowSub=Où RaceForge Studio doit-il lire les modèles et textures du jeu ?
fr.WowText=Choisissez votre dossier World of Warcraft retail (celui installé par le launcher Battle.net), ou le dossier de votre propre client (3.3.5a, Ascension, CoA ou un autre client de serveur privé).
fr.WowLater=Inutile de le faire maintenant : appuyez sur Passer et réglez-le plus tard dans l'application, sous Paramètres.
fr.WowLabel=Dossier WoW (retail ou votre propre client) :
fr.WowSkip=Passer
de.WowTitle=Dein World-of-Warcraft-Ordner
de.WowSub=Woher soll RaceForge Studio Spielmodelle und Texturen lesen?
de.WowText=Wähle deinen Retail-World-of-Warcraft-Ordner (den der Battle.net-Launcher installiert hat) oder den Ordner deines eigenen Clients (3.3.5a, Ascension, CoA oder ein anderer Privatserver-Client).
de.WowLater=Das muss nicht jetzt sein: Drücke Überspringen und lege ihn später in der App unter Einstellungen fest.
de.WowLabel=WoW-Ordner (Retail oder eigener Client):
de.WowSkip=Überspringen
es.WowTitle=Tu carpeta de World of Warcraft
es.WowSub=¿De dónde debe leer RaceForge Studio los modelos y texturas del juego?
es.WowText=Elige tu carpeta de World of Warcraft retail (la que instaló el launcher de Battle.net) o la carpeta de tu propio cliente (3.3.5a, Ascension, CoA u otro cliente de servidor privado).
es.WowLater=No hace falta hacerlo ahora: pulsa Omitir y configúralo luego en la aplicación, en Ajustes.
es.WowLabel=Carpeta de WoW (retail o tu propio cliente):
es.WowSkip=Omitir
it.WowTitle=La tua cartella di World of Warcraft
it.WowSub=Da dove deve leggere RaceForge Studio i modelli e le texture del gioco?
it.WowText=Scegli la cartella di World of Warcraft retail (quella installata dal launcher Battle.net) o la cartella del tuo client (3.3.5a, Ascension, CoA o un altro client di server privato).
it.WowLater=Non serve farlo ora: premi Salta e impostala più tardi nell'app, in Impostazioni.
it.WowLabel=Cartella di WoW (retail o il tuo client):
it.WowSkip=Salta
ptBR.WowTitle=Sua pasta do World of Warcraft
ptBR.WowSub=De onde o RaceForge Studio deve ler os modelos e texturas do jogo?
ptBR.WowText=Escolha sua pasta do World of Warcraft retail (a que o launcher da Battle.net instalou) ou a pasta do seu próprio cliente (3.3.5a, Ascension, CoA ou outro cliente de servidor privado).
ptBR.WowLater=Não precisa fazer isso agora: clique em Pular e defina depois no app, em Configurações.
ptBR.WowLabel=Pasta do WoW (retail ou seu próprio cliente):
ptBR.WowSkip=Pular
ru.WowTitle=Ваша папка World of Warcraft
ru.WowSub=Откуда RaceForge Studio будет читать модели и текстуры игры?
ru.WowText=Выберите папку retail World of Warcraft (установленную лаунчером Battle.net) или папку своего клиента (3.3.5a, Ascension, CoA или другого клиента частного сервера).
ru.WowLater=Это можно сделать позже: нажмите «Пропустить» и укажите папку в приложении в разделе «Настройки».
ru.WowLabel=Папка WoW (retail или свой клиент):
ru.WowSkip=Пропустить
uk.WowTitle=Ваша тека World of Warcraft
uk.WowSub=Звідки RaceForge Studio читатиме моделі та текстури гри?
uk.WowText=Виберіть теку retail World of Warcraft (встановлену лаунчером Battle.net) або теку власного клієнта (3.3.5a, Ascension, CoA чи іншого клієнта приватного сервера).
uk.WowLater=Це можна зробити пізніше: натисніть «Пропустити» і вкажіть теку в застосунку в розділі «Налаштування».
uk.WowLabel=Тека WoW (retail або власний клієнт):
uk.WowSkip=Пропустити
sv.WowTitle=Din World of Warcraft-mapp
sv.WowSub=Varifrån ska RaceForge Studio läsa spelets modeller och texturer?
sv.WowText=Välj din retail-mapp för World of Warcraft (den Battle.net-startprogrammet installerade) eller mappen för din egen klient (3.3.5a, Ascension, CoA eller en annan privat serverklient).
sv.WowLater=Du behöver inte göra detta nu: tryck Hoppa över och ställ in det senare i appen under Inställningar.
sv.WowLabel=WoW-mapp (retail eller egen klient):
sv.WowSkip=Hoppa över
nb.WowTitle=World of Warcraft-mappen din
nb.WowSub=Hvor skal RaceForge Studio lese spillets modeller og teksturer fra?
nb.WowText=Velg retail-mappen for World of Warcraft (den Battle.net-oppstarteren installerte), eller mappen til din egen klient (3.3.5a, Ascension, CoA eller en annen privat serverklient).
nb.WowLater=Du trenger ikke gjøre dette nå: trykk Hopp over og angi det senere i appen under Innstillinger.
nb.WowLabel=WoW-mappe (retail eller egen klient):
nb.WowSkip=Hopp over
da.WowTitle=Din World of Warcraft-mappe
da.WowSub=Hvor skal RaceForge Studio læse spillets modeller og teksturer fra?
da.WowText=Vælg din retail-mappe til World of Warcraft (den Battle.net-starteren installerede), eller mappen til din egen klient (3.3.5a, Ascension, CoA eller en anden privat serverklient).
da.WowLater=Du behøver ikke gøre det nu: tryk Spring over, og angiv den senere i appen under Indstillinger.
da.WowLabel=WoW-mappe (retail eller egen klient):
da.WowSkip=Spring over
ja.WowTitle=World of Warcraft のフォルダー
ja.WowSub=RaceForge Studio はどこからゲームのモデルとテクスチャを読み込みますか？
ja.WowText=リテール版 World of Warcraft のフォルダー（Battle.net ランチャーがインストールしたもの）、または自分のクライアント（3.3.5a、Ascension、CoA、その他のプライベートサーバー用クライアント）のフォルダーを選んでください。
ja.WowLater=今すぐでなくても構いません。スキップを押して、あとでアプリの設定で指定できます。
ja.WowLabel=WoW フォルダー（リテールまたは自分のクライアント）:
ja.WowSkip=スキップ
ar.WowTitle=مجلد World of Warcraft الخاص بك
ar.WowSub=من أين يقرأ RaceForge Studio نماذج اللعبة وأنسجتها؟
ar.WowText=اختر مجلد World of Warcraft الرسمي (الذي ثبّته مشغّل Battle.net)، أو مجلد عميلك الخاص (3.3.5a أو Ascension أو CoA أو عميل خادم خاص آخر).
ar.WowLater=لا داعي لذلك الآن: اضغط تخطٍّ واضبطه لاحقًا في التطبيق ضمن الإعدادات.
ar.WowLabel=مجلد WoW (الرسمي أو عميلك الخاص):
ar.WowSkip=تخطٍّ

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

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
    CustomMessage('WowTitle'), CustomMessage('WowSub'),
    CustomMessage('WowText') + #13#10#13#10 + CustomMessage('WowLater'),
    False, '');
  WowPage.Add(CustomMessage('WowLabel'));
  WowPage.Values[0] := ExpandConstant('{param:WOWFOLDER|' + DefaultWow() + '}');

  SkipButton := TNewButton.Create(WowPage);
  SkipButton.Parent := WowPage.Surface;
  SkipButton.Caption := CustomMessage('WowSkip');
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

{ The app's code for the installer language: the names above match the app's codes, except pt-BR. }
function AppLanguage(): String;
begin
  Result := ActiveLanguage();
  if Result = 'ptBR' then
    Result := 'pt-BR';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Lines: TArrayOfString;
begin
  if CurStep <> ssPostInstall then
    exit;
  SetArrayLength(Lines, 1);
  if not WizardSilent() or (ExpandConstant('{param:LANG|}') <> '') then
  begin
    ForceDirectories(DataFolder());
    Lines[0] := AppLanguage();
    SaveStringsToUTF8File(AddBackslash(DataFolder()) + 'installer-language.txt', Lines, False);
  end;
  if SkipWow or (Trim(WowPage.Values[0]) = '') then
    exit;
  ForceDirectories(DataFolder());
  Lines[0] := NormalizeWow(WowPage.Values[0]);
  SaveStringsToUTF8File(AddBackslash(DataFolder()) + 'installer-wow-folder.txt', Lines, False);
end;
