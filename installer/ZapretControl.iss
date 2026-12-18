#define MyAppName "Zapret Control"
#ifndef MyAppVersion
  #define MyAppVersion "1.3.10"
#endif
#define MyAppPublisher "flare-award"
#define MyAppExeName "ZapretControl.exe"

[Setup]
AppId={{6DC08B0F-E221-4D42-98A3-ACB0509C4471}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\Zapret Control
DefaultGroupName=Zapret Control
PrivilegesRequired=admin
OutputDir=..\release-output
OutputBaseFilename=ZapretControl-Setup-{#MyAppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\app\host\app.ico
UninstallDisplayIcon={app}\ZapretControl.exe
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "..\release-stage\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Zapret Control"; Filename: "{app}\ZapretControl.exe"
Name: "{autodesktop}\Zapret Control"; Filename: "{app}\ZapretControl.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Создать ярлык на рабочем столе"; GroupDescription: "Дополнительные значки:"

[Run]
Filename: "{app}\ZapretControl.exe"; Description: "Запустить Zapret Control"; Flags: nowait postinstall skipifsilent
