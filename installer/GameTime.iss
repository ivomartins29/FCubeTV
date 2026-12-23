; Inno Setup 6 script. Build with installer\build.ps1, which publishes the app first.

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{6F1C3A52-8E4B-4D0A-9B27-3C5E1A7D9F40}
AppName=GameTime
AppVersion={#AppVersion}
AppVerName=GameTime {#AppVersion}
; Installs for the current user only, so no administrator prompt is needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\GameTime
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\GameTime.exe
OutputDir=Output
OutputBaseFilename=GameTime-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Removes files a previous version installed that this one no longer has.
Type: filesandordirs; Name: "{app}\Assets"

[Files]
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\GameTime"; Filename: "{app}\GameTime.exe"
Name: "{autodesktop}\GameTime"; Filename: "{app}\GameTime.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\GameTime.exe"; Description: "{cm:LaunchProgram,GameTime}"; Flags: nowait postinstall skipifsilent
