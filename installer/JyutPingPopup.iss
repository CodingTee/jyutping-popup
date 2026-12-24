; 用法: 用 Inno Setup 打开本文件 -> Compile (或 iscc JyutPingPopup.iss)
; 装到 AppData\Local\Programs\ (per-user, 不弹 UAC), 自启走 HKCU Run, 卸载干净
; 路径均相对本 .iss 所在目录, clone 后可直接在任意机器上编译

#define MyAppName "粤语拼音弹窗"
#define MyAppVersion "1.2.0"
#define MyExe "JyutPingPopup.exe"
#define PublishDir "..\csharp\publish"

[Setup]
AppId={{A9F3C1E2-4B57-4D8A-9C12-3E6F7A8B9C0D}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=CodingTee
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
OutputDir=out
OutputBaseFilename=JyutPingPopup-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.10240
SetupIconFile=..\assets\logo.ico
UninstallDisplayName={#MyAppName}
; 不打包 .pdb / selftest 产物, 只装运行必需文件

[Languages]
Name: "chinese"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
; 单文件发布: exe 自包含托管程序集, 无外置 dll/json/runtimes (2026-12-23 实测干净目录自测通过)
Source: "{#PublishDir}\{#MyExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\data\*"; DestDir: "{app}\data"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyExe}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyExe}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "额外快捷方式:"; Flags: unchecked
Name: "tray"; Description: "授权系统托盘常驻（开机自启，推荐）"; GroupDescription: "启动选项:";

[Registry]
; 自启注册表, 仅勾选 startup 任务时写入, 卸载时删除该值
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "JyutPingPopup"; ValueData: """{app}\{#MyExe}"""; Tasks: tray; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#MyExe}"; Description: "安装完成后启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
const
  HKLM_RAW = $80000002;
  KEY_READ_MASK = $20019;
  ERROR_SUCCESS = 0;
  FILE_ATTR_DIR = $10;
  CBS_PACKAGES = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\Packages';
  DotNetDownloadUrl = 'https://dotnet.microsoft.com/download/dotnet/9.0';
  OcrSettingsUri = 'ms-settings:languages';

function RegOpenKeyEx(hKey: Integer; lpSubKey: string; ulOptions: Integer;
  samDesired: Integer; var phkResult: Integer): Integer;
  external 'RegOpenKeyExW@advapi32.dll stdcall';
function RegEnumKeyEx(hKey: Integer; dwIndex: Integer; lpName: string;
  var lpcchName: Integer; lpReserved: Integer; lpClass: string;
  var lpcchClass: Integer; lpftLastWriteTime: Integer): Integer;
  external 'RegEnumKeyExW@advapi32.dll stdcall';
function RegCloseKey(hKey: Integer): Integer;
  external 'RegCloseKey@advapi32.dll stdcall';

var
  DepPage: TWizardPage;
  LblNet, LblOcr, LblHint: TNewStaticText;
  BtnNet, BtnOcr, BtnRecheck: TNewButton;

// 精确检测 .NET 9 桌面运行时：shared\Microsoft.WindowsDesktop.App 下须有 9.* 目录。
// 本程序发布为 win-x64 单文件，32 位 Windows 直接判缺（若不做此守卫，
// 32 位机器上 {commonpf64} 会退回 32 位 Program Files，装过 x86 版 .NET 的机器会被误放行）。
function Net9DesktopInstalled(): Boolean;
var
  Dir: string;
  FindRec: TFindRec;
