; installer/setup.iss
; Inno Setup script for POC Tracker

#define MyAppName "POC Tracker"
#define MyAppVersion "1.0.0" ; You can also automate this from your csproj
#define MyAppPublisher "Your Organization Name"
#define MyAppURL "https://github.com/kg4iae/POCTracker"
#define MyAppExeName "POCTracker.exe"

[Setup]
; NOTE: The value of AppId uniquely identifies this application.
; Do not use the same AppId value in installers for other applications.
AppId={{A1B2C3D4-E5F6-7890-ABCD-EF1234567890}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
; This installs per-user by default, which is safer and avoids admin prompts
DefaultDirName={localappdata}\{#MyAppName}
DefaultGroupName={#MyAppName}
; Create a desktop icon (optional, remove if not wanted)
[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; This pulls all files from the 'publish' folder created by the workflow
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
