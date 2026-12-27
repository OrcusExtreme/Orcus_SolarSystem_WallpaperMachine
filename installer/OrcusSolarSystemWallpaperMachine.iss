; Orcus SolarSystem WallpaperMachine 설치 프로그램(Inno Setup 7). scripts\build-installer.ps1이 버전과 넣을 폴더를 넘겨 컴파일한다.
; 관리자 권한 없이 현재 사용자의 %LOCALAPPDATA%\Programs\OrcusSolarSystemWallpaperMachine에 설치한다. 설정과 자료는 앱이 %LOCALAPPDATA%\OrcusSolarSystemWallpaperMachine에 만든다.

#if Ver < EncodeVer(7, 0, 0)
  #error Inno Setup 7이 필요합니다.
#endif
#if !Defined(AppVersion) || !Defined(StageDir)
  #error scripts\build-installer.ps1로 컴파일하십시오.
#endif
; 표시 파일이 섞이면 설치본이 포터블로 바뀌어 프로그램 폴더에 자료를 쓴다.
#if FileExists(StageDir + "\portable.flag") || DirExists(StageDir + "\data")
  #error 포터블 표시 파일이나 data 폴더가 섞였습니다.
#endif

#define AppName "Orcus SolarSystem WallpaperMachine"
#define AppExeName "OrcusSolarSystemWallpaperMachine.App.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
#define RunValue "OrcusSolarSystemWallpaperMachine"

[Setup]
; 새 판이 앞선 판을 알아보는 값이다. 바꾸지 않는다.
AppId={{F9D7CE7F-EBC5-460C-A897-E451B001D543}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppName}
VersionInfoVersion={#AppVersion}
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExeName}

; x64 Windows 11만 지원한다. ARM64의 x64 에뮬레이션은 확인하지 않았다.
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000

PrivilegesRequired=lowest
DefaultDirName={autopf}\OrcusSolarSystemWallpaperMachine
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
CloseApplications=yes
RestartApplications=no

Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern dynamic

