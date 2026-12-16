#ifndef AppVersion
  #define AppVersion "4.9.3"
#endif

#define AppName "TexStudio OCR"
#define AppExeName "TexStudio.exe"

[Setup]
AppId={{8D4F5B55-6C0E-4C55-9B4D-2E7F1F5A9C11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=TexStudio
AppPublisherURL=https://github.com/Louaq/TexStudio
AppSupportURL=https://github.com/Louaq/TexStudio
AppUpdatesURL=https://github.com/Louaq/TexStudio/releases
SetupIconFile=..\Assets\logo.ico
DefaultDirName={autopf}\TexStudio
DefaultGroupName=TexStudio OCR
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\installer-out
OutputBaseFilename=TexStudio-WinUI-{#AppVersion}-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
CloseApplications=yes
UninstallDisplayIcon={app}\{#AppExeName}
VersionInfoVersion={#AppVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional tasks:"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb,temp\*,logs\*"

[Icons]
Name: "{autoprograms}\TexStudio OCR"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\TexStudio OCR"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch TexStudio OCR"; Flags: nowait postinstall skipifsilent
