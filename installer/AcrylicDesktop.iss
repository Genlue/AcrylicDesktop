#define MyAppName "AcrylicDesktop"
#define MyAppVersion "0.1.0"
#define MyAppPublisher "AcrylicDesktop"
#define MyAppExeName "AcrylicDesktop.exe"
#define MyAppURL "https://github.com/Genlue/AcrylicDesktop"

[Setup]
AppId={{8F6A2C41-7B19-4C84-9F22-5A6C3D0E1B10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
OutputDir=..\dist
OutputBaseFilename=AcrylicDesktop-Setup-{#MyAppVersion}
SetupIconFile=..\src\AcrylicDesktop\Assets\AcrylicDesktop.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
VersionInfoVersion=0.1.0.0
VersionInfoProductVersion=0.1.0.0
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\AcrylicDesktop_SingleInstance_Mutex
CloseApplications=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加任务:"
Name: "autostart"; Description: "开机自动启动 AcrylicDesktop(&A)"; GroupDescription: "附加任务:"; Flags: unchecked

[Files]
Source: "..\dist\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AcrylicDesktop"; ValueData: """{app}\{#MyAppExeName}"""; Tasks: autostart; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "AcrylicDesktop"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "立即启动 AcrylicDesktop"; Flags: nowait postinstall skipifsilent

[Code]
function HasDotNet8DesktopRuntime(): Boolean;
var
  FindRec: TFindRec;
  SharedDir: String;
begin
  Result := False;
  SharedDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if FindFirst(SharedDir + '\8.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          Result := True;
          Break;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := True;
  if not HasDotNet8DesktopRuntime() then
  begin
    MsgBox('未检测到 .NET 8 Desktop Runtime (x64)。' + #13#10 +
           '请先安装 Microsoft .NET 8 Windows Desktop Runtime 后再运行此安装程序。',
           mbError, MB_OK);
    Result := False;
  end;
end;