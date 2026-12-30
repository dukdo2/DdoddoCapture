#define MyAppName "또또캡처"
#define MyAppVersion "1.3.0"
#define MyAppPublisher "Ddoddo"
#define MyAppExeName "DdoddoCapture.exe"

[Setup]
AppId={{F8D1789A-EFC0-4B34-96E4-A61EC11A7E42}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\DdoddoCapture
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=DdoddoCapture-{#MyAppVersion}-setup
SetupIconFile=..\src\DdoddoCapture\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesInstallIn64BitMode=x64

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
Name: "desktopicon"; Description: "바탕 화면 바로 가기 만들기"; GroupDescription: "추가 바로 가기:"; Flags: unchecked
Name: "startup"; Description: "Windows 시작 시 자동 실행"; GroupDescription: "추가 설정:"

[Files]
Source: "..\dist\DdoddoCapture.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
Type: files; Name: "{userstartup}\또또캡처.lnk"

[Icons]
Name: "{group}\또또캡처"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\또또캡처"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DdoddoCapture"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: startup

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "또또캡처 실행"; Flags: postinstall nowait skipifsilent
