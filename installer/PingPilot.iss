; PingPilot installer (Inno Setup 6).
; Build: publish first (build/publish.ps1), then run ISCC installer/PingPilot.iss.
; The installer is per-user by default and can be elevated by choosing "all users".

#define MyAppName "PingPilot"
#define MyAppVersion "2.0.0"
#define MyAppPublisher "PingPilot"
#define MyAppExeName "PingPilot.exe"
#define MyAppId "{{4E1C2A76-3A0B-4D7B-9C6E-8B2F1C5D7A10}"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\PingPilot
DefaultGroupName=PingPilot
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=PingPilot-Setup
SetupIconFile=..\src\PingPilot.App\Assets\PingPilot.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
MinVersion=10.0
VersionInfoVersion={#MyAppVersion}
VersionInfoDescription=PingPilot network diagnostics and optimization
VersionInfoProductName={#MyAppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\PingPilot"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall PingPilot"; Filename: "{uninstallexe}"
Name: "{autodesktop}\PingPilot"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Launch PingPilot"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
// User data lives in %LOCALAPPDATA%\PingPilot and is kept on uninstall so the history is not lost.
// Remove that folder manually to delete all local data.
