; Entryleaf Windows x64 Installer (Inno Setup 6.5 or later)
#ifndef AppVersion
  #define AppVersion "0.1.0-preview.1"
#endif
#ifndef SourceDir
  #define SourceDir "..\bin\publish\win-x64"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist"
#endif
#define LauncherPath AddBackslash(SourceDir) + "Entryleaf.exe"
#ifdef TestBadLauncher
  #ifndef IsolatedInstallCheck
    #error Mismatch tests require an isolated installer
  #endif
  #define LauncherHash "0000000000000000000000000000000000000000000000000000000000000000"
#else
  #define LauncherHash GetSHA256OfFile(LauncherPath)
#endif
#ifdef TestFinalLauncher
  #ifndef IsolatedInstallCheck
    #error Final verification tests require an isolated installer
  #endif
  #define InstalledLauncherHash "0000000000000000000000000000000000000000000000000000000000000000"
#else
  #define InstalledLauncherHash LauncherHash
#endif

[Setup]
#ifdef IsolatedInstallCheck
; Local packaging checks must not register, start, or update an installed product.
AppId=Entryleaf-Isolated-Check
PrivilegesRequired=lowest
DefaultDirName={tmp}\Entryleaf-Isolated-Check
UsePreviousAppDir=no
Uninstallable=no
CreateUninstallRegKey=no
CloseApplications=no
#else
AppId={{7D9E3A4B-2C1F-4B8E-9A6D-5E4F3C2B1A0E}
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\Entryleaf
CloseApplications=yes
#endif
AppName=Entryleaf
AppVersion={#AppVersion}
AppVerName=Entryleaf {#AppVersion}
AppPublisher=Entryleaf Contributors
AppPublisherURL=https://github.com/tzzs/Entryleaf
AppSupportURL=https://github.com/tzzs/Entryleaf/issues
AppUpdatesURL=https://github.com/tzzs/Entryleaf/releases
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
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
RestartApplications=no
DisableProgramGroupPage=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
#ifdef HasZhCN
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif

#ifndef IsolatedInstallCheck
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
#endif

[Files]
; Keep the public entry point unavailable until the complete runtime has been verified.
Source: "{#SourceDir}\Entryleaf.dll"; DestDir: "{app}"; Flags: ignoreversion; AfterInstall: AssemblyReplaced
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,\Entryleaf.dll,\Entryleaf.exe"; Flags: ignoreversion recursesubdirs createallsubdirs
; Hash on an external entry verifies the copy in Setup's temporary destination file
; before renaming it to Entryleaf.exe. On embedded entries it only runs at compile time.
Source: "{#LauncherPath}"; DestDir: "{tmp}"; DestName: "Entryleaf.stage"; Flags: ignoreversion deleteafterinstall
Source: "{tmp}\Entryleaf.stage"; DestDir: "{app}"; DestName: "Entryleaf.exe"; ExternalSize: {#FileSize(LauncherPath)}; Hash: "{#LauncherHash}"; Flags: external ignoreversion; Check: PublishLauncher; AfterInstall: HoldLauncher

#ifndef IsolatedInstallCheck
[Icons]
Name: "{autoprograms}\Entryleaf"; Filename: "{app}\Entryleaf.exe"; IconFilename: "{app}\Entryleaf.exe"
Name: "{autodesktop}\Entryleaf"; Filename: "{app}\Entryleaf.exe"; IconFilename: "{app}\Entryleaf.exe"; Tasks: desktopicon

[Run]
; Always launch Entryleaf as the non-elevated interactive user even after an admin Program Files install.
Filename: "{app}\Entryleaf.exe"; Description: "{cm:LaunchProgram,Entryleaf}"; Flags: nowait postinstall skipifsilent runasoriginaluser; Check: InstallComplete
#endif

[Code]
#include "LegacySymbols.iss"
#include "Upgrade.iss"

function DestinationAttributes(Name: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

// Inno can overwrite an earlier file before discovering a locked DLL. Check
// only the paths in the compiled package, before writing any application file.
function CheckDestination(const Relative: String; Folder: Boolean): String;
var
  Name: String;
  H: THandle;
  Info: TFileDetails;
begin
  Result := '';
  Name := AddBackslash(ExpandConstant('{app}')) + Relative;
  if not FileExists(Name) and not DirExists(Name) then Exit;
  if Folder then begin
    if DirExists(Name) and ((DestinationAttributes(Name) and $400) = 0) then Exit;
  end else begin
    // OPEN_EXISTING, GENERIC_WRITE | DELETE. Do not truncate or follow a link.
    H := OpenExisting(Name, $40010000, 0, 0, 3, $00200000, 0);
    if H <> THandle(-1) then begin
      try
        if SafeFile(H, Info) then Exit;
      finally
        CloseExisting(H);
      end;
    end;
  end;
  Log('Upgrade stopped before replacing files: ' + Relative);
  Result := 'Cannot safely update ' + Relative + '. Close Entryleaf and check the installation directory, then retry.';
end;

#dim Paths[16]
#dim Handles[16]
#dim Found[16]
#define Depth 0
#define VerifyInstalled 0
#sub InspectEntry
  #define private Entry FindGetFileName(Handles[Depth])
  #if (Entry != ".") && (Entry != "..")
    #if Pos("'", Entry)
      #error Unsupported character in a release file name
    #endif
    #if DirExists(AddBackslash(SourceDir) + Paths[Depth] + Entry)
      #if !VerifyInstalled
  Result := CheckDestination('{#Paths[Depth]}{#Entry}', True);
  if Result <> '' then Exit;
      #endif
      #expr Paths[Depth+1] = Paths[Depth] + Entry + "\"
      #expr Depth++
      #emit InspectDirectory
      #expr Depth--
    #elif LowerCase(ExtractFileExt(Entry)) != "pdb"
      #if !VerifyInstalled
  Result := CheckDestination('{#Paths[Depth]}{#Entry}', False);
  if Result <> '' then Exit;
      #elif (Depth > 0) || (LowerCase(Entry) != "entryleaf.exe")
  VerifyFile('{#Paths[Depth]}{#Entry}', '{#GetSHA256OfFile(AddBackslash(SourceDir) + Paths[Depth] + Entry)}');
      #endif
    #endif
  #endif
#endsub
#sub InspectDirectory
  #for {Handles[Depth] = Found[Depth] = FindFirst(AddBackslash(SourceDir) + Paths[Depth] + "*", faAnyFile); Found[Depth]; Found[Depth] = FindNext(Handles[Depth])} InspectEntry
  #if Handles[Depth]
    #call FindClose(Handles[Depth])
  #else
    #error Empty installation input
  #endif
#endsub

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not DirExists(ExpandConstant('{app}')) then Exit;
  if (DestinationAttributes(ExpandConstant('{app}')) and $400) <> 0 then begin
    Result := 'Choose a local installation directory that is not a link.';
    Exit;
  end;
  #expr Paths[0] = ""
  #emit InspectDirectory
  try
    BeginUpgrade;
  except
    ReleaseUpgrade;
    Result := 'Cannot safely begin the upgrade. Close Entryleaf and retry Setup.';
  end;
end;

function PublishLauncher: Boolean;
begin
  // Check may be called for the size estimate before any files are installed.
  Result := PayloadVerified;
  if Result or not AssemblyInstalled then Exit;
  try
    #expr VerifyInstalled = 1
    #emit InspectDirectory
    ReleaseLauncher;
    Log('Entryleaf runtime verified. Checking staged launcher.');
    PayloadVerified := True;
    Result := True;
  except
    Log('Payload verification failed. The launcher was withheld.');
  end;
end;
