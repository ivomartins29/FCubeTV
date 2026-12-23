; Inno Setup 6 script. Build with installer\build.ps1, which publishes the app first.

#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

[Setup]
AppId={{6F1C3A52-8E4B-4D0A-9B27-3C5E1A7D9F40}
AppName=FCube TV
AppVersion={#AppVersion}
AppVerName=FCube TV {#AppVersion}
; Installs for the current user only, so no administrator prompt is needed.
PrivilegesRequired=lowest
DefaultDirName={autopf}\FCubeTV
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\FCubeTV.exe
OutputDir=Output
OutputBaseFilename=FCubeTV-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Removes files a previous version installed that this one no longer has.
Type: filesandordirs; Name: "{app}\Assets"
; The same, from when the app was called GameTime.
Type: files; Name: "{app}\GameTime.exe"
Type: files; Name: "{app}\GameTime.dll"
Type: files; Name: "{app}\GameTime.deps.json"
Type: files; Name: "{app}\GameTime.runtimeconfig.json"
Type: files; Name: "{autoprograms}\GameTime.lnk"
Type: files; Name: "{autodesktop}\GameTime.lnk"

[Files]
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\FCube TV"; Filename: "{app}\FCubeTV.exe"
Name: "{autodesktop}\FCube TV"; Filename: "{app}\FCubeTV.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FCubeTV.exe"; Description: "{cm:LaunchProgram,FCube TV}"; Flags: nowait postinstall skipifsilent
