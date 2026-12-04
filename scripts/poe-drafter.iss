; PoE Drafter — Branded Windows Installer Wizard (Inno Setup 6)
; Features: Branded matte charcoal & Tabula Rasa 6-Link wizard artwork, choose install location,
; per-user or all-users dialog, optional Desktop/Start Menu shortcuts,
; procedural PoE Drafter icon everywhere, clean Add/Remove Programs entry & uninstaller.

#ifndef AppVersion
  #define AppVersion "0.39.0"
#endif

#define AppName "PoE Drafter"
#define AppPublisher "PoE Drafter"
#define AppURL "https://github.com/poe-drafter/poe-drafter"
#define AppExeName "PoEDrafter.exe"
#define PublishDir "..\dist\publish"
#define IconPath "..\src\PoESlotOptimizer.App\Assets\poe-drafter.ico"

[Setup]
AppId={{8C2F4C1E-9B12-4F5A-8B77-29D4E68F3C11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoProductVersion={#AppVersion}
VersionInfoDescription={#AppName} Windows Installer
VersionInfoVersion={#AppVersion}.0
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
; Never inherit legacy "PoE Frontier" folder/Start Menu names from pre-rebrand installs
UsePreviousAppDir=no
UsePreviousGroup=no
AllowNoIcons=yes
DisableWelcomePage=no
DisableDirPage=no
DisableProgramGroupPage=no
DisableReadyPage=no
; Best-practice Windows 10/11 install scope: defaults to per-user (no UAC needed), lets user pick All Users if desired
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist\releases
OutputBaseFilename=PoE-Drafter-Installer-{#AppVersion}
SetupIconFile={#IconPath}
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}
WizardStyle=modern
WizardImageFile=assets\wizard-sidebar.bmp,assets\wizard-sidebar-200.bmp
WizardSmallImageFile=assets\wizard-small.bmp,assets\wizard-small-200.bmp
WizardImageStretch=yes
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SetupWindowTitle={#AppName} {#AppVersion} Installer
WelcomeLabel1=Welcome to {#AppName}
WelcomeLabel2=This installer will set up {#AppName} {#AppVersion} on your computer.%n%nIncludes Path of Building Community 3.30 data and live poe.ninja market pricing with no separate setup required.%n%nClick Next to choose your install location and shortcuts.
FinishedHeadingLabel={#AppName} is ready
FinishedLabelNoIcons={#AppName} {#AppVersion} has been installed on your computer.
FinishedLabel={#AppName} {#AppVersion} has been installed on your computer. Launch it using your shortcuts or right below.

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional shortcuts:"
Name: "startmenuicon"; Description: "Create a &Start Menu shortcut"; GroupDescription: "Additional shortcuts:"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: startmenuicon
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"; Tasks: startmenuicon
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent
