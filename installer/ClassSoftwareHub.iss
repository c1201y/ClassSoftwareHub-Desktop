; ══════════════════════════════════════════════════════════════════════
;  ClassSoftwareHub 桌面版 — Inno Setup 6 安装脚本
;
;  编译（在工程根目录）：
;    & "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" installer\ClassSoftwareHub.iss
;    （版本号默认取下面的 DesktopVersion；临时覆盖就加 /DDesktopVersion=1.1.0-insider1.5）
;
;  产物：dist\installer\ClassSoftwareHub-Setup-dv<DesktopVersion>.exe
;        内测例：ClassSoftwareHub-Setup-dv1.1.0-insider1.0.exe
;        正式例：ClassSoftwareHub-Setup-dv1.1.0.exe
;
;  版本号规则见 Core/ShellConfig.cs 里 ShellVersion 的注释（dv + 主.功能.补丁 + -insider架构.迭代）。
;  ⚠️ 更新器是按「文件名里含 setup」+ GitHub Release 的 tag 来认包的，
;     所以：① 文件名必须含 Setup；② 这里的 DesktopVersion 必须和发布时打的 tag 一字不差（tag 要带 dv 前缀）。
;
;  设计要点：
;   · 默认装到 %LOCALAPPDATA%\Programs\ClassSoftwareHub（免管理员），但**允许用户改路径**
;   · AppId 固定 → 升级/回滚都走「原地安装」，用户之前选的目录会被沿用
;   · 静默升级参数（更新器用的）：/SP- /SILENT /NORESTART /CLOSEAPPLICATIONS
;     ⚠️ 不再硬塞 /TASKS="desktopicon"：桌面图标按「升级时桌面上是否还留着旧图标」决定
;        （见 UpdateService.RunInstaller）；交互式重跑安装包时，[Code] 的 InitializeWizard 也会按同一逻辑预填「附加任务」页。
;   · 用户数据在 %LOCALAPPDATA%\ClassSoftwareHub（设置/内容缓存/下载的更新包），跟程序目录分开，
;     卸载程序不会碰它
; ══════════════════════════════════════════════════════════════════════

; ⚠️ 唯一的版本号来源，必须和 Core/ShellConfig.cs 的 ShellVersion 一字不差（写在这里时**不带** dv 前缀）
#ifndef DesktopVersion
   #define DesktopVersion "1.2.8-insider1.0"
#endif

; ── 双轨打包（2026-12-06）──────────────────────────────────────────────
; 同一个版本出两份安装包：
;   · 含运行时（默认）  —— 自包含 .NET 与 Windows App SDK，新机器直接能跑，体积大
;   · 不含运行时（slim）—— 依赖机器上已装的 .NET 10 基础运行时、ASP.NET Core 运行时与 Windows App Runtime，
;                          给运行库齐备的机器升级用；装在完整包上时按差异清单移走旧运行时（2027-01-01）
; 用法（两组参数分开传；瘦包需先跑 tools/gen-slim-manifest.mjs 生成差异清单）：
;   ISCC installer\ClassSoftwareHub.iss
;   ISCC installer\ClassSoftwareHub.iss /DPayloadDir=..\dist\app-slim /DSlim=1
; 产物名按 OutputSuffix 区分，更新器认文件名里的 -slim（见 GitHubReleaseSource.IsSlim）。
#ifndef PayloadDir
   #define PayloadDir "..\dist\app"
#endif
#ifdef Slim
   ; 运行时差异清单：完整包负载有、瘦包负载没有的文件（相对路径，一行一个）。
   ; ⛔ 缺这份清单就不允许「完整包 → 瘦包」迁移（宁可让用户用完整包，也不删错文件）。
   #ifndef SlimManifest
      #define SlimManifest "..\dist\runtime-leftovers.txt"
   #endif
#endif
#ifndef OutputSuffix
   #ifdef Slim
      #define OutputSuffix "-slim"
   #else
      #define OutputSuffix ""
   #endif
#endif

#define AppName "ClassSoftwareHub"
#define AppExeName "ClassSoftwareHub.exe"

; 启动壳（表2-5，2026-12-13）：主程序之前的一道闸，先查运行库再放行。
; 快捷方式、协议打开、装完自动启动都指向它；[Files] 把两个 exe 一起装进 {app}。
#define BootExeName "ClassSoftwareHub.Boot.exe"
#define AppSite "https://classsoftwarehub.us.ci"