begin
  Result := False;
  if not IsWin64() then
    Exit;
  Dir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App');
  if FindFirst(Dir + '\9.*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Attributes and FILE_ATTR_DIR) <> 0 then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

// 检测 Windows 中文 OCR 语言包：CBS 包 state=112（已安装）
function ChineseOcrInstalled(): Boolean;
var
  hKey, i, nameLen, classLen, res: Integer;
  state: LongWord;
  name, classBuf: string;
begin
  Result := False;
  if RegOpenKeyEx(HKLM_RAW, CBS_PACKAGES, 0, KEY_READ_MASK, hKey) <> ERROR_SUCCESS then
    Exit;
  try
    i := 0;
    while True do
    begin
      SetLength(name, 512);
      nameLen := 512;
      SetLength(classBuf, 256);
      classLen := 256;
      res := RegEnumKeyEx(hKey, i, name, nameLen, 0, classBuf, classLen, 0);
      if res <> ERROR_SUCCESS then Break;
      SetLength(name, nameLen);
      if (Pos('LanguageFeatures-OCR-zh-', name) > 0) and
         (Pos('Wrapper', name) = 0) then
      begin
        state := 0;
        if RegQueryDWordValue(HKLM, CBS_PACKAGES + '\' + name, 'CurrentState', state) then
        begin
          if state = 112 then
          begin
            Result := True;
            Exit;
          end;
        end;
      end;
      Inc(i);
    end;
  finally
    RegCloseKey(hKey);
  end;
end;

procedure OpenUrl(Url: string);
var
  ErrCode: Integer;
begin
  ShellExec('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, ErrCode);
end;

procedure BtnNetClick(Sender: TObject);
begin
  OpenUrl(DotNetDownloadUrl);
end;

procedure BtnOcrClick(Sender: TObject);
begin
  OpenUrl(OcrSettingsUri);
end;

procedure RefreshDepPage();
var
  NetOk, OcrOk: Boolean;
begin
  NetOk := Net9DesktopInstalled();
  OcrOk := ChineseOcrInstalled();
  if NetOk then
  begin
    LblNet.Caption := '[OK] .NET 9 桌面运行时：已安装';
    LblNet.Font.Color := $008000;
  end
  else
  begin
    LblNet.Caption := '[X] .NET 9 桌面运行时：未安装（主程序无法启动，请点下方按钮下载）';
    LblNet.Font.Color := $0000C0;
  end;
  if OcrOk then
  begin
    LblOcr.Caption := '[OK] Windows 中文 OCR 语言包：已安装（截图识字可用）';
    LblOcr.Font.Color := $008000;
  end
  else
  begin
    LblOcr.Caption := '[!] Windows 中文 OCR 语言包：未检测到（仅影响截图识字，划词注音可正常使用）';
    LblOcr.Font.Color := $00008CFF;
  end;
end;

procedure BtnRecheckClick(Sender: TObject);
begin
  RefreshDepPage();
end;

procedure InitializeWizard();
begin
  DepPage := CreateCustomPage(wpWelcome, '运行环境检测',
    '安装程序会检查两项运行依赖；若缺失，可点按钮一键打开下载页或系统设置，装好后点「重新检测」。');

  LblNet := TNewStaticText.Create(DepPage.Surface);
  LblNet.Parent := DepPage.Surface;
  LblNet.Left := 0;
  LblNet.Top := 0;
  LblNet.Width := DepPage.SurfaceWidth;
  LblNet.Height := 34;
  LblNet.AutoSize := False;
  LblNet.WordWrap := True;

  LblOcr := TNewStaticText.Create(DepPage.Surface);
  LblOcr.Parent := DepPage.Surface;
  LblOcr.Left := 0;
  LblOcr.Top := 42;
  LblOcr.Width := DepPage.SurfaceWidth;
  LblOcr.Height := 34;
  LblOcr.AutoSize := False;
  LblOcr.WordWrap := True;

  BtnNet := TNewButton.Create(DepPage.Surface);
  BtnNet.Parent := DepPage.Surface;
  BtnNet.Left := 0;
  BtnNet.Top := 90;
  BtnNet.Width := 200;
  BtnNet.Height := 25;
  BtnNet.Caption := '下载 .NET 9 桌面运行时';
  BtnNet.OnClick := @BtnNetClick;

  BtnOcr := TNewButton.Create(DepPage.Surface);
  BtnOcr.Parent := DepPage.Surface;
  BtnOcr.Left := 210;
  BtnOcr.Top := 90;
  BtnOcr.Width := 200;
  BtnOcr.Height := 25;
  BtnOcr.Caption := '打开中文 OCR 语言设置';
  BtnOcr.OnClick := @BtnOcrClick;

  BtnRecheck := TNewButton.Create(DepPage.Surface);
  BtnRecheck.Parent := DepPage.Surface;
  BtnRecheck.Left := 0;
  BtnRecheck.Top := 124;
  BtnRecheck.Width := 130;
  BtnRecheck.Height := 25;
  BtnRecheck.Caption := '重新检测';
  BtnRecheck.OnClick := @BtnRecheckClick;

  LblHint := TNewStaticText.Create(DepPage.Surface);
  LblHint.Parent := DepPage.Surface;
  LblHint.Left := 0;
  LblHint.Top := 160;
  LblHint.Width := DepPage.SurfaceWidth;
  LblHint.Height := 40;
  LblHint.AutoSize := False;
  LblHint.WordWrap := True;
  LblHint.Caption := '中文 OCR 语言包路径：Windows 设置 → 时间和语言 → 语言 → 中文(简体) → 光学字符识别。安装依赖后回到本页点「重新检测」。';
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = DepPage.ID then
    RefreshDepPage();
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = DepPage.ID then
  begin
    if not IsWin64() then
    begin
      MsgBox('本程序为 64 位，需要 64 位 Windows，无法在这台机器上运行。',
             mbError, MB_OK);
      Result := False;
    end
    else if not Net9DesktopInstalled() then
    begin
      MsgBox('尚未检测到 .NET 9 桌面运行时，安装后程序无法启动。' + #13#10 +
             '请点「下载 .NET 9 桌面运行时」，安装完成回到本页点「重新检测」后再继续。',
             mbError, MB_OK);
      Result := False;
    end;
  end;
end;

// 静默安装（/SILENT、/VERYSILENT）不显示向导页，检测页拦不住，
// 这里补一道与旧版 InitializeSetup 行为一致的兜底拦截。
function InitializeSetup(): Boolean;
begin
  Result := True;
  if WizardSilent() then
  begin
    if not IsWin64() then
    begin
      MsgBox('本程序为 64 位，需要 64 位 Windows，无法在这台机器上安装。', mbError, MB_OK);
      Result := False;
    end
    else if not Net9DesktopInstalled() then
    begin
      MsgBox('未检测到 .NET 9 桌面运行时（64 位）。' + #13#10 +
             '请先安装：https://dotnet.microsoft.com/download/dotnet/9.0' + #13#10#13#10 +
             '安装完成后再运行本安装程序（或改用非静默模式，向导内有检测页）。', mbError, MB_OK);
      Result := False;
    end;
  end;
end;
