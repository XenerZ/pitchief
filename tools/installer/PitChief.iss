; PitChief installer (Inno Setup 6). Built by tools/installer/build.ps1, which passes /DAppVersion and /DSourceDir.
; Per-user install (no administrator rights) into %LOCALAPPDATA%\Programs\PitChief. User data (%APPDATA%\PitChief,
; %LOCALAPPDATA%\PitChief: settings, laps, own voices) is never touched by install, update or uninstall.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z (tools/installer/build.ps1 does).
#endif
#ifndef SourceDir
  #error Pass /DSourceDir=<dotnet publish folder> (tools/installer/build.ps1 does).
#endif

[Setup]
; Never change this GUID: it is how a new setup finds the installed PitChief and upgrades it in place.
AppId={{6F0B7C52-3D1A-4E8B-9C47-2A5D81E0B9F3}
AppName=PitChief
AppVersion={#AppVersion}
AppVerName=PitChief {#AppVersion}
AppPublisher=PitChief
DefaultDirName={autopf}\PitChief
DefaultGroupName=PitChief
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#SourcePath}..\..\artifacts
OutputBaseFilename=PitChief-Setup-{#AppVersion}
SetupIconFile={#SourcePath}..\..\assets\brand\pitchief.ico
UninstallDisplayIcon={app}\PitChief.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Updates run this setup silently while PitChief is open: close it through the Restart Manager.
CloseApplications=yes
RestartApplications=no
DisableProgramGroupPage=yes

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\PitChief"; Filename: "{app}\PitChief.exe"
Name: "{autodesktop}\PitChief"; Filename: "{app}\PitChief.exe"; Tasks: desktopicon

[Run]
; An interactive install offers to start PitChief; a silent one (an update from inside PitChief) starts it again.
Filename: "{app}\PitChief.exe"; Description: "{cm:LaunchProgram,PitChief}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\PitChief.exe"; Flags: nowait; Check: WizardSilent
