// An interrupted upgrade must not leave the old launcher starting a mixture of
// assemblies. The vault and preferences are never part of this file list.
var
  PreviousLauncher, InstalledLauncher: THandle;
  AssemblyInstalled, PayloadVerified, Completed: Boolean;
  PackageDigests: TStringList;

procedure BeginUpgrade;
var
  Name: String;
  H: THandle;
  Info: TFileDetails;
begin
  Name := ExpandConstant('{app}\Entryleaf.exe');
  if FileExists(Name) then begin
    H := OpenExisting(Name, $80010000, 0, 0, 3, $00200000, 0);
    if H = THandle(-1) then RaiseException('Close Entryleaf and retry Setup.');
    PreviousLauncher := H;
    if not SafeFile(H, Info) or not DeleteOnClose(H, 1) then
      RaiseException('Cannot safely replace the application launcher.');
  end;
  try
    FindLegacySymbols;
  except
    Log('Unable to verify legacy symbols, leaving them in place');
  end;
  // On abrupt process exit Windows closes these handles. On an ordinary
  // failure before the first replacement we cancel both dispositions below.
  if (LegacySymbols <> 0) and not DeleteOnClose(LegacySymbols, 1) then
    RaiseException('Cannot retire verified legacy symbols. Close Entryleaf and retry.');
end;

procedure AssemblyReplaced;
begin
  PackageDigests := TStringList.Create;
  AssemblyInstalled := True;
end;

procedure ReleaseLauncher;
begin
  if PreviousLauncher <> 0 then begin
    CloseExisting(PreviousLauncher);
    PreviousLauncher := 0;
  end;
end;

function LauncherStageName(Param: String): String;
var
  Session: AnsiString;
begin
  // Stable across Check/AfterInstall in one Setup instance. A pre-existing
  // temporary name is never overwritten or registered for later deletion.
  Session := AnsiString(ExtractFileName(ExpandConstant('{tmp}')));
  Result := 'is-' + Uppercase(Copy(GetSHA256OfString(Session), 1, 10)) + '.tmp';
end;

function SetLauncherName(H: THandle; Kind: Integer; Info: String; Size: LongWord): Boolean;
  external 'SetFileInformationByHandle@kernel32.dll stdcall';

function PublishHeldFile(H: THandle; const Name: String): Boolean;
var
  Info: String;
  Prefix: Integer;
