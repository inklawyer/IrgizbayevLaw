#define MyAppName "IRGIZBAYEV LAW"
#define MyAppVersion "1.4.0"
#define MyAppPublisher "IRGIZBAYEV LAW"
#define MyAppExeName "IrgizbayevLaw.App.exe"

[Setup]
AppId={{B4C65F10-44E2-4C12-A8D7-2A8E36B5D001}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\IrgizbayevLaw
DefaultGroupName={#MyAppName}
OutputDir=output
OutputBaseFilename=IrgizbayevLaw_Setup
ArchitecturesInstallIn64BitMode=x64
PrivilegesRequired=lowest
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные значки:"
