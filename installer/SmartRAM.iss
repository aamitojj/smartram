#define MyAppName "SmartRAM"
#define MyAppVersion "0.8.0"
#define MyAppPublisher "SmartRAM"
#define MyAppExeName "SmartRAM.exe"
[Setup]
AppId={{CDE6B25E-3D9D-4A47-9E72-6F918B7A0D31}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\SmartRAM
DefaultGroupName=SmartRAM
OutputDir=..\installer-output
OutputBaseFilename=SmartRAM-Setup-{#MyAppVersion}-x64
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
UninstallDisplayIcon={app}\{#MyAppExeName}
CloseApplications=yes
RestartApplications=yes
UsePreviousAppDir=yes
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\SmartRAM"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\SmartRAM"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"
[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch SmartRAM"; Flags: nowait postinstall skipifsilent
[Code]
function InitializeSetup(): Boolean;
var InstalledVersion: String;
begin
  Result := True;
  if RegQueryStringValue(HKLM64, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{CDE6B25E-3D9D-4A47-9E72-6F918B7A0D31}_is1', 'DisplayVersion', InstalledVersion) then
    Log('SmartRAM installed version detected: ' + InstalledVersion);
end;
