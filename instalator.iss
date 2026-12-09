; Instalator bez uprawnien administratora. Budowany przez buduj.ps1 (/DNazwa, /DWersja).
; AppId, folder i wartosc autostartu sa stale: zmiana nazwy produktu aktualizuje te sama instalacje.
[Setup]
AppId={{9C0E6B4E-6F0B-4C1E-9C1B-5D3A1F7A2E41}
AppName={#Nazwa}
AppVersion={#Wersja}
AppPublisher=opeh
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\SongRequest
DisableDirPage=yes
DisableProgramGroupPage=yes
OutputDir=dist
OutputBaseFilename={#Nazwa}-Setup
SetupIconFile=ikona.ico
UninstallDisplayIcon={app}\SongRequest.exe
AppMutex=SongRequest-3042
WizardStyle=modern
Compression=lzma2
SolidCompression=yes

[Languages]
Name: "pl"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
pl.Autostart=Uruchamiaj razem z Windowsem
en.Autostart=Start with Windows

[Tasks]
Name: "pulpit"; Description: "{cm:CreateDesktopIcon}"
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked

[Files]
Source: "dist\SongRequest.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#Nazwa}"; Filename: "{app}\SongRequest.exe"
Name: "{userdesktop}\{#Nazwa}"; Filename: "{app}\SongRequest.exe"; Tasks: pulpit

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "SongRequest"; ValueData: """{app}\SongRequest.exe"" --w-tle"; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "SongRequest"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\SongRequest.exe"; Description: "{cm:LaunchProgram,{#Nazwa}}"; Flags: nowait postinstall skipifsilent
