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

// This callback runs only after Setup's external-file hash check. Retain the
// exact handle through the last read, with deletion pending until it passes.
// Do not re-open a pathname to delete it after a failed verification.
procedure HoldLauncher;
var
  H: THandle;
  Info: TFileDetails;
  Name: String;
begin
  Name := ExpandConstant(CurrentFilename);
  if (not PayloadVerified) or (InstalledLauncher <> 0) or
     (CompareText(Name, ExpandConstant('{app}\Entryleaf.exe')) <> 0) then Exit;
  H := OpenExisting(Name, $80010000, 0, 0, 3, $00200000, 0);
  if H = THandle(-1) then begin
    Log('Cannot obtain exclusive access to the installed launcher');
    Exit;
  end;
  if not SafeFile(H, Info) or (Info.SizeHigh <> 0) or (Info.SizeLow <> {#FileSize(LauncherPath)}) then begin
    CloseExisting(H);
    Log('Unexpected installed launcher type or length');
    Exit;
  end;
  if not DeleteOnClose(H, 1) then begin
    CloseExisting(H);
    Log('Cannot safely hold the installed launcher');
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

procedure CompleteLauncher;
var
  Bytes: AnsiString;
  Digest: String;
begin
  if InstalledLauncher = 0 then Exit;
  try
    ReadHeldFile(InstalledLauncher, {#FileSize(LauncherPath)}, Bytes);
    Digest := GetSHA256OfString(Bytes);
    if CompareText(Digest, '{#InstalledLauncherHash}') <> 0 then begin
      Log('Final launcher digest mismatch. Withdrawing the installed launcher.');
      Exit;
    end;
    PackageDigests.Add(Digest);
    if not DeleteOnClose(InstalledLauncher, 0) then Exit;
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

#ifndef IsolatedInstallCheck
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
      PackageDigests.Add(GetSHA256OfFile(ExpandConstant('{uninstallexe}')));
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
#endif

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
  #ifndef IsolatedInstallCheck
  if (CurStep = ssDone) and Completed then RemoveIdenticalCopies;
  #endif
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
