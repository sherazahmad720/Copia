; Inno Setup script for Copia for Windows.
; Built by .github/workflows/windows.yml:  iscc /DAppVersion=1.2.3 /DSourceDir=<publish dir> Windows\installer\Copia.iss

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif

[Setup]
AppId={{5C1B7D2E-8C1B-4D0F-9E5C-6A3C0F2D7C11}
AppName=Copia
AppVersion={#AppVersion}
AppVerName=Copia {#AppVersion}
AppPublisher=Copia
DefaultDirName={localappdata}\Programs\Copia
DefaultGroupName=Copia
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputBaseFilename=Copia-Setup-{#AppVersion}
OutputDir=..\..\dist
SetupIconFile=copia.ico
UninstallDisplayIcon={app}\Copia.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Copia"; Filename: "{app}\Copia.exe"
Name: "{autodesktop}\Copia"; Filename: "{app}\Copia.exe"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: unchecked

[Registry]
; Start with Windows (the app can turn this off in Settings)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Copia"; ValueData: """{app}\Copia.exe"" --background"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Copia.exe"; Description: "Launch Copia"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill"; Parameters: "/IM Copia.exe /F"; Flags: runhidden; RunOnceId: "KillCopia"

[UninstallDelete]
; Browser bridge registration lives in HKCU; remove the manifest file. User data in %APPDATA%\Copia is kept.
Type: files; Name: "{userappdata}\Copia\com.copia.bridge.json"
