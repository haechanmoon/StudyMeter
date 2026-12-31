; Build.ps1 passes the exact signed-feed executable. Never package user data.
#define ExeName "StudyMeter-Windows-" + Arch + ".exe"

[Setup]
AppId=StudyMeter.Windows
AppName=StudyMeter
AppVersion={#AppVersion}
AppVerName=StudyMeter {#AppVersion}
AppPublisher=StudyMeter
AppPublisherURL=https://github.com/haechanmoon/StudyMeter
AppSupportURL=https://github.com/haechanmoon/StudyMeter/issues
VersionInfoVersion={#AppVersion}
VersionInfoDescription=StudyMeter Windows Setup
VersionInfoCompany=StudyMeter
OutputBaseFilename=StudyMeter-Setup-{#Arch}
PrivilegesRequired=lowest
MinVersion=10.0.19041
#if Arch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
#endif
DefaultDirName={localappdata}\Programs\StudyMeter
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableReadyPage=yes
UninstallDisplayName=StudyMeter
UninstallDisplayIcon={app}\{#ExeName}
AppMutex=Local\StudyMeter.Windows.2
SetupMutex=Local\StudyMeter.Setup
CloseApplications=no
RestartApplications=no
SetupIconFile=..\StudyMeter\Assets\StudyMeter.ico
WizardStyle=modern dynamic
WizardSmallImageFile={#Art}\48.png,{#Art}\64.png,{#Art}\96.png,{#Art}\128.png
WizardImageFile={#Art}\128.png
WizardImageStretch=no
Compression=lzma2/fast
SolidCompression=yes

[Languages]
Name: "ko"; MessagesFile: "compiler:Languages\Korean.isl"

[Messages]
WizardSelectTasks=StudyMeter 설치
SelectTasksDesc=지금 사용하는 Windows 계정에 설치합니다.
SelectTasksLabel2=시작 메뉴에 StudyMeter가 추가됩니다. 기존 공부 기록과 설정은 그대로 유지됩니다.
FinishedHeadingLabel=설치를 마쳤어요
FinishedLabel=시작 메뉴에서 StudyMeter를 열 수 있어요.%n%n창을 닫은 뒤에도 작업 표시줄에서 공부 시간을 확인할 수 있어요.
SetupAppRunningError=%1가 실행 중입니다.%n%n작업 표시줄의 StudyMeter 아이콘을 오른쪽 클릭하고 ‘StudyMeter 종료’를 선택한 뒤 확인을 눌러 주세요.
UninstallAppRunningError=%1가 실행 중입니다.%n%n작업 표시줄의 StudyMeter 아이콘을 오른쪽 클릭하고 ‘StudyMeter 종료’를 선택한 뒤 확인을 눌러 주세요.
ConfirmUninstall=%1를 제거할까요?%n%n이 컴퓨터에 저장한 공부 기록과 설정은 유지됩니다.

[Tasks]
Name: "desktopicon"; Description: "바탕 화면에도 바로가기 만들기"; Flags: unchecked

[Files]
Source: "{#Payload}"; DestDir: "{app}"; DestName: "{#ExeName}"; Flags: replacesameversion

[Icons]
Name: "{userprograms}\StudyMeter"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"
Name: "{userdesktop}\StudyMeter"; Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#ExeName}"; WorkingDir: "{app}"; Description: "StudyMeter 열기"; Flags: nowait postinstall skipifsilent

[Code]
// Mirrors Settings.LoginCommand. The current user's Run key is shared
// across registry views. A portable copy may own the same value name.
const
  LoginKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  LoginValue = 'StudyMeter.Windows';

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Existing, Expected: String;
begin
  if CurUninstallStep <> usPostUninstall then Exit;
  Expected := '"' + ExpandConstant('{app}\{#ExeName}') + '" --background';
  if RegQueryStringValue(HKCU, LoginKey, LoginValue, Existing) then
    if CompareText(Existing, Expected) = 0 then
      if not RegDeleteValue(HKCU, LoginKey, LoginValue) then
        Log('Could not remove the StudyMeter login entry.');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Existing, Incoming: Int64;
  Target: String;
begin
  Result := '';
  Target := ExpandConstant('{app}\{#ExeName}');
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{localappdata}\Programs\StudyMeter')) <> 0 then
    Result := '현재 Windows 계정의 기본 설치 폴더를 사용해 주세요.'
  else if CheckForMutexes('Local\StudyMeter.Windows.2') then
    Result := '작업 표시줄에서 StudyMeter를 종료한 뒤 다시 시도해 주세요.'
  else if FileExists(Target) then begin
    if not GetPackedVersion(Target, Existing) or not StrToVersion('{#AppVersion}', Incoming) then
      Result := '기존 파일의 버전을 확인할 수 없어 설치를 중단했습니다.'
    else if ComparePackedVersion(Existing, Incoming) > 0 then
      Result := '이미 더 최신 버전이 설치되어 있어요.'
  end;
end;
