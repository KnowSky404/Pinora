#define MainGuid "{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}"
#define PreviewGuid "{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}"
#define MainModelId "com.knowsky404.pinora"
#define PreviewModelId "com.knowsky404.pinora.preview"
#ifdef PinoraPreview
#define Product "Pinora Preview"
#define LocalProduct "Pinora 预览版"
#define InstallGuid PreviewGuid
#define OtherGuid MainGuid
#define ModelId PreviewModelId
#define OtherModelId MainModelId
#define StartupName "Pinora.Native.Preview"
#else
#define Product "Pinora"
#define LocalProduct "Pinora"
#define InstallGuid MainGuid
#define OtherGuid PreviewGuid
#define ModelId MainModelId
#define OtherModelId PreviewModelId
#define StartupName "Pinora.Native"
#endif
#define EscapedId "{" + InstallGuid

[Setup]
AppId={#EscapedId}
AppName={#Product}
AppVersion={#AppVersion}
AppPublisher=Pinora
DefaultDirName={localappdata}\Programs\{#ModelId}
DefaultGroupName={#Product}
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableFinishedPage=no
PrivilegesRequired=lowest
MinVersion=10.0.26100
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Serialize both installers while either can still select the same custom destination.
SetupMutex=Local\com.knowsky404.pinora.installer
UsePreviousAppDir=yes
UninstallDisplayName={#Product}
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
#ifdef LiteInstaller
OutputBaseFilename=Pinora-{#AppVersion}-windows-x64-setup-lite
#else
OutputBaseFilename=Pinora-{#AppVersion}-windows-x64-setup
#endif
VersionInfoProductName={#Product}
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
UninstallDisplayIcon={app}\Pinora.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#Product}"; Filename: "{app}\Pinora.exe"; WorkingDir: "{app}"; AppUserModelID: "{#ModelId}"

[Run]
Filename: "{app}\Pinora.exe"; Parameters: "--open-settings"; WorkingDir: "{app}"; Description: "{code:LaunchLabel}"; Flags: postinstall nowait unchecked skipifsilent runasoriginaluser

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#InstallGuid}_is1';
  OtherUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#OtherGuid}_is1';
  InstanceMutex = 'Local\KnowSky404.{#StartupName}';
  BusyMessage = '{#Product} is running. Exit it from the tray, then retry.';
#ifdef LiteInstaller
  SwitchMessage = 'Uninstall the self-contained edition of {#Product} before installing the lightweight edition.';
  RuntimeMessage = 'The lightweight edition requires the x64 .NET 10 Desktop Runtime. ' +
    'Install it from https://dotnet.microsoft.com/download/dotnet/10.0, or use the self-contained {#Product} installer.';

function HasRuntime(const Lines: TArrayOfString; const Framework: String): Boolean;
var
  Prefix, Version: String;
  Index, Separator, Patch: Integer;
begin
  Result := False;
  Prefix := Framework + ' 10.0.';
  for Index := 0 to GetArrayLength(Lines) - 1 do
  begin
    if Pos(Prefix, Lines[Index]) = 1 then
    begin
      Version := Copy(Lines[Index], Length(Prefix) + 1, Length(Lines[Index]));
      Separator := Pos(' ', Version);
      if Separator > 0 then
      begin
        Version := Copy(Version, 1, Separator - 1);
        Patch := StrToIntDef(Version, -1);
        if (Patch >= 0) and (IntToStr(Patch) = Version) then
        begin
          Result := True;
          Exit;
        end;
      end;
    end;
  end;
end;

function HasDesktopRuntime: Boolean;
var
  DotNetRoot, HostPath: String;
  ExitCode: Integer;
  Output: TExecOutput;
begin
  Result := False;
  if not RegQueryStringValue(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64',
    'InstallLocation', DotNetRoot) or (DotNetRoot = '') then
    DotNetRoot := ExpandConstant('{commonpf64}\dotnet');

  HostPath := AddBackslash(DotNetRoot) + 'dotnet.exe';
  if not FileExists(HostPath) then
    Exit;
  try
    if not ExecAndCaptureOutput(HostPath, '--list-runtimes', DotNetRoot, SW_SHOWNORMAL,
      ewWaitUntilTerminated, ExitCode, Output) then
      Exit;
  except
    Log('The x64 .NET host could not list installed runtimes.');
    Exit;
  end;

  Result := (ExitCode = 0) and not Output.Error and
    HasRuntime(Output.StdOut, 'Microsoft.NETCore.App') and
    HasRuntime(Output.StdOut, 'Microsoft.WindowsDesktop.App');
end;

#endif

var
  SetupGuard: THandle;

function CreateSetupGuard(Attributes: THandle; InitialOwner: Boolean; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function InstallPathAttributes(Name: String): LongInt;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function WindowProcess(Wnd: HWND; var PID: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function OpenProcess(Access: Cardinal; Inherit: Boolean; PID: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function QueryPath(Process: THandle; Flags: Cardinal; Buffer: String; var Size: Cardinal): Boolean;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function TerminateProcess(Process: THandle; Code: Cardinal): Boolean;
  external 'TerminateProcess@kernel32.dll stdcall';
function WaitForSingleObject(Process: THandle; Timeout: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

function LocalText(English, Chinese: String): String;
begin
  if (GetUILanguage and $3FF) = 4 then Result := Chinese else Result := English;
end;

function LaunchLabel(Param: String): String;
begin
  Result := LocalText('Open {#Product}', '打开 {#LocalProduct}');
end;

procedure ReleaseSetupGuard;
begin
  if SetupGuard <> 0 then
  begin
    CloseHandle(SetupGuard);
    SetupGuard := 0;
  end;
end;

procedure DeinitializeSetup;
begin
  ReleaseSetupGuard;
end;

function InstalledProcess(const Dir: String): THandle;
var
  Wnd: HWND;
  PID, Size: Cardinal;
  Image: String;
  Handle: THandle;
begin
  Result := 0;
  { The notification HWND is session-local. Never terminate by name or PID alone. }
#ifdef PinoraPreview
  Wnd := FindWindowByWindowName('Pinora Preview notifications');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora 预览版通知');
#else
  Wnd := FindWindowByWindowName('Pinora notifications');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora 通知');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora Native notifications');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora 原生版通知');
#endif
  if Wnd = 0 then Exit;
  if WindowProcess(Wnd, PID) = 0 then Exit;
  Handle := OpenProcess($101001, False, PID);
  if Handle = 0 then Exit;
  Size := 32768;
  SetLength(Image, Size);
  if QueryPath(Handle, 0, Image, Size) and
    PathSame(Copy(Image, 1, Size), AddBackslash(Dir) + 'Pinora.exe') then
    Result := Handle
  else
    CloseHandle(Handle);
end;

function StopInstalled(const Dir: String): Boolean;
var
  Handle: THandle;
begin
  Result := False;
  Handle := InstalledProcess(Dir);
  if Handle = 0 then Exit;
  try
    if MsgBox(LocalText(
      '{#Product} is running. End it and continue upgrading? Unsaved work will be lost. Choose No to save your work and exit from the tray first.',
      '{#LocalProduct} 正在运行。是否强制结束并继续升级？未保存的内容将丢失。选择“否”可先保存内容，再从托盘退出。'),
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    begin
      if (WaitForSingleObject(Handle, 0) = 0) or TerminateProcess(Handle, 0) then
        Result := WaitForSingleObject(Handle, 10000) = 0;
    end;
  finally
    CloseHandle(Handle);
  end;
end;

function PreviousDirectory: String;
begin
  if not RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Result) then Result := '';
end;

function PreviousVersion: String;
var
  Value: String;
  I: Integer;
begin
  Result := '';
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Value) then Exit;
  if (Value = '') or (Length(Value) > 64) then Exit;
  if Pos(Value[1], '0123456789') = 0 then Exit;
  for I := 1 to Length(Value) do
    if Pos(Value[I], '0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ.+-') = 0 then Exit;
  Result := Value;
end;

function InstallSummary: String;
var
  Previous: String;
begin
  if not RegKeyExists(HKCU, UninstallKey) then
    Result := LocalText('New installation', '全新安装') + '  ·  {#Product} {#AppVersion}'
  else
  begin
    Previous := PreviousVersion;
    if Previous = '{#AppVersion}' then
      Result := LocalText('Reinstall the same version', '同版本覆盖安装') + '  ·  {#Product} {#AppVersion}'
    else
    begin
      if Previous = '' then Previous := LocalText('Unknown version', '版本未知');
      Result := LocalText('Replace existing installation', '覆盖安装') +
        '  ·  {#Product} ' + Previous + '  →  {#AppVersion}';
    end;
  end;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo,
  MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
begin
  Result := InstallSummary + NewLine + NewLine + MemoDirInfo;
  if MemoGroupInfo <> '' then Result := Result + NewLine + NewLine + MemoGroupInfo;
  if MemoTasksInfo <> '' then Result := Result + NewLine + NewLine + MemoTasksInfo;
end;

function ComparableDir(const Dir: String): String;
begin
  Result := AddBackslash(ExpandFileName(PathConvertSuperToNormal(PathNormalizeSlashes(Dir))));
end;

function OrdinaryInstallPath(const Dir: String): Boolean;
var
  Current, Parent: String;
  Attributes, ErrorCode: LongInt;
begin
  { A junction in any component can redirect writes past the registered-folder check.
    A new installation may still need to create the final directory and its parents. }
  Result := False;
  Current := RemoveBackslashUnlessRoot(ComparableDir(Dir));
  while Current <> '' do
  begin
    Attributes := InstallPathAttributes(PathConvertNormalToSuper(Current));
    if Attributes = -1 then
    begin
      ErrorCode := DLLGetLastError;
      if (ErrorCode <> 2) and (ErrorCode <> 3) then Exit;
    end
    else if (Attributes and $400) <> 0 then Exit;  { FILE_ATTRIBUTE_REPARSE_POINT }
    Parent := ExtractFileDir(Current);
    if PathSame(Parent, Current) then Break;
    Current := Parent;
  end;
  Result := True;
end;

function Overlaps(const First, Second: String): Boolean;
begin
  Result := PathStartsWith(First, Second, True) or PathStartsWith(Second, First, True);
end;

function OtherChannelFolder(const Dir: String): Boolean;
var
  Target, Other: String;
begin
  { A partial uninstall can leave a registered directory without Pinora.exe. }
  Target := ComparableDir(Dir);
  Result := Overlaps(Target, ComparableDir(ExpandConstant('{localappdata}\Programs\{#OtherModelId}')));
  if Result or not RegKeyExists(HKCU, OtherUninstallKey) then Exit;
  Result := True;
  if not RegQueryStringValue(HKCU, OtherUninstallKey, 'InstallLocation', Other) then Exit;
  if not PathIsRooted(Other) then Exit;
  if not OrdinaryInstallPath(Other) then Exit;
  Other := ComparableDir(Other);
  Result := Overlaps(Target, Other) or Overlaps(GetShortName(Target), GetShortName(Other));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  PreviousPath: String;
begin
  Result := '';
  PreviousPath := PreviousDirectory;
  if not OrdinaryInstallPath(ExpandConstant('{app}')) then
    Result := LocalText('Choose a folder without links or inaccessible parent folders.',
      '请选择普通目录，安装目录及上级目录不能是链接或无法访问的目录。')
  else if OtherChannelFolder(ExpandConstant('{app}')) then
    Result := LocalText('Check both installation folders. Use separate locations without links.',
      '请检查两个版本的安装目录，使用独立且不含链接的目录。')
  else if (PreviousPath <> '') and not PathSame(RemoveBackslashUnlessRoot(PreviousPath),
      RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) then
    Result := LocalText('Upgrade in the existing folder or uninstall {#Product} first.',
      '请使用原安装目录升级，或先卸载 {#LocalProduct}。')
  else if (PreviousPath = '') and FileExists(ExpandConstant('{app}\Pinora.exe')) then
    Result := LocalText('The folder contains another copy of Pinora. Choose an empty folder.',
      '此目录中已有其他 Pinora 程序，请选择空目录。');
#ifdef LiteInstaller
  if Result = '' then
  begin
    if FileExists(ExpandConstant('{app}\coreclr.dll')) then
      Result := SwitchMessage
    else if not HasDesktopRuntime then
      Result := RuntimeMessage;
  end;
#endif
  if (Result = '') and CheckForMutexes(InstanceMutex) then
  begin
    Result := LocalText(BusyMessage, '{#LocalProduct} 正在运行，请从托盘退出后重试。');
    if not WizardSilent and (PreviousPath <> '') then
      if StopInstalled(PreviousPath) then Result := '';
  end;
  if Result = '' then
  begin
    { Keep the write guard only until setup has finished replacing the payload.
      The postinstall app checks this same named mutex before starting. }
    if SetupGuard = 0 then
      SetupGuard := CreateSetupGuard(0, False, 'Local\{#ModelId}.setup');
    if SetupGuard = 0 then
      Result := LocalText('Cannot secure the installation. Retry setup.', '无法锁定安装，请重试。')
    else if CheckForMutexes(InstanceMutex) then
    begin
      ReleaseSetupGuard;
      Result := BusyMessage;
    end;
    if Result = '' then Log('Pinora setup: ' + InstallSummary);
  end;
  if Result <> '' then Log(Result);
end;

function InitializeUninstall: Boolean;
begin
  if not OrdinaryInstallPath(ExpandConstant('{app}')) or
    OtherChannelFolder(ExpandConstant('{app}')) then
  begin
    Result := False;
    if not UninstallSilent then
      MsgBox(LocalText('Cannot confirm separate, unlinked installation folders. Uninstall cancelled.',
        '无法确认两个版本使用独立且不含链接的目录，已取消卸载。'), mbError, MB_OK);
    Exit;
  end;
  Result := not CheckForMutexes(InstanceMutex);
  if not Result and not UninstallSilent then
    MsgBox(LocalText(BusyMessage, '请从托盘退出 {#LocalProduct} 后再卸载。'), mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
#ifndef PinoraPreview
var
  Link: String;
  Shell, Shortcut: Variant;
#endif
begin
  if CurStep <> ssPostInstall then Exit;
  ReleaseSetupGuard;
#ifndef PinoraPreview
  Link := ExpandConstant('{autoprograms}\Pinora Native.lnk');
  if not FileExists(Link) then Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Shortcut := Shell.CreateShortcut(Link);
    if PathSame(Shortcut.TargetPath, ExpandConstant('{app}\Pinora.exe')) then
      DeleteFile(Link);
  except
    Log('Could not verify the previous shortcut. Kept it.');
  end;
#endif
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command, Expected: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Expected := '"' + ExpandConstant('{app}\Pinora.exe') + '" --launch-at-login';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run',
       '{#StartupName}', Command) and (CompareText(Command, Expected) = 0) then
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#StartupName}');
  end;
end;
