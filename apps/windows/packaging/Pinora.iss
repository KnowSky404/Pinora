[Setup]
AppId={{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}
AppName=Pinora Native
AppVersion={#AppVersion}
AppPublisher=Pinora
DefaultDirName={localappdata}\Programs\Pinora Native
DefaultGroupName=Pinora Native
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
MinVersion=10.0.26100
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
AppMutex=Local\KnowSky404.Pinora.Native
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
Name: "{autoprograms}\Pinora Native"; Filename: "{app}\Pinora.exe"; WorkingDir: "{app}"

#ifdef LiteInstaller
[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{C904CA8C-9F4D-4EF4-81BE-33BF7BA557F2}_is1';
  SwitchMessage = 'Uninstall the self-contained edition of Pinora Native before installing the lightweight edition.';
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

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  PreviousPath: String;
begin
  Result := '';
  if (RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', PreviousPath) and
      (PreviousPath <> '') and FileExists(AddBackslash(PreviousPath) + 'coreclr.dll')) or
    FileExists(ExpandConstant('{app}\coreclr.dll')) then
    Result := SwitchMessage
  else if not HasDesktopRuntime then
    Result := RuntimeMessage;
  if Result <> '' then
    Log(Result);
end;
#endif

#ifndef LiteInstaller
[Code]
#endif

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
