#define MyAppName "Email Automation Studio"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Email Automation Studio"
#define MyAppExeName "EmailAutomationStudio.exe"
#define PublishFolder AddBackslash(SourcePath) + "..\publish\win-x64"

#if !FileExists(PublishFolder + "\" + MyAppExeName)
  #error EmailAutomationStudio.exe is missing from publish\win-x64. Publish EmailAutomationStudio.Desktop with the InnoSetupWinX64 profile first.
#endif

[Setup]
AppId={{8D6B7E52-7F3E-4C1B-A8D5-5A2F8B413A91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=..\publish
OutputBaseFilename=EmailAutomationStudio-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#PublishFolder}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