; 기본은 미서명이다. build-installer.ps1 -SignCommand를 주면 Setup.exe와 제거 프로그램에 서명한다.
#ifdef SignToolName
SignTool={#SignToolName}
#endif

[Languages]
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
ko.RestoreDesktop=Orcus SolarSystem WallpaperMachine 바탕화면 복원
en.RestoreDesktop=Restore desktop (Orcus SolarSystem WallpaperMachine)
ko.AutostartTask=Windows를 시작할 때 자동으로 실행
en.AutostartTask=Start automatically with Windows
ko.WebView2Missing=Orcus SolarSystem WallpaperMachine에는 Microsoft Edge WebView2 런타임이 필요한데, 이 PC에서 찾지 못했습니다.%n%nMicrosoft의 다운로드 페이지에서 Evergreen 런타임을 설치한 뒤 이 설치 프로그램을 다시 실행하십시오.%n%n지금 다운로드 페이지를 여시겠습니까?
en.WebView2Missing=Orcus SolarSystem WallpaperMachine needs the Microsoft Edge WebView2 Runtime, which was not found on this PC.%n%nInstall the Evergreen Runtime from the Microsoft download page, then run this setup again.%n%nOpen the download page now?
ko.PortableFolder=이 폴더에는 포터블 Orcus SolarSystem WallpaperMachine이 있습니다. 다른 폴더를 고르십시오.
en.PortableFolder=This folder contains a portable copy of Orcus SolarSystem WallpaperMachine. Choose another folder.
ko.DataFolder=이 폴더는 Orcus SolarSystem WallpaperMachine이 설정과 자료를 두는 곳입니다. 다른 폴더를 고르십시오.
en.DataFolder=Orcus SolarSystem WallpaperMachine keeps its settings and data in this folder. Choose another folder.
ko.StillRunning=Orcus SolarSystem WallpaperMachine이 아직 실행 중입니다. 알림 영역의 Orcus SolarSystem WallpaperMachine 아이콘을 마우스 오른쪽 단추로 눌러 "끝내기"를 고른 뒤 다시 시도하십시오.
en.StillRunning=Orcus SolarSystem WallpaperMachine is still running. Right-click its icon in the notification area, choose "Quit", then try again.
ko.RemoveData=설정, 기록, 받아 둔 위치 자료도 지우시겠습니까?%n%n%1%n%n다시 설치할 생각이면 "아니요"를 고르십시오.
en.RemoveData=Also delete your settings, logs and downloaded position data?%n%n%1%n%nChoose "No" if you plan to install again.
ko.DataLeft=일부 파일이 사용 중이라 지우지 못했습니다. 이 폴더를 직접 지우십시오.%n%n%1
en.DataLeft=Some files are in use and could not be deleted. Delete this folder yourself.%n%n%1

[Tasks]
Name: "autostart"; Description: "{cm:AutostartTask}"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\{cm:RestoreDesktop}"; Filename: "{app}\{#AppExeName}"; Parameters: "--restore"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; 앱의 설정(Autostart.CommandFor)과 글자까지 같아야 앱이 켜진 것으로 읽는다. 지우는 일은 RemoveAutostart가 한다.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#RunValue}"; ValueData: """{app}\{#AppExeName}"" --autostart"; Tasks: autostart

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[Code]
const
  AppMutex = 'Local\OrcusSolarSystemWallpaperMachine.App';
  ApprovedKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';
  WebView2Client = '\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  WebView2Page = 'https://developer.microsoft.com/microsoft-edge/webview2/';

var
  AutostartChecked: Boolean;

{ 런타임을 지운 뒤에도 키가 남고 값이 비거나 0.0.0.0이 되므로 버전까지 본다. }
function WebView2At(const Root: HKEY; const Key: String): Boolean;
var
  Text: String;
  Version: Int64;
begin
  Result := RegQueryStringValue(Root, Key + WebView2Client, 'pv', Text) and StrToVersion(Text, Version) and (ComparePackedVersion(Version, 0) > 0);
end;

function InitializeSetup: Boolean;
var
  Code: Integer;
begin
  Result := WebView2At(HKLM64, 'SOFTWARE\WOW6432Node') or WebView2At(HKCU, 'Software');
  if Result then
    Exit;
  Log('WebView2 runtime not found.');
  if SuppressibleMsgBox(CustomMessage('WebView2Missing'), mbError, MB_YESNO, IDNO) = IDYES then
    ShellExec('open', WebView2Page, '', '', SW_SHOWNORMAL, ewNoWait, Code);
end;

{ 설치하면 안 되는 폴더면 그 이유. 포터블 폴더에 덮으면 표시 파일이 남아 설치본이 포터블로 동작한다. }
function FolderProblem(const Folder: String): String;
var
  Dir: String;
begin
  Dir := AddBackslash(Lowercase(Folder));
  if FileExists(Dir + 'portable.flag') then
    Result := CustomMessage('PortableFolder')
  else if Pos(AddBackslash(Lowercase(ExpandConstant('{localappdata}\OrcusSolarSystemWallpaperMachine'))), Dir) = 1 then
    Result := CustomMessage('DataFolder')
  else
    Result := '';
end;

{ 뮤텍스가 사라진 뒤에도 앱과 감시 프로그램이 끝나기까지 잠깐 걸린다. 실행 중인 파일은 쓰기로 열 수 없다. }
procedure WaitUntilClosed(const FileName: String);
var
  I: Integer;
begin
  for I := 1 to 40 do
  begin
    if not FileExists(FileName) then
      Exit;
    try
      TFileStream.Create(FileName, fmOpenReadWrite).Free;
      Exit;
    except
      Sleep(250);
    end;
  end;
  Log('Still in use: ' + FileName);
end;

{ 앱에 명령을 보내고 끝날 때까지 기다린다. 사용자가 포기하면 False. }
function StopApp(const Dir, Command: String): Boolean;
var
  Code: Integer;
begin
  if FileExists(Dir + '\{#AppExeName}') then
  begin
    try
      { 출력을 받으면 앱이 대화 상자를 띄우지 않고 결과를 출력으로 보낸다. }
      if ExecAndLogOutput(Dir + '\{#AppExeName}', Command, '', SW_SHOWNORMAL, ewWaitUntilTerminated, Code, nil) then
        Log(Format('%s: exit code %d', [Command, Code]))
      else
        Log(Format('%s: %s', [Command, SysErrorMessage(Code)]));
    except
      Log(GetExceptionMessage);
    end;
  end;
  Result := True;
  while Result and CheckForMutexes(AppMutex) do
    Result := SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
  if Result then
  begin
    WaitUntilClosed(Dir + '\{#AppExeName}');
    WaitUntilClosed(Dir + '\OrcusSolarSystemWallpaperMachine.Guardian.exe');
  end;
end;

{ 포터블 등 다른 위치의 Orcus SolarSystem WallpaperMachine이 등록돼 있으면 False. }
function AutostartIsOurs(const Dir: String): Boolean;
var
  Command: String;
begin
  Result := RegQueryStringValue(HKCU, '{#RunKey}', '{#RunValue}', Command)
    and (Pos(Lowercase('"' + Dir + '\{#AppExeName}"'), Lowercase(Command)) = 1);
end;

procedure RemoveAutostart(const Dir: String);
begin
  if AutostartIsOurs(Dir) then
  begin
    RegDeleteValue(HKCU, '{#RunKey}', '{#RunValue}');
    RegDeleteValue(HKCU, ApprovedKey, '{#RunValue}');
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Problem: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  Problem := FolderProblem(WizardDirValue);
  Result := Problem = '';
  if not Result then
    SuppressibleMsgBox(Problem, mbError, MB_OK, IDOK);
end;

{ 다시 설치할 때 자동 시작은 지난번에 고른 값이 아니라 지금 상태를 따른다. 그 사이에 앱의 설정에서 바꿨을 수 있다. }
procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID <> wpSelectTasks) or AutostartChecked then
    Exit;
  AutostartChecked := True;
  if FileExists(AddBackslash(WizardDirValue) + '{#AppExeName}') and (ExpandConstant('{param:TASKS}{param:MERGETASKS}') = '') then
    if AutostartIsOurs(RemoveBackslashUnlessRoot(WizardDirValue)) then
      WizardSelectTasks('autostart')
    else
      WizardSelectTasks('!autostart');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := FolderProblem(WizardDirValue);
  if (Result = '') and CheckForMutexes(AppMutex) and not StopApp(RemoveBackslashUnlessRoot(WizardDirValue), '--quit') then
    Result := CustomMessage('StillRunning');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssPostInstall) and not WizardIsTaskSelected('autostart') then
    RemoveAutostart(ExpandConstant('{app}'));
end;

{ 조용한 제거에서는 묻지 않고 남긴다. }
procedure RemoveUserData;
var
  Dir: String;
  I: Integer;
begin
  Dir := ExpandConstant('{localappdata}\OrcusSolarSystemWallpaperMachine');
  if UninstallSilent or not DirExists(Dir) then
    Exit;
  if SuppressibleMsgBox(FmtMessage(CustomMessage('RemoveData'), [Dir]), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then
    Exit;
  { WebView2 프로세스가 앱보다 몇 초 늦게 끝나기도 한다. }
  for I := 1 to 20 do
  begin
    if DelTree(Dir, True, True, True) then
      Exit;
    Sleep(500);
  end;
  SuppressibleMsgBox(FmtMessage(CustomMessage('DataLeft'), [Dir]), mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    { 파일을 지우기 전에 앱을 끝내고 바탕화면을 되돌린다. 여기서 멈추면 아무것도 지워지지 않는다. }
    if not StopApp(ExpandConstant('{app}'), '--restore') then
      Abort;
    RemoveAutostart(ExpandConstant('{app}'));
  end
  else if CurUninstallStep = usPostUninstall then
    RemoveUserData;
end;
