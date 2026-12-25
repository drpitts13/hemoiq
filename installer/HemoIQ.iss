; Built locally by Build-Installer.ps1 and in CI by .github/workflows/release.yml, which pass the
; version from the release tag: ISCC /DMyAppVersion=2.1.0 /DMyFileVersion=2.1.0.0 /DPublishDir=...
#define MyAppName "HemoIQ"
#ifndef MyAppVersion
#define MyAppVersion "2.0.0"
#endif
#ifndef MyFileVersion
#define MyFileVersion "2.0.0.0"
#endif
#define MyAppPublisher "HemoIQ"
#define MyAppExeName "HemoIQ.exe"
#ifndef PublishDir
#define PublishDir "..\HemoIQ\bin\Release\net8.0-windows\win-x64\publish"
#endif

[Setup]
AppId={{A8E3C4D1-7B2F-4E9A-91C6-3D5F8A0B2E17}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\HemoIQ
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
OutputDir=output
OutputBaseFilename=HemoIQ-Setup-{#MyAppVersion}
VersionInfoVersion={#MyFileVersion}
VersionInfoProductVersion={#MyFileVersion}
VersionInfoProductTextVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
Uninstallable=yes
#ifdef SignWithHemoiq
SignTool=hemoiq
SignedUninstaller=yes
#endif
#ifexist "..\HemoIQ\app.ico"
SetupIconFile=..\HemoIQ\app.ico
#endif
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
UninstallDisplayIcon={app}\{#MyAppExeName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Shortcuts and executables left by releases named "Antibody Panel Management System" / AntibodyPanels.
Type: files; Name: "{autoprograms}\Antibody Panel Management System.lnk"
Type: files; Name: "{autodesktop}\Antibody Panel Management System.lnk"
Type: files; Name: "{app}\AntibodyPanels.exe"
Type: files; Name: "{app}\AntibodyPanels.dll"
Type: files; Name: "{app}\AntibodyPanels.pdb"
Type: files; Name: "{app}\AntibodyPanels.deps.json"
Type: files; Name: "{app}\AntibodyPanels.runtimeconfig.json"

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
