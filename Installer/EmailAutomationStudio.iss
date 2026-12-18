#define MyAppName "Email Automation Studio"
#define MyAppPublisher "Email Automation Studio"
#define MyAppExeName "EmailAutomationStudio.exe"
#define PublishFolder AddBackslash(SourcePath) + "..\publish\installer\win-x64\"
#define AppExePath PublishFolder + MyAppExeName

#if !FileExists(AppExePath) || !FileExists(PublishFolder + "EmailAutomationStudio.dll") || !FileExists(PublishFolder + "EmailAutomationStudio.deps.json") || !FileExists(PublishFolder + "EmailAutomationStudio.runtimeconfig.json")
  #error Desktop publish files are missing from publish\installer\win-x64. Publish with the InnoSetupWinX64 profile first.
#endif
#if !FileExists(PublishFolder + "e_sqlite3.dll") || !FileExists(PublishFolder + "hostfxr.dll") || !FileExists(PublishFolder + "coreclr.dll") || !FileExists(PublishFolder + "PresentationFramework.dll")
  #error The Desktop publish folder is missing SQLite or the .NET Desktop runtime. Republish with the InnoSetupWinX64 profile.
#endif
#define MyAppVersion GetVersionNumbersString(AppExePath)

[Setup]
AppId={{8D6B7E52-7F3E-4C1B-A8D5-5A2F8B413A91}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
VersionInfoVersion={#MyAppVersion}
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
Source: "{#PublishFolder}*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
