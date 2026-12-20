#define MyAppName "Fleck"
#define MyAppVersion "1.0.3"
#define MyAppPublisher "Fleck"
#define MyAppURL "https://egeg-en.github.io/fleck/"
#define MyAppSupportURL "https://github.com/egeg-en/fleck"
#define MyAppExeName "Fleck.exe"

[Setup]
AppId={{8E9A3F21-4B6C-4C1D-9E2F-7F1EC4001003}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppSupportURL}
AppUpdatesURL=https://github.com/egeg-en/fleck/releases/latest
AppMutex=Local\Fleck_SingleInstance_v1
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\Share
OutputBaseFilename=FleckSetup
SetupIconFile=..\fleck.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
WizardStyle=modern
WizardImageFile=wizard_side.bmp
WizardSmallImageFile=wizard_small.bmp
Compression=lzma2/normal
SolidCompression=yes
CloseApplications=force
RestartApplications=no
VersionInfoVersion=1.0.3.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription=Fleck Setup — System Audio Recorder for Windows
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCopyright=Copyright (c) 2026 Ege

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\bin\Release\net48\{#MyAppExeName}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Comment: "Click. Record. Drop."
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Comment: "Click. Record. Drop."

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
