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
OutputBaseFilename=Pinora-{#AppVersion}-windows-x64-setup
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
