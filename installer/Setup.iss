[Setup]
AppId={{A8D29334-CF35-45F8-A1CC-BBC78D2A831E}
AppName=听笺
AppVersion=1.1.0
AppVerName=听笺 1.1
VersionInfoVersion=1.1.0.0
VersionInfoDescription=听笺 · 离线语音转文字安装程序
DefaultDirName={localappdata}\Programs\TingJian
DisableDirPage=no
DefaultGroupName=听笺
DisableProgramGroupPage=yes
AllowNoIcons=yes
PrivilegesRequired=lowest
SetupArchitecture=x64
ArchitecturesAllowed=x64os
MinVersion=10.0.19041
UninstallDisplayIcon={app}\听笺.exe
UninstallDisplayName=听笺 · 本地语音转写
SetupIconFile=app\Engine\Source\app.ico
WizardStyle=modern
DisableWelcomePage=no
UsePreviousTasks=no
CloseApplications=yes
RestartApplications=no
Compression=zip/4
SolidCompression=no
OutputDir=..\dist
#ifdef FULL
OutputBaseFilename=TingJian-1.1.0-Windows-x64-CUDA
#else
OutputBaseFilename=TingJian-1.1.0-Windows-x64
#endif
[Languages]
Name: "zhcn"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
[Messages]
WelcomeLabel1=欢迎安装听笺
#ifdef FULL
WelcomeLabel2=完整版内置实时识别和千问复听模型，安装和使用均可离线完成。%n%n系统会检查 NVIDIA 驱动。如果支持，可选择安装 CUDA 加速组件；未安装或无法使用加速时，将使用 CPU。%n%n仅为当前用户安装。转写记录与程序分开保存。
#else
WelcomeLabel2=通用版使用 CPU 识别语音，无需独立显卡。内置实时识别和千问复听模型，安装和使用均可离线完成。%n%n低配置电脑可以关闭「千问复听定稿」，仅保留实时识别。%n%n仅为当前用户安装。转写记录与程序分开保存。
#endif
[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式"
#ifdef FULL
Name: "nvidia"; Description: "安装 NVIDIA CUDA 加速组件（额外占用约 2.2 GB）"; GroupDescription: "已检测到兼容的 NVIDIA 驱动"; Check: CudaOK
#endif
[Files]
Source: "app\听笺.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "app\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "app\使用说明.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "app\Engine\*"; Excludes: "\cuda\*"; DestDir: "{app}\Engine"; Flags: ignoreversion recursesubdirs
#ifdef FULL
Source: "app\Engine\cuda\*"; DestDir: "{app}\Engine\cuda"; Flags: ignoreversion recursesubdirs; Tasks: nvidia
#endif
[Icons]
Name: "{group}\听笺"; Filename: "{app}\听笺.exe"; WorkingDir: "{app}"
Name: "{group}\使用说明"; Filename: "{app}\使用说明.txt"
Name: "{userdesktop}\听笺"; Filename: "{app}\听笺.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Run]
Filename: "{app}\听笺.exe"; WorkingDir: "{app}"; Description: "启动听笺"; Flags: nowait postinstall skipifsilent
[Code]
function InitializeSetup(): Boolean;
var Rel: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Rel) and (Rel >= 528040);
  if not Result then MsgBox('请先安装 Microsoft .NET Framework 4.8 或更新版本，然后重新运行安装包。', mbError, MB_OK);
end;
#ifdef FULL
function cuDriverGetVersion(var Ver: Integer): Integer;
  external 'cuDriverGetVersion@{sys}\nvcuda.dll stdcall delayload setuponly';
function CudaOK(): Boolean;
var Ver: Integer;
begin
  Result := False;
  if not FileExists(ExpandConstant('{sys}\nvcuda.dll')) then exit;
  try
    Ver := 0;
    Result := (cuDriverGetVersion(Ver) = 0) and (Ver >= 13000);
    Log(Format('CUDA driver API: %d', [Ver]));
  except
    Log('CUDA unavailable. Installing the CPU engine.');
  end;
end;
#endif

