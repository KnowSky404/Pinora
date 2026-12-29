#define OtherModelId "com.knowsky404.pinora.preview"

[Setup]
AppId={{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}
AppName=Pinora
AppVersion={#AppVersion}
AppPublisher=Pinora
DefaultDirName={localappdata}\Programs\com.knowsky404.pinora
DefaultGroupName=Pinora
DisableProgramGroupPage=yes
DisableReadyPage=no
DisableFinishedPage=no
PrivilegesRequired=lowest
MinVersion=10.0.26100
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
SetupMutex=Local\com.knowsky404.pinora.installer
UsePreviousAppDir=yes
UninstallDisplayName=Pinora
CloseApplications=no
RestartApplications=no
OutputDir={#OutputDir}
#ifdef LiteInstaller
OutputBaseFilename=Pinora-{#AppVersion}-windows-x64-setup-lite
#else
OutputBaseFilename=Pinora-{#AppVersion}-windows-x64-setup
#endif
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
Name: "{autoprograms}\Pinora"; Filename: "{app}\Pinora.exe"; WorkingDir: "{app}"; AppUserModelID: "com.knowsky404.pinora"

[Run]
Filename: "{app}\Pinora.exe"; Parameters: "--open-settings"; WorkingDir: "{app}"; Description: "{code:LaunchLabel}"; Flags: postinstall nowait unchecked skipifsilent runasoriginaluser

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1';
  OtherUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{BAA57EBF-3B89-4B2A-9670-111C0DCF70CF}_is1';
  InstanceMutex = 'Local\KnowSky404.Pinora.Native';
  BusyMessage = 'Pinora is running. Exit it from the tray, then retry.';
#ifdef LiteInstaller
  SwitchMessage = 'Uninstall the self-contained edition of Pinora before installing the lightweight edition.';
  RuntimeMessage = 'The lightweight edition requires the x64 .NET 10 Desktop Runtime. ' +
    'Install it from https://dotnet.microsoft.com/download/dotnet/10.0, or use the self-contained Pinora installer.';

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
  Result := LocalText('Open Pinora', '打开 Pinora');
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
  Wnd := FindWindowByWindowName('Pinora notifications');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora 通知');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora Native notifications');
  if Wnd = 0 then Wnd := FindWindowByWindowName('Pinora 原生版通知');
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
      'Pinora is running. End it and continue upgrading? Unsaved work will be lost. Choose No to save your work and exit from the tray first.',
      'Pinora 正在运行。是否强制结束并继续升级？未保存的内容将丢失。选择“否”可先保存内容，再从托盘退出。'),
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
    Result := LocalText('New installation', '全新安装') + '  ·  Pinora {#AppVersion}'
  else
  begin
    Previous := PreviousVersion;
    if Previous = '{#AppVersion}' then
      Result := LocalText('Reinstall the same version', '同版本覆盖安装') + '  ·  Pinora {#AppVersion}'
    else
    begin
      if Previous = '' then Previous := LocalText('Unknown version', '版本未知');
      Result := LocalText('Replace existing installation', '覆盖安装') +
        '  ·  Pinora ' + Previous + '  →  {#AppVersion}';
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

#include "ChannelFolders.iss"

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  PreviousPath: String;
begin
  Result := '';
  PreviousPath := PreviousDirectory;
  if not SeparateInstallFolders(ExpandConstant('{app}')) then
    Result := LocalText('Check the Pinora and Preview installation paths. Choose separate folders without links.',
      '请检查 Pinora 和预览版的安装路径，使用独立且不含链接的目录。')
  else if (PreviousPath <> '') and not PathSame(RemoveBackslashUnlessRoot(PreviousPath),
      RemoveBackslashUnlessRoot(ExpandConstant('{app}'))) then
    Result := LocalText('Upgrade in the existing folder or uninstall Pinora first.',
      '请使用原安装目录升级，或先卸载 Pinora。')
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
    Result := LocalText(BusyMessage, 'Pinora 正在运行，请从托盘退出后重试。');
    if not WizardSilent and (PreviousPath <> '') then
      if StopInstalled(PreviousPath) then Result := '';
  end;
  if Result = '' then
  begin
    { Keep the write guard only until setup has finished replacing the payload.
      The postinstall app checks this same named mutex before starting. }
    if SetupGuard = 0 then
      SetupGuard := CreateSetupGuard(0, False, 'Local\com.knowsky404.pinora.setup');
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
  Result := not CheckForMutexes(InstanceMutex);
  if not Result and not UninstallSilent then
    MsgBox(LocalText(BusyMessage, '请从托盘退出 Pinora 后再卸载。'), mbError, MB_OK);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Link: String;
  Shell, Shortcut: Variant;
begin
  if CurStep <> ssPostInstall then Exit;
  ReleaseSetupGuard;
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
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command, Expected: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    Expected := '"' + ExpandConstant('{app}\Pinora.exe') + '" --launch-at-login';
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run',
       'Pinora.Native', Command) and (CompareText(Command, Expected) = 0) then
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'Pinora.Native');
  end;
end;