begin
  Result := False;
  if (Name = '') or (Length(Name) > 32767) then Exit;
  // FILE_RENAME_INFO has a zero ReplaceIfExists flag and NULL RootDirectory.
  // The byte count follows at offset 8 in x86 Setup, 16 in native x64 Setup.
  // Layout depends on Setup's process, not on the 64-bit install mode.
  Prefix := 4;
  #if Ver >= EncodeVer(7, 0, 0)
  if IsCurrentProcess64Bit then Prefix := 8;
  #endif
  Info := StringOfChar(#0, Prefix) + Chr(Length(Name) * 2) + #0 + Name + #0;
  Result := SetLauncherName(H, 3, Info, Length(Info) * 2); // FileRenameInfo
end;

#ifdef TestFinalLauncher
function LauncherFault: String;
begin
  Result := ExpandConstant('{param:LauncherFault|digest}');
end;
#endif

// A failed open, metadata check or disposition can only leave an inert
// temporary name. Never reopen a failed pathname to remove an unknown file.
procedure HoldLauncher;
var
  H: THandle;
  Info: TFileDetails;
  Name: String;
  Access, ExpectedSize: LongWord;
  #ifdef TestFinalLauncher
  Blocker: THandle;
  #endif
begin
  Name := ExpandConstant(CurrentFilename);
  if (not PayloadVerified) or (InstalledLauncher <> 0) or
     (CompareText(Name, AddBackslash(ExpandConstant('{app}')) + LauncherStageName('')) <> 0) then Exit;
  Access := $80010000;
  ExpectedSize := {#FileSize(LauncherPath)};
  #ifdef TestFinalLauncher
  if LauncherFault = 'length' then ExpectedSize := ExpectedSize + 1;
  if LauncherFault = 'disposition' then Access := $80000000; // no DELETE access
  Blocker := THandle(-1);
  if LauncherFault = 'lock' then begin
    Blocker := OpenExisting(Name, $80000000, 1, 0, 3, $00200000, 0);
    if Blocker = THandle(-1) then RaiseException('Cannot place test lock');
  end;
  #endif
  H := OpenExisting(Name, Access, 0, 0, 3, $00200000, 0);
  #ifdef TestFinalLauncher
  if Blocker <> THandle(-1) then CloseExisting(Blocker);
  #endif
  if H = THandle(-1) then begin
    Log('Cannot obtain exclusive access to the staged launcher');
    Exit;
  end;
  if not SafeFile(H, Info) or (Info.SizeHigh <> 0) or (Info.SizeLow <> ExpectedSize) then begin
    CloseExisting(H);
    Log('Unexpected staged launcher type or length');
    Exit;
  end;
  if not DeleteOnClose(H, 1) then begin
    CloseExisting(H);
    Log('Cannot safely hold the staged launcher');
    Exit;
  end;
  InstalledLauncher := H;
end;

procedure CloseInstalledLauncher;
begin
  if InstalledLauncher <> 0 then begin
    CloseExisting(InstalledLauncher);
    InstalledLauncher := 0;
  end;
end;

#ifndef IsolatedInstallCheck
// The install log knows only the temporary name. An unconditional cleanup
// rule for the executable could delete a different file after a failed rename.
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  H: THandle;
  Info: TFileDetails;
  Bytes: AnsiString;
begin
  if CurUninstallStep <> usUninstall then Exit;
  H := OpenExisting(ExpandConstant('{app}\Entryleaf.exe'), $80010000, 0, 0, 3, $00200000, 0);
  if H = THandle(-1) then begin
    Log('Launcher missing or busy. No launcher removed.');
    Exit;
  end;
  try
    try
      if SafeFile(H, Info) and (Info.SizeHigh = 0) and (Info.SizeLow = {#FileSize(LauncherPath)}) then begin
        ReadHeldFile(H, Info.SizeLow, Bytes);
        if CompareText(GetSHA256OfString(Bytes), '{#LauncherHash}') = 0 then begin
          if DeleteOnClose(H, 1) then begin
            Log('Removed verified application launcher');
            Exit;
          end;
        end;
      end;
      Log('Launcher changed or could not be retired. Leaving it in place.');
    except
      Log('Cannot verify application launcher. Leaving it in place.');
    end;
  finally
    CloseExisting(H);
  end;
end;
#endif

procedure CompleteLauncher;
var
  Bytes: AnsiString;
  Digest, Expected, Destination: String;
begin
  if InstalledLauncher = 0 then Exit;
  try
    ReadHeldFile(InstalledLauncher, {#FileSize(LauncherPath)}, Bytes);
    Digest := GetSHA256OfString(Bytes);
    Expected := '{#LauncherHash}';
    Destination := ExpandConstant('{app}\Entryleaf.exe');
    #ifdef TestFinalLauncher
    if LauncherFault = 'digest' then Expected := StringOfChar('0', 64);
    // Exercise the no-overwrite guard against our own verified payload.
    if LauncherFault = 'conflict' then Destination := ExpandConstant('{app}\Entryleaf.dll');
    #endif
    if CompareText(Digest, Expected) <> 0 then begin
      Log('Final launcher digest mismatch. Launcher withheld.');
      Exit;
    end;
    PackageDigests.Add(Digest);
    if not DeleteOnClose(InstalledLauncher, 0) then Exit;
    if not PublishHeldFile(InstalledLauncher, Destination) then begin
      DeleteOnClose(InstalledLauncher, 1);
      Log('Cannot safely publish verified launcher');
      Exit;
    end;
    Completed := True;
    Log('Entryleaf installation verified');
  finally
    CloseInstalledLauncher;
  end;
end;

procedure VerifyFile(const Relative, Digest: String);
var
  Path: String;
begin
  Path := AddBackslash(ExpandConstant('{app}')) + Relative;
  if CompareText(GetSHA256OfFile(Path), Digest) <> 0 then begin
    Log('Incorrect installed file: ' + Relative);
    RaiseException('Verification failed for ' + Relative);
  end;
  PackageDigests.Add(Digest);
end;

// Inno can leave a temporary uninstaller or runtime file after a crash.
// Only retire an exact duplicate of a verified file. Unknown or incomplete
// files are deliberately left alone.
procedure CheckTemporaryCopy(const Name: String);
var
  H: THandle;
  I: Integer;
  Info: TFileDetails;
  Bytes: AnsiString;
begin
  if (Length(Name) <> 17) or (Copy(Name, 1, 3) <> 'is-') or (Copy(Name, 14, 4) <> '.tmp') then Exit;
  for I := 4 to 13 do
    if Pos(Name[I], '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ') = 0 then Exit;
  H := OpenExisting(AddBackslash(ExpandConstant('{app}')) + Name, $80010000, 0, 0, 3, $00200000, 0);
  if H = THandle(-1) then Exit;
  try
    if not SafeFile(H, Info) or (Info.SizeHigh <> 0) or
       (Info.SizeLow < 1024) or (Info.SizeLow > 16777216) then Exit;
    ReadHeldFile(H, Info.SizeLow, Bytes);
    if (PackageDigests.IndexOf(GetSHA256OfString(Bytes)) >= 0) and DeleteOnClose(H, 1) then
      Log('Retired identical temporary copy of a verified installation file');
  finally
    CloseExisting(H);
  end;
end;

procedure RemoveIdenticalCopies;
var
  Item: TFindRec;
begin
  if not FindFirst(ExpandConstant('{app}\is-??????????.tmp'), Item) then Exit;
  try
    try
      #ifndef IsolatedInstallCheck
      PackageDigests.Add(GetSHA256OfFile(ExpandConstant('{uninstallexe}')));
      #endif
      repeat
        CheckTemporaryCopy(Item.Name);
      until not FindNext(Item);
    except
      Log('Cannot verify temporary file, leaving it in place');
    end;
  finally
    FindClose(Item);
  end;
end;

function InstallComplete: Boolean;
begin
  Result := Completed;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    if PayloadVerified then begin
      try
        CompleteLauncher;
      except
        Log('Launcher verification failed');
      end;
    end;
    if not Completed then
      SuppressibleMsgBox('Installation is incomplete. Do not launch Entryleaf. Run Setup again to repair it.', mbError, MB_OK, IDOK);
  end;
  if (CurStep = ssDone) and Completed then RemoveIdenticalCopies;
end;

function GetCustomSetupExitCode: Integer;
begin
  if Completed then Result := 0 else Result := 21;
end;

procedure ReleaseUpgrade;
begin
  if not AssemblyInstalled then begin
    if PreviousLauncher <> 0 then DeleteOnClose(PreviousLauncher, 0);
    if LegacySymbols <> 0 then DeleteOnClose(LegacySymbols, 0);
  end;
  ReleaseLauncher;
  CloseInstalledLauncher;
  if LegacySymbols <> 0 then begin
    CloseExisting(LegacySymbols);
    LegacySymbols := 0;
  end;
end;

procedure DeinitializeSetup;
begin
  ReleaseUpgrade;
  if PackageDigests <> nil then PackageDigests.Free;
end;
