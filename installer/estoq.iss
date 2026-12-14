; Inno Setup script for the estoq Windows installer.
; Built by scripts/build-installer.ps1 (and by .github/workflows/release.yml), never by hand:
;   iscc /DAppVersion=0.1.0 /DSourceDir=<publish folder> /DOutputDir=<folder> installer\estoq.iss
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #error SourceDir is required (the folder produced by dotnet publish).
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
; Fixed id: keeps upgrades and the uninstaller tied to the same app. Never change it.
AppId={{6F1D2B7E-4C3A-4B8E-9E52-7A1C0D5E3F41}
AppName=estoq
AppVersion={#AppVersion}
AppPublisher=estoq
AppPublisherURL=https://github.com/christian-jaimes/estoq
DefaultDirName={autopf}\estoq
DefaultGroupName=estoq
DisableProgramGroupPage=yes
OutputDir={#OutputDir}
OutputBaseFilename=estoq-setup-{#AppVersion}
UninstallDisplayIcon={app}\estoq.exe
SetupIconFile={#SourceDir}\..\..\src\estoq.App\Assets\estoq.ico
; Per-user by default (no administrator prompt); the user can choose "for all users" in the first dialog.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Branded look: dark panel with the gold logo (left, shown on the welcome and finish pages) and the Q mark (top right).
; Images are in installer\wizard (generated from the app logos, same dark #1F1C18 and gold #B7985E as the app).
DisableWelcomePage=no
WizardImageFile=wizard\panel-100.bmp,wizard\panel-125.bmp,wizard\panel-150.bmp,wizard\panel-200.bmp
WizardSmallImageFile=wizard\small-55.bmp,wizard\small-69.bmp,wizard\small-83.bmp,wizard\small-110.bmp
; Closes a running estoq (it may be hidden in the tray) before replacing files, and reopens it after an upgrade.
CloseApplications=yes
RestartApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#ifdef WithSpanish
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\estoq"; Filename: "{app}\estoq.exe"
Name: "{autodesktop}\estoq"; Filename: "{app}\estoq.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\estoq.exe"; Description: "{cm:LaunchProgram,estoq}"; Flags: nowait postinstall skipifsilent

; Uninstalling removes the program only. The store data (%ProgramData%\estoq: database, product pictures, backups) is kept on purpose.