[Setup]
; ⚠️ 这个 GUID 是「同一款软件」的标识：升级/回滚靠它认亲，**永远不要改**
AppId={{7A2C4D18-9F31-4C6B-8E5A-2D0B7F4A1C93}
AppName={#AppName}
AppVersion={#DesktopVersion}
AppVerName={#AppName} dv{#DesktopVersion}
AppPublisher=ClassSoftwareHub开发团队
AppPublisherURL={#AppSite}
AppSupportURL={#AppSite}
VersionInfoVersion=1.2.8.0
VersionInfoCompany=ClassSoftwareHub开发团队
#ifdef Slim
VersionInfoDescription=ClassSoftwareHub Setup CSH-Migrate1
#else
VersionInfoDescription=ClassSoftwareHub Setup
#endif
VersionInfoCopyright=Copyright © 2027 ClassSoftwareHub开发团队
DefaultDirName={localappdata}\Programs\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
DisableDirPage=no
AllowNoIcons=yes
PrivilegesRequired=lowest

; .md 文件关联：装完通知资源管理器刷新图标缓存。
; ⚠️ Windows 10/11 不允许安装包静默把自己设成「默认打开方式」，这里只注册类型 + 进「打开方式」列表，
;    用户第一次双击 .md 时系统会问一次；应用内另有「设为默认」的引导（设置 → Markdown）。
ChangesAssociations=yes
OutputDir=..\dist\installer
OutputBaseFilename=ClassSoftwareHub-Setup-dv{#DesktopVersion}{#OutputSuffix}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

; 默认不弹「选择安装语言」小窗：按系统界面语言自动选（中文系统→中文，英文系统→英文）。
; ⚠️ 以前弹这个小窗，用户双击后先看到的是一个语言列表，容易以为安装包没反应（2026-11-27 定）。
;     想换语言：安装向导里仍可在「查看 → 语言」里改，静默升级不受影响。
ShowLanguageDialog=no
LanguageDetectionMethod=uilanguage
SetupIconFile=..\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} dv{#DesktopVersion}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

; ── 安装时展示三份条款（用户协议 / 隐私政策 / 免责声明）────────────────────
; 内容与站点同源：站点仓库根目录 `法律文本.ts`（站点「条款」页 #/agreement 与站点设置页
; 「关于」区都用它）⇒ 桌面端设置页「条款与声明」用的 Core/LegalText.cs、以及**这一页**用的
; installer/Legal.rtf，都由本仓库 tools/sync-legal.mjs 从同一份源生成。
;   ⇒ 要改条款：改站点那份 TS，再跑 `node tools/sync-legal.mjs`。⛔ 别手改 Legal.rtf。
;
; ⚠️ 用 RTF 而不是 txt：Inno 的**纯文本**许可文件「不会自动换行」，得自己按列硬换行，
;    中文按字符算宽度更是一团糟；RTF 交给 RichEdit 排版，自带换行与字体。
;    （生成物里的中文全走 \uNNNN? 转义 ⇒ 文件本身是纯 ASCII，没有编码问题。）
; ⚠️ 静默安装（更新器用的 /SP- /SILENT …）会**跳过许可页并视为已接受**，
;    所以升级流程不会被这一页打断。
LicenseFile=Legal.rtf
; ⚠️⚠️ 这里**故意不设 AppMutex**（原值 `{#AppName}.Desktop.SingleInstance`）：
;     Inno 一启动就会查这个 Mutex，查到应用还在跑就直接拒装，而那个框又会被
;     /SUPPRESSMSGBOXES 自动按「取消」→ 静默失败、用户零提示。
;     旧版本客户端（≤ insider1.3）的更新流程本来就退不干净，正好被这一条卡死。
;     改由 [Code] PrepareToInstall 自己把旧应用关掉，见那段注释。
CloseApplications=yes
RestartApplications=no
; ⚠️ 故意留 6.1（Inno 允许的最低值）：系统版本我们自己用 [Code] 检查，这样能弹出「打开网页版」的按钮
; （Inno 自带的最低版本检查只会给一句冷冰冰的报错，没法加按钮）
MinVersion=6.1sp1

[Languages]
Name: "chinese"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
; ⛔ Flags: unchecked —— 默认**不勾**。静默升级靠 UpdateService 传 /MERGETASKS 表态（2026-10-27）；
;    交互式安装时 InitializeWizard 会按「桌面上原本有没有图标 / 是不是首次安装」预勾选，
;    所以这里默认不勾只影响"没人表态"的情况 —— 那正是过去图标自己冒出来的原因。
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; 启动壳：14 KB 的 net48 程序，系统自带 .NET Framework 4.8，所以它永远能启动 ——
; 这正是「主程序缺运行时打不开时，还能用中文告诉你缺什么」的前提。
Source: "..\dist\boot\{#BootExeName}"; DestDir: "{app}"; Flags: ignoreversion
#ifdef Slim
; 运行时差异清单：不进安装目录，安装时由 [Code] 抽取读取，用于完整包 → 瘦包迁移。
Source: "{#SlimManifest}"; DestDir: "{tmp}"; DestName: "runtime-leftovers.txt"; Flags: dontcopy
#endif

; Markdown 文件关联（2026-12-05）：注册 ProgId + 图标 + 打开命令，并挂进 .md 的「打开方式」。
; 卸载时把写入的项一起删掉；用户手动选过默认程序的话，选择会留在 UserChoice 里（系统行为，不碰）。
[Registry]
Root: HKA; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: string; ValueName: "ClassSoftwareHub.Markdown"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\ClassSoftwareHub.Markdown"; ValueType: string; ValueName: ""; ValueData: "Markdown 文档"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\ClassSoftwareHub.Markdown\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\Assets\MarkdownFile.ico"
Root: HKA; Subkey: "Software\Classes\ClassSoftwareHub.Markdown\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#BootExeName}"" ""--md"" ""%1"""

[Icons]
; 快捷方式指向启动壳（表2-5）；IconFilename 仍取主 exe —— 壳是 WinForms 程序，图标不在自己身上。
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#BootExeName}"; IconFilename: "{app}\{#AppExeName}"; IconIndex: 0; AppUserModelID: "TinyNick.ClassSoftwareHub.Desktop"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#BootExeName}"; IconFilename: "{app}\{#AppExeName}"; IconIndex: 0; AppUserModelID: "TinyNick.ClassSoftwareHub.Desktop"; Tasks: desktopicon

[Run]
; 装完自动拉起应用（交互安装、以及应用内更新的静默安装都算）。
; 之前是 postinstall + skipifsilent -> 静默升级装完什么都不发生，用户以为应用崩了。
; 指向壳：装完第一件事就是确认运行库齐不齐，缺了当场用中文说明，而不是等到下次双击才发现。
Filename: "{app}\{#BootExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait

; ══════════════════════════════════════════════════════════════════════
;  兜底逻辑（[Code]）
;   · 系统版本不够（低于 Win10 1809 / build 17763）→ 直接不给装，并给一个「打开网页版」的去处
;   · 系统够但缺 WebView2 运行时 → 给「自动下载安装」和「打开下载页」两条路，也可直接继续装
;     （界面全是原生的，只有应用内网页浮层用得到 WebView2，所以不拦着装）
;   · .NET 10 / Windows App SDK：我们是**自包含**发布（self-contained），不用另装，无需兜底
; ══════════════════════════════════════════════════════════════════════

[Code]

const
  WebUrl = '{#AppSite}';
  ReleasesUrl = 'https://github.com/c1201y/ClassSoftwareHub-Desktop/releases';
  WebView2Page = 'https://developer.microsoft.com/microsoft-edge/webview2/#download-section';
  WebView2Bootstrapper = 'https://go.microsoft.com/fwlink/p/?LinkId=2124703';
  // WebView2 运行时在注册表里的固定 GUID
  WebView2Client = '{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';
  // 本应用 AppId（与 [Setup] 里的 AppId 一字不差；用于判断是不是升级、找卸载键）
  AppIdGuid = '{7A2C4D18-9F31-4C6B-8E5A-2D0B7F4A1C93}';

#ifdef Slim
var
  // 完整包 → 瘦包迁移状态（2027-01-01）：清单内容、备份目录、是否已移走旧运行时文件。
  MigrateLines: TArrayOfString;
  MigrateCount, MovedCount: Integer;
  Moved: TArrayOfString;
  MigrateActive: Boolean;
  MigrateAppDir: String;
  MigrateBackupDir: String;
#endif

/// <summary>应用的单实例 Mutex 还在不在（在 = 旧版本还跑着）。</summary>
function AppIsRunning(): Boolean;
begin
  Result := CheckForMutexes('{#AppName}.Desktop.SingleInstance');
end;

#ifdef Slim
{ 当前目录是不是自带运行时的完整包（自包含发布）。
  权威信号是 runtimeconfig.json 的 includedFrameworks（与桌面版 InstallLayout 同口径）；
  读不到才退回三件套嗅探。⛔ 别只看 coreclr.dll。 }
function HasRuntimeHint(const Dir: String): Boolean;
begin
  Result := FileExists(AddBackslash(Dir) + 'coreclr.dll') or
    FileExists(AddBackslash(Dir) + 'hostfxr.dll') or
    FileExists(AddBackslash(Dir) + 'hostpolicy.dll') or
    FileExists(AddBackslash(Dir) + 'System.Private.CoreLib.dll') or
    FileExists(AddBackslash(Dir) + 'Microsoft.UI.Xaml.dll') or
    FileExists(AddBackslash(Dir) + 'Microsoft.WindowsAppRuntime.dll');
end;

function LayoutOf(const Dir: String): Integer;
var
  Lines: TArrayOfString;
  I: Integer;
  Full, Slim, Trio: Boolean;
begin
  Result := 0;
  Full := False;
  Slim := False;
  if LoadStringsFromFile(AddBackslash(Dir) + 'ClassSoftwareHub.runtimeconfig.json', Lines) then
    for I := 0 to GetArrayLength(Lines) - 1 do
    begin
      if Pos('"includedframeworks"', Lowercase(Lines[I])) > 0 then Full := True;
      if Pos('"frameworks"', Lowercase(Lines[I])) > 0 then Slim := True;
    end;
  Trio := FileExists(AddBackslash(Dir) + 'coreclr.dll') and
    FileExists(AddBackslash(Dir) + 'hostfxr.dll') and
    FileExists(AddBackslash(Dir) + 'hostpolicy.dll');
  if Full and Slim then Exit;
  if Slim then begin
    if not HasRuntimeHint(Dir) then Result := 2;
  end else if Trio then Result := 1;
end;

function DirIsSelfContained(const Dir: String): Boolean;
begin
  Result := LayoutOf(Dir) = 1;
end;

function ReadAttributes(Name: String): Integer;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function SafeLocation(Path: String): Boolean;
var Attr: Integer; Parent: String;
begin
  Result := False;
  while Path <> '' do begin
    Attr := ReadAttributes(Path);
    if (Attr <> -1) and ((Attr and $400) <> 0) then Exit;
    Parent := ExtractFileDir(Path);
    if Parent = Path then Break;
    Path := Parent;
  end;
  Result := True;
end;

function IsSafeRelativePath(const Rel: String): Boolean;
var I: Integer;
begin
  Result := False;
  if Rel = '' then Exit;
  if (Rel[1] = '\') or (Pos('..', Rel) > 0) or (Pos('classsoftwarehub.', Lowercase(Rel)) = 1) then Exit;
  for I := 1 to Length(Rel) do
    if Pos(Rel[I], 'abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789._+-\') = 0 then Exit;
  Result := True;
end;

function ValidateManifest(): Boolean;
var I: Integer; Rel: String; Markers: Integer;
begin
  Result := False;
  Markers := 0;
  MigrateCount := 0;
  for I := 0 to GetArrayLength(MigrateLines) - 1 do begin
    if MigrateLines[I] = '' then Continue;
    if MigrateLines[I][1] = '=' then Continue;
    if Pos('|', MigrateLines[I]) <> 65 then Exit;
    Rel := Lowercase(Copy(MigrateLines[I], 66, MaxInt));
    if not IsSafeRelativePath(Rel) then Exit;
    if Rel = 'coreclr.dll' then Markers := Markers or 1;
    if Rel = 'hostfxr.dll' then Markers := Markers or 2;
    if Rel = 'hostpolicy.dll' then Markers := Markers or 4;
    MigrateCount := MigrateCount + 1;
  end;
  Result := (Markers = 7) and (MigrateCount > 0);
end;

function LoadMigrateManifest(): Boolean;
begin
  Result := False;
  try
    ExtractTemporaryFile('runtime-leftovers.txt');
    if LoadStringsFromFile(ExpandConstant('{tmp}\runtime-leftovers.txt'), MigrateLines) then
      Result := ValidateManifest();
  except
    Log(GetExceptionMessage);
  end;
end;

function BackupFile(I: Integer): String;
begin
  Result := AddBackslash(MigrateBackupDir) + IntToStr(I) + '.bak';
end;

{ 仅处理本次确实移出的文件。任何还原失败都保留原始副本和清单。 }
procedure EndMigration(Restore: Boolean);
var I: Integer; Src, Dst: String; Ok, Done: Boolean;
begin
  if not MigrateActive then Exit;
  Done := True;
  for I := 0 to MovedCount - 1 do begin
    Src := BackupFile(I);
    Dst := AddBackslash(MigrateAppDir) + Moved[I];
    Ok := False;
    if SafeLocation(Src) and SafeLocation(Dst) then begin
      if Restore then begin
        if not FileExists(Dst) then Ok := RenameFile(Src, Dst);
      end else Ok := DeleteFile(Src);
    end;
    if not Ok then begin
      Done := False;
      Log('保留迁移备份，未完成处理：' + Src + ' -> ' + Dst);
    end;
  end;
  if Done and SafeLocation(MigrateBackupDir) then begin
    DeleteFile(AddBackslash(MigrateBackupDir) + 'journal.txt');
    RemoveDir(MigrateBackupDir);
  end;
  MigrateActive := False;
  if not Done then
    SuppressibleMsgBox('运行库备份未能完全处理，请保留目录并使用完整包修复：' + MigrateBackupDir, mbError, MB_OK, IDOK);
end;

procedure MigrateRestore();
begin
  EndMigration(True);
end;

procedure MigrateFinish();
begin
  EndMigration(False);
end;

function KnownLibrary(const Name: String): Boolean;
var I: Integer; Row: String;
begin
  Result := True;
  for I := 0 to GetArrayLength(MigrateLines) - 1 do begin
    Row := MigrateLines[I];
    if (CompareText(Row, '=' + Name) = 0) or
       (CompareText(Copy(Row, 66, MaxInt), Name) = 0) then Exit;
  end;
  Result := False;
end;

function KnownLibrariesOnly(const Dir: String): Boolean;
var F: TFindRec;
begin
  Result := False;
  if not FindFirst(AddBackslash(Dir) + '*.dll', F) then Exit;
  try
    repeat
      if not KnownLibrary(F.Name) then Exit;
    until not FindNext(F);
    Result := True;
  finally
    FindClose(F);
  end;
end;

function CheckPayload(const Dir: String): Boolean;
var I: Integer; Src: String;
begin
  Result := False;
  for I := 0 to GetArrayLength(MigrateLines) - 1 do begin
    if MigrateLines[I] = '' then Continue;
    if MigrateLines[I][1] = '=' then Continue;
    Src := AddBackslash(Dir) + Copy(MigrateLines[I], 66, MaxInt);
    if not SafeLocation(Src) or DirExists(Src) then Exit;
    if FileExists(Src) and (CompareText(GetSHA256OfFile(Src), Copy(MigrateLines[I], 1, 64)) <> 0) then Exit;
  end;
  Result := True;
end;

function MigrateMoveOut(const AppDir: String): Boolean;
var I: Integer; Src, Rel, Journal: String;
begin
  Result := False;
  MigrateAppDir := AppDir;
  MigrateBackupDir := AddBackslash(AppDir) + '.runtime-backup';
  if not SafeLocation(AppDir) or not KnownLibrariesOnly(AppDir) or not CheckPayload(AppDir) then Exit;
  SetArrayLength(Moved, MigrateCount);
  MovedCount := 0;
  if not CreateDir(MigrateBackupDir) then Exit;
  MigrateActive := True;
  Journal := AddBackslash(MigrateBackupDir) + 'journal.txt';
  try
    for I := 0 to GetArrayLength(MigrateLines) - 1 do begin
      if MigrateLines[I] = '' then Continue;
      if MigrateLines[I][1] = '=' then Continue;
      Rel := Copy(MigrateLines[I], 66, MaxInt);
      Src := AddBackslash(AppDir) + Rel;
      if not FileExists(Src) then Continue;
      if not SafeLocation(Src) or not SafeLocation(Journal) then Exit;
      if not SaveStringToFile(Journal, IntToStr(MovedCount) + '|' + MigrateLines[I] + #13#10, True) then Exit;
      Moved[MovedCount] := Rel;
      if not RenameFile(Src, BackupFile(MovedCount)) then Exit;
      MovedCount := MovedCount + 1;
    end;
    Result := not HasRuntimeHint(AppDir);
  finally
    if not Result then MigrateRestore();
  end;
end;
#endif

/// <summary>安装前关闭旧版本。
///
/// ⚠️⚠️ 为什么非自己动手不可（2026-10-01 实测）：
///   ① 旧版本（≤ insider1.3）的更新流程调 `Application.Current.Exit()`，漏了应用自己的
///      「真要退出」标志 → 被托盘逻辑当成「用户点了 ×」→ 只把窗口藏起来，**进程不退**；
///   ② 这一段客户端代码**早就发到用户机器上了，改不了**。能改的只有这份安装脚本，
///      而它偏偏永远是「新」的（每次更新都从 GitHub 现拉）→ 所以只能在这儿兜底。
///   ③ 原先靠 `AppMutex` 拦（已从 [Setup] 移除）：Inno 启动 16 毫秒就查 Mutex，
///      查到应用还在 → 弹框 → 被 `/SUPPRESSMSGBOXES` 自动按「取消」→ 静默失败。
///   ④ 也不能指望 Inno 的 `/CLOSEAPPLICATIONS`：它走 Restart Manager，RM 关应用是发
///      **WM_CLOSE**，而本应用的 WM_CLOSE 被 close-to-tray 逻辑吞掉了（正是 ① 那个毛病）
///      → RM 永远关不掉它，这条参数对本项目等于没用。
///   ⑤ 所以只能 `taskkill`：先礼貌请一次（不带 `/F`），等一会儿还不退就强杀。
///      应用无未保存状态、设置即时落盘，被杀不丢数据；`.iss` 的 `[Run]` 段随后会把它拉起来。
///
/// 2027-01-01：瘦包装在完整包上时不再直接拒绝 —— 先确认运行库齐备（InitializeSetup），
/// 再按差异清单把旧运行时文件移走再装（完整包 → 瘦包迁移）；清单缺失 / 路径非法 / 移走失败
/// 一律中止并还原，不会留下半完整半精简的目录。
/// </summary>
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  R: Integer;
  #ifdef Slim
  OldWasFull: Boolean;
  #endif
begin
  Result := '';

  #ifdef Slim
  OldWasFull := DirIsSelfContained(WizardDirValue);
  if DirExists(AddBackslash(WizardDirValue) + '.runtime-backup') or
     ((LayoutOf(WizardDirValue) = 0) and
      (HasRuntimeHint(WizardDirValue) or FileExists(AddBackslash(WizardDirValue) + 'ClassSoftwareHub.exe') or
       FileExists(AddBackslash(WizardDirValue) + 'ClassSoftwareHub.runtimeconfig.json'))) then
  begin
    Result := '安装状态异常或存在未处理备份。请保留 .runtime-backup 并使用完整包修复。';
    Exit;
  end;
  if OldWasFull and (not LoadMigrateManifest()) then
  begin
    Result := '此安装包缺少有效的迁移清单，请使用完整包更新。';
    Exit;
  end;
  if OldWasFull and (not SafeLocation(WizardDirValue) or not KnownLibrariesOnly(WizardDirValue) or not CheckPayload(WizardDirValue)) then
  begin
    Result := '检测到无法确认来源的运行库或路径，请使用完整包更新。';
    Exit;
  end;
  #endif

  if AppIsRunning() then
  begin
    // 交互式安装时问一声；应用内更新的静默安装不打扰，直接关
    if not WizardSilent() then
    begin
      if MsgBox('检测到 {#AppName} 正在运行，安装前需要先关闭它。' + #13#10 + #13#10 +
                '是否继续？', mbConfirmation, MB_YESNO) = IDNO then
      begin
        Result := '安装已取消：请先关闭 {#AppName} 再运行安装程序。';
        Exit;
      end;
    end;

    // ① 先好好请一次（用户若关掉了「关闭时收进托盘」，这一步它就自己退了）
    Exec('cmd.exe', '/c taskkill /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, R);
    Sleep(1500);

    // ② 还不退就强杀
    if AppIsRunning() then
    begin
      Exec('cmd.exe', '/c taskkill /F /IM {#AppExeName}', '', SW_HIDE, ewWaitUntilTerminated, R);
      Sleep(600);
    end;
  end;

  #ifdef Slim
  if OldWasFull then
  begin
    if (not WizardSilent()) and (MsgBox(
         '当前目录是自带运行库的完整安装。' + #13#10 + #13#10 +
         '继续将移除自带的运行时（约 50 MB），改为使用本机已安装的运行库；' +
         '之后更新包体积更小。原有设置与用户文件不受影响。' + #13#10 + #13#10 +
         '是否继续安装？', mbConfirmation, MB_YESNO) = IDNO) then
    begin
      Result := '安装已取消：保留原有的完整包安装。';
      Exit;
    end;

    if AppIsRunning() or (not MigrateMoveOut(WizardDirValue)) then
    begin
      Result := '无法安全迁移运行库，请保留现有文件及备份，改用完整包。';
      Exit;
    end;
  end;
  #endif
end;

{ 文件复制完成：迁移成功收尾，删掉旧运行时备份（失败时由 DeinitializeSetup 还原）。 }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  #ifdef Slim
  if CurStep = ssPostInstall then
    MigrateFinish();
  #endif
end;

{ 安装失败或被取消退出：若迁移已移走文件但没走到 ssPostInstall，移回原处。 }
procedure DeinitializeSetup();
begin
  #ifdef Slim
  if MigrateActive then
    MigrateRestore();
  #endif
end;

/// <summary>NT 内核号 → 用户认识的商品名（6.1 = Win7 这种对应关系别让用户自己翻译）。</summary>
function WindowsName(V: TWindowsVersion): String;
begin
  if (V.Major = 10) and (V.Build >= 22000) then
    Result := 'Windows 11'
  else if V.Major = 10 then
    Result := 'Windows 10'
  else if (V.Major = 6) and (V.Minor = 3) then
    Result := 'Windows 8.1'
  else if (V.Major = 6) and (V.Minor = 2) then
    Result := 'Windows 8'
  else if (V.Major = 6) and (V.Minor = 1) then
    Result := 'Windows 7'
  else if (V.Major = 6) and (V.Minor = 0) then
    Result := 'Windows Vista'
  else
    Result := Format('Windows %d.%d', [V.Major, V.Minor]);

  if V.ServicePackMajor > 0 then
    Result := Result + Format(' SP%d', [V.ServicePackMajor]);
end;

/// <summary>系统够不够跑 .NET 10 + WinUI3：要求 Windows 10 1809 及以上（build >= 17763）。</summary>
function SystemVersionOk(var Why: String): Boolean;
var
  V: TWindowsVersion;
begin
  GetWindowsVersionEx(V);
  Why := Format('%s（Build %d）', [WindowsName(V), V.Build]);

  if V.Major < 10 then
  begin
    Result := False;
    Exit;
  end;

  if V.Build < 17763 then
  begin
    Result := False;
    Exit;
  end;

  Result := True;
end;

function HasFramework(const Root, Fx, Dll: String): Boolean;
var
  F: TFindRec;
  Dir: String;
begin
  Result := False;
  if Root = '' then Exit;
  Dir := AddBackslash(Root) + 'shared\' + Fx + '\';
  if FindFirst(Dir + '10.*', F) then
  begin
    try
      repeat
        if (Pos('-', F.Name) = 0) and FileExists(Dir + F.Name + '\' + Dll) then
        begin
          Result := True;
          Exit;
        end;
      until not FindNext(F);
    finally
      FindClose(F);
    end;
  end;
end;

function HasDotNetPair(): Boolean;
var
  Roots: array[0..2] of String;
  I: Integer;
begin
  Result := False;
  Roots[0] := GetEnv('DOTNET_ROOT_X64');
  if Roots[0] = '' then Roots[0] := GetEnv('DOTNET_ROOT');
  Roots[1] := ExpandConstant('{commonpf64}\dotnet');
  Roots[2] := ExpandConstant('{localappdata}\Microsoft\dotnet');
  for I := 0 to 2 do
    if HasFramework(Roots[I], 'Microsoft.NETCore.App', 'coreclr.dll') and
       HasFramework(Roots[I], 'Microsoft.AspNetCore.App', 'Microsoft.AspNetCore.dll') then
    begin
      Result := True;
      Exit;
    end;
end;

/// <summary>
/// Windows App Runtime 框架包的版本（表2-5，2026-12-13；2026-12-24 晚恢复）。
///
/// <para>
/// 框架依赖（瘦包）靠系统里的 Windows App Runtime 才能加载 WinUI DLL。只查 .NET 的话，
/// 「.NET 齐了但没有 WinAppRuntime」的机器装上瘦包直接打不开（英文的 Windows App Runtime 框）。
/// </para>
/// <para>
/// 包名两种写法都要认：
/// <c>Microsoft.WindowsAppRuntime.1.8_8000.994.2142.0_x64__…</c>（版本在第二段）与
/// <c>Microsoft.WindowsAppRuntime.2_2.5.1.0_x64__…</c>（版本在第三段）。
/// </para>
/// </summary>
function AppRuntimeVersionOf(const PackageName: String; var Major, Minor: Integer): Boolean;
var
  Rest, First, Second, Third: String;
  P, Q, R: Integer;
begin
  Result := False;
  Rest := Copy(PackageName, Length('Microsoft.WindowsAppRuntime.') + 1, MaxInt);
  P := Pos('_', Rest);
  if P = 0 then Exit;

  First := Copy(Rest, 1, P - 1);

  if Pos('.', First) > 0 then
  begin
    // 写法 A：第一段就是 <major>.<minor>
    Q := Pos('.', First);
    Major := StrToIntDef(Copy(First, 1, Q - 1), -1);
    Minor := StrToIntDef(Copy(First, Q + 1, MaxInt), -1);
  end
  else
  begin
    // 写法 B：第一段是 <major>，完整版本在第二段（取它的前两段）
    Major := StrToIntDef(First, -1);
    Second := Copy(Rest, P + 1, MaxInt);
    Q := Pos('_', Second);
    if Q > 0 then Second := Copy(Second, 1, Q - 1);

    Third := Second;
    R := Pos('.', Third);
    if R > 0 then
    begin
      Third := Copy(Third, R + 1, MaxInt);
      R := Pos('.', Third);
      if R > 0 then Third := Copy(Third, 1, R - 1);
      Minor := StrToIntDef(Third, -1);
    end
    else
      Minor := 0;
  end;

  Result := (Major >= 0) and (Minor >= 0);
end;

/// <summary>扫一个 hive 的包仓库，把最高版的 Windows App Runtime 记进 BestMajor/BestMinor。</summary>
procedure ScanAppRuntime(const RootKey: Integer; var BestMajor, BestMinor: Integer);
var
  Names: TArrayOfString;
  I, Major, Minor: Integer;
begin
  if not RegGetSubkeyNames(RootKey,
       'Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages',
       Names) then
    Exit;

  for I := 0 to GetArrayLength(Names) - 1 do
  begin
    if Pos('Microsoft.WindowsAppRuntime.', Names[I]) <> 1 then Continue;
    if Pos('_x64_', Lowercase(Names[I])) = 0 then Continue;
    if not AppRuntimeVersionOf(Names[I], Major, Minor) then Continue;

    if (Major > BestMajor) or ((Major = BestMajor) and (Minor > BestMinor)) then
    begin
      BestMajor := Major;
      BestMinor := Minor;
    end;
  end;
end;

/// <summary>机器上有没有 Windows App Runtime 2.5 或更高（CSH 引的是 WindowsAppSDK 2.5.1）。</summary>
function HasWindowsAppRuntime(): Boolean;
var
  Major, Minor: Integer;
begin
  Major := 0;
  Minor := 0;
  ScanAppRuntime(HKCU, Major, Minor);
  ScanAppRuntime(HKLM64, Major, Minor);

  Result := (Major > 2) or ((Major = 2) and (Minor >= 5));
end;

/// <summary>
/// 有没有 VC++ 2015-2022 x64 运行库（表2-5）。
/// Windows App SDK 的 native DLL 依赖 VCRUNTIME140_1：.NET 齐了、这个缺了，一样起不来，
/// 而且连中文报错都没有。三个 DLL 都在才认（半套 VC++ 同样会失败）。
/// </summary>
function HasVcRuntime(): Boolean;
var
  Installed: Cardinal;
begin
  Result :=
    FileExists(ExpandConstant('{sys}\VCRUNTIME140.dll')) and
    FileExists(ExpandConstant('{sys}\VCRUNTIME140_1.dll')) and
    FileExists(ExpandConstant('{sys}\msvcp140.dll'));

  if Result then Exit;

  Result := RegQueryDWordValue(HKLM64,
    'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\X64', 'Installed', Installed)
    and (Installed = 1);
end;

/// <summary>系统里有没有 Evergreen WebView2 运行时（按机器装 / 按用户装都认）。</summary>
function HasWebView2(): Boolean;
var
  Ver: String;
begin
  Result :=
    RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', Ver) or
    RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', Ver) or
    RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\' + WebView2Client, 'pv', Ver);
end;

function OpenUrl(const Url: String): Boolean;
var
  Err: Integer;
begin
  Result := ShellExec('open', Url, '', '', SW_SHOWNORMAL, ewNoWait, Err);
end;

/// <summary>下载进度回调（这里不需要显示进度，直接放行）。</summary>
function OnWebView2Download(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  Result := True;
end;

/// <summary>试着自动下载并静默安装 WebView2 运行时（装不成就退回去打开下载页）。</summary>
procedure TryInstallWebView2();
var
  TmpFile: String;
  ResultCode: Integer;
begin
  TmpFile := ExpandConstant('{tmp}\WebView2Setup.exe');
  try
    DownloadTemporaryFile(WebView2Bootstrapper, TmpFile, '', @OnWebView2Download);
    if Exec(TmpFile, '/silent /install', '', SW_SHOW, ewWaitUntilTerminated, ResultCode)
       and (ResultCode = 0) then
    begin
      MsgBox('WebView2 运行时安装完成，接下来可以正常使用「提交软件」页面。', mbInformation, MB_OK);
      Exit;
    end;
    MsgBox('自动安装没成功（返回码 ' + IntToStr(ResultCode) + '），给你打开官方下载页，装好后重启本程序即可。',
           mbInformation, MB_OK);
  except
    MsgBox('没法自动下载 WebView2（可能没有网络）。给你打开官方下载页，装好后重启本程序即可。',
           mbInformation, MB_OK);
  end;
  OpenUrl(WebView2Page);
end;

function InitializeSetup(): Boolean;
var
  Why: String;
  Choice: Integer;
  // 只有瘦包才会用到（完整包里运行库是自带的，不需要检查）；不包 #ifdef 会报 Hint 未使用
  #ifdef Slim
  Missing: String;
  #endif
begin
  Result := True;

  // ── 1. 系统版本 ──────────────────────────────────────────────────
  if not SystemVersionOk(Why) then
  begin
    Choice := MsgBox(
      '这个应用跑不起来：它需要 Windows 10 1809（Build 17763）或更高版本。' + #13#10 +
      '你现在的系统是：' + Why + #13#10 + #13#10 +
      '不过别着急 —— 网页版在浏览器里（浏览器、手机都行）功能是一样的。' + #13#10 + #13#10 +
      '现在就打开网页版看看？',
      mbCriticalError, MB_YESNO);
    if Choice = IDYES then
      OpenUrl(WebUrl);
    Result := False;
    Exit;
  end;

  // ── 1.5 瘦包前置检查（2026-12-06；2026-12-13 补齐检测项，12-27 补 ASP.NET Core）────────────
  // 不含运行时的包要靠机器上已有的四样东西，缺一样装完就是打不开。
  // 与其装完弹一个英文的 .NET / Windows App Runtime 报错（用户看不懂，还以为软件坏了），不如在这里一次说全。
  #ifdef Slim
  Missing := '';
  if not HasDotNetPair() then
    Missing := Missing + #13#10 + '· 同一目录中的 .NET 10 基础运行时与 ASP.NET Core 10 运行时';
  if not HasWindowsAppRuntime() then
    Missing := Missing + #13#10 + '· Windows App Runtime 2.5 或更高';
  if not HasVcRuntime() then
    Missing := Missing + #13#10 + '· Microsoft Visual C++ 运行库（x64）';

  if Missing <> '' then
  begin
    // 安装尚未写入任何文件。保留现有版本，由更新器改用同版本完整包。
    if WizardSilent() then
    begin
      Log('缺少运行库，保留原安装：' + Missing);
      Result := False;
      Exit;
    end;

    Choice := MsgBox(
      Missing + #13#10 + #13#10 +
      '可以改用「含运行时」的完整安装包（体积更大，装完即可使用）。' + #13#10 + #13#10 +
      '现在手动打开下载页？',
      mbCriticalError, MB_YESNO);
    if Choice = IDYES then
      OpenUrl(ReleasesUrl);
    Result := False;
    Exit;
  end;
  #endif

  // ── 2. WebView2 运行时（可选组件）────────────────────────────────
  if (not WizardSilent()) and (not HasWebView2()) then
  begin
    Choice := MsgBox(
      '没检测到 WebView2 运行时。' + #13#10 +
      '它不是必须的：界面全是原生实现，只有在应用内显示网页时才会用到（例如从软件详情页打开官网）。' + #13#10 + #13#10 +
      '要现在自动下载安装吗？（选「否」会先继续安装，之后随时可以在设置或提示里再装）',
      mbConfirmation, MB_YESNO);
    if Choice = IDYES then
      TryInstallWebView2();
  end;
end;

// 「附加任务」页里「创建桌面快捷方式」的默认勾选状态：
//   · 首次安装 → 默认勾上（用户可自行取消）；
//   · 升级 → 尊重用户当前选择：桌面上还留着旧图标就勾上保留它，
//            用户之前删了就别再自动建回来（2026-10-17 Nick 反馈的 bug）。
// ⚠️ 静默升级（更新器）的 /TASKS 由 UpdateService 按同一逻辑给出，这里主要管交互式重跑时的预填；
//    WizardSelectTasks 在向导起始阶段调用，对静默安装同样生效（静默不显示该页，以程序设定为准）。
procedure InitializeWizard();
var
  IsUpdate, WantIcon: Boolean;
  UninstKey: String;
begin
  UninstKey := AppIdGuid + '_is1';
  IsUpdate :=
    RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + UninstKey) or
    RegKeyExists(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\' + UninstKey);

  if not IsUpdate then
    WantIcon := True   // 首次安装：默认创建桌面图标（用户可取消）
  else
    WantIcon := FileExists(ExpandConstant('{autodesktop}\{#AppName}.lnk')); // 升级：按现状保留

  if WantIcon then
    WizardSelectTasks('desktopicon')
  else
    WizardSelectTasks(''); // 当前只有 desktopicon 这一个任务；清空即不勾选它
end;
