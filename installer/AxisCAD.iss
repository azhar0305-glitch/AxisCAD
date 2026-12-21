; AxisCAD per-user installer (Inno Setup 6). Built by scripts/package.ps1, which passes:
;   /DAppVersion=1.0.0-rc.4  /DAppNumericVersion=1.0.0.0  /DPublishDir=<self-contained publish folder>  /DOutputDir=<folder>
; Decisions (D-033, D-034): no administrator rights, installs to %LOCALAPPDATA%\Programs\AxisCAD, unsigned,
; no licence page (MIT, D-058; LICENSE is installed with the program). Uninstall never touches drawings; it asks before removing preferences
; or recovery data, and keeps both when run silently.

#ifndef AppVersion
  #error AppVersion must be defined (run scripts/package.ps1)
#endif
#ifndef AppNumericVersion
  #error AppNumericVersion must be defined
#endif
#ifndef PublishDir
  #error PublishDir must be defined
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{99F2AFC2-3B9E-4290-BDFB-2A861D757933}
AppName=AxisCAD
AppVersion={#AppVersion}
AppVerName=AxisCAD {#AppVersion}
AppPublisher=AxisCAD project
AppCopyright=Copyright (c) 2026 AxisCAD contributors. MIT License.
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductVersion={#AppNumericVersion}
VersionInfoProductTextVersion={#AppVersion}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=
DefaultDirName={autopf}\AxisCAD
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
ChangesAssociations=yes
; Setup and Uninstall ask the user to close AxisCAD while it runs (src/AxisCAD.Desktop/RunningMarker.cs, D-059).
AppMutex=AxisCAD.Running
SetupIconFile=..\src\AxisCAD.Desktop\Assets\AxisCAD.ico
UninstallDisplayIcon={app}\AxisCAD.exe
UninstallDisplayName=AxisCAD {#AppVersion}
OutputDir={#OutputDir}
OutputBaseFilename=AxisCAD-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Fixed timestamps on installed files, so the same build gives the same installed files.
TouchDate=2026-12-17
TouchTime=00:00:00
TimeStampsInUTC=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "associate"; Description: "Open .axcad drawings with AxisCAD"; GroupDescription: "File types:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\AxisCAD"; Filename: "{app}\AxisCAD.exe"; Comment: "AxisCAD 2D drafting"
Name: "{autodesktop}\AxisCAD"; Filename: "{app}\AxisCAD.exe"; Tasks: desktopicon

[Registry]
; HKA = HKEY_CURRENT_USER for a per-user installation. Only AxisCAD's own keys are removed on uninstall.
Root: HKA; Subkey: "Software\Classes\.axcad\OpenWithProgids"; ValueType: string; ValueName: "AxisCAD.Drawing"; ValueData: ""; Flags: uninsdeletevalue; Tasks: associate
Root: HKA; Subkey: "Software\Classes\.axcad"; ValueType: string; ValueName: ""; ValueData: "AxisCAD.Drawing"; Flags: uninsdeletevalue; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AxisCAD.Drawing"; ValueType: string; ValueName: ""; ValueData: "AxisCAD drawing"; Flags: uninsdeletekey; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AxisCAD.Drawing\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\AxisCAD.exe,0"; Tasks: associate
Root: HKA; Subkey: "Software\Classes\AxisCAD.Drawing\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\AxisCAD.exe"" ""%1"""; Tasks: associate

[Run]
Filename: "{app}\AxisCAD.exe"; Description: "Start AxisCAD"; Flags: nowait postinstall skipifsilent

[Code]
procedure OfferRemoval(const Folder, What: String);
begin
  if DirExists(Folder) then
    if MsgBox('Also remove ' + What + '?' + #13#10#13#10 + Folder + #13#10#13#10 +
              'Your drawings are not stored there and are not affected either way.',
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(Folder, True, True, True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  { Silent uninstalls keep everything. Program files are already gone at this point. }
  if (CurUninstallStep = usPostUninstall) and not UninstallSilent then
  begin
    OfferRemoval(ExpandConstant('{userappdata}\AxisCAD'),
      'your AxisCAD preferences, recent-drawings list and plot profiles');
    OfferRemoval(ExpandConstant('{localappdata}\AxisCAD'),
      'AxisCAD recovery copies and diagnostic logs (recovery copies can hold unsaved work from a crash)');
  end;
end;
