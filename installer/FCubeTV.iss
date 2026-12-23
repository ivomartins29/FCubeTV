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

[Types]
Name: "standard"; Description: "Channels and streams"
Name: "full"; Description: "Channels, streams and schedule"
Name: "custom"; Description: "Custom"; Flags: iscustom

[Components]
Name: "app"; Description: "FCube TV: 24/7 channels, saved streams and casting"; Types: standard full custom; Flags: fixed
Name: "schedule"; Description: "Schedule module: a timetable of programmes from an address you add"; Types: full

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[InstallDelete]
; Removes files a previous version installed that this one no longer has.
Type: filesandordirs; Name: "{app}\Assets"
; Put back below if the component is chosen.
Type: files; Name: "{app}\FCubeTV.Schedule.dll"
; The same, from when the app was called GameTime.
Type: files; Name: "{app}\GameTime.exe"
Type: files; Name: "{app}\GameTime.dll"
Type: files; Name: "{app}\GameTime.deps.json"
Type: files; Name: "{app}\GameTime.runtimeconfig.json"
Type: files; Name: "{autoprograms}\GameTime.lnk"
Type: files; Name: "{autodesktop}\GameTime.lnk"

[Files]
Source: "publish\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: app
Source: "publish-schedule\FCubeTV.Schedule.dll"; DestDir: "{app}"; Flags: ignoreversion; Components: schedule
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\FCube TV"; Filename: "{app}\FCubeTV.exe"
Name: "{autodesktop}\FCube TV"; Filename: "{app}\FCubeTV.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\FCubeTV.exe"; Description: "{cm:LaunchProgram,FCube TV}"; Flags: nowait postinstall skipifsilent

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#emit SetupSetting("AppId")}_is1';

{ Versions before the Schedule screen became optional always had it. Updating one of those keeps the screen
  if an address was saved for it. Later updates start from what was chosen last time. }
procedure InitializeWizard();
var
  Components: String;
  Source: AnsiString;
begin
  if (ExpandConstant('{param:components|}') <> '') or (ExpandConstant('{param:type|}') <> '') then
    exit;
  if not RegKeyExists(HKEY_CURRENT_USER, ExpandConstant(UninstallKey))
    or RegQueryStringValue(HKEY_CURRENT_USER, ExpandConstant(UninstallKey), 'Inno Setup: Selected Components', Components) then
    exit;
  if LoadStringFromFile(ExpandConstant('{userappdata}\FCubeTV\source.txt'), Source) and (Trim(String(Source)) <> '') then
  begin
    { "Channels, streams and schedule". Its handler ticks the components that go with it. }
    WizardForm.TypesCombo.ItemIndex := 1;
    WizardForm.TypesCombo.OnChange(WizardForm.TypesCombo);
  end;
end;
