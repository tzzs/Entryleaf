; Entryleaf Windows x64 Installer (Inno Setup 6)
#ifndef AppVersion
  #define AppVersion "0.1.0-preview.1"
#endif
#ifndef SourceDir
  #define SourceDir "..\bin\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif

[Setup]
AppId={{7D9E3A4B-2C1F-4B8E-9A6D-5E4F3C2B1A0E}
AppName=Entryleaf
AppVersion={#AppVersion}
AppVerName=Entryleaf {#AppVersion}
AppPublisher=Entryleaf Contributors
AppPublisherURL=https://github.com/tzzs/Entryleaf
AppSupportURL=https://github.com/tzzs/Entryleaf/issues
AppUpdatesURL=https://github.com/tzzs/Entryleaf/releases
DefaultDirName={autopf}\Entryleaf
DefaultGroupName=Entryleaf
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=Entryleaf-{#AppVersion}-win-x64-setup
SetupIconFile=..\art\Entryleaf.ico
UninstallDisplayIcon={app}\Entryleaf.exe
UninstallDisplayName=Entryleaf
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#ifdef HasZhCN
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Entryleaf"; Filename: "{app}\Entryleaf.exe"; IconFilename: "{app}\Entryleaf.exe"
Name: "{autodesktop}\Entryleaf"; Filename: "{app}\Entryleaf.exe"; IconFilename: "{app}\Entryleaf.exe"; Tasks: desktopicon

[Run]
; Always launch Entryleaf as the non-elevated interactive user even after an admin Program Files install.
Filename: "{app}\Entryleaf.exe"; Description: "{cm:LaunchProgram,Entryleaf}"; Flags: nowait postinstall skipifsilent runasoriginaluser
