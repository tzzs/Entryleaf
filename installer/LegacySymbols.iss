// Only retire an external portable PDB that matches the assembly being replaced.
// Keep one exclusive handle from inspection through retirement.
type
  TFileDetails = record
    Attributes, CreatedLow, CreatedHigh, AccessLow, AccessHigh: LongWord;
    WrittenLow, WrittenHigh, Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow: LongWord;
  end;

function OpenExisting(Name: String; Access, Share: LongWord; Security: THandle;
  Disposition, Flags: LongWord; Template: THandle): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function ReadFileDetails(FileHandle: THandle; var Info: TFileDetails): Boolean;
  external 'GetFileInformationByHandle@kernel32.dll stdcall';
function SetDisposition(FileHandle: THandle; Kind: Integer; var Remove: Byte; Size: LongWord): Boolean;
  external 'SetFileInformationByHandle@kernel32.dll stdcall';
function CloseExisting(FileHandle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

var
  LegacySymbols: THandle;

function SafeFile(H: THandle; var Info: TFileDetails): Boolean;
begin
  // One link, writable, online, neither a directory nor a reparse point.
  Result := ReadFileDetails(H, Info) and (Info.Links = 1) and ((Info.Attributes and $1411) = 0);
end;

function DeleteOnClose(H: THandle; Remove: Byte): Boolean;
begin
  Result := SetDisposition(H, 4, Remove, 1); // FileDispositionInfo
end;

procedure ReadHeldFile(H: THandle; Size: LongWord; var Bytes: AnsiString);
var
  Data: THandleStream;
begin
  Data := THandleStream.Create(H);
  try
    SetLength(Bytes, Size);
    Data.ReadBuffer(Bytes, Size);
  finally
    Data.Free;
  end;
end;

function MatchesBytes(const Data: AnsiString; Offset: Integer; const Marker: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  if (Offset < 1) or (Offset + Length(Marker) - 1 > Length(Data)) then Exit;
  for I := 1 to Length(Marker) do
    if Ord(Data[Offset + I - 1]) <> Ord(Marker[I]) then Exit;
  Result := True;
end;

function IsLegacyPair(const Image: AnsiString; var Symbols: AnsiString): Boolean;
var
  I, J, Start, Id: Integer;
  Digest: String;
begin
  Result := False;
  // Only recognize the .NET portable PDB layout shipped by older Entryleaf builds.
  if not MatchesBytes(Symbols, 1, 'BSJB') or not MatchesBytes(Symbols, 17, 'PDB v1.0') or
     not MatchesBytes(Symbols, 41, '#Pdb') or not MatchesBytes(Symbols, 34, #0#0#0) then Exit;
  Id := 1 + Ord(Symbols[33]);
  if (Id < 49) or (Id + 19 > Length(Symbols)) then Exit;
  // The CodeView entry and the PDB checksum are in the tail of the managed image.
  Start := Length(Image) - 131072;
  if Start < 1 then Start := 1;
  for I := Length(Image) - 24 downto Start do begin
    if Ord(Image[I]) <> 82 then Continue;
    if not MatchesBytes(Image, I, 'RSDS') then Continue;
    for J := 0 to 15 do
      if Image[I + 4 + J] <> Symbols[Id + J] then Exit;
    Break;
  end;
  if not MatchesBytes(Image, I, 'RSDS') then Exit;
  J := I + 24;
  while (J < Length(Image) - 39) and (Ord(Image[J]) <> 0) do J := J + 1;
  if (J + 39 > Length(Image)) or not MatchesBytes(Image, J - 13, 'Entryleaf.pdb'#0'SHA256'#0) then Exit;
  // Portable PDB checksums are computed with the 20-byte #Pdb ID set to zero.
  for I := 0 to 19 do Symbols[Id + I] := #0;
  Digest := '';
  for I := 0 to 31 do Digest := Digest + Format('%.2x', [Ord(Image[J + 8 + I])]);
  Result := CompareText(GetSHA256OfString(Symbols), Digest) = 0;
end;

procedure FindLegacySymbols;
var
  Image: TFileStream;
  Info: TFileDetails;
  Code, Pdb: AnsiString;
  H: THandle;
begin
  if not FileExists(ExpandConstant('{app}\Entryleaf.pdb')) then Exit;
  // OPEN_EXISTING with read/delete access, no sharing and no final reparse traversal.
  H := OpenExisting(ExpandConstant('{app}\Entryleaf.pdb'), $80010000, 0, 0, 3, $00200000, 0);
  if H = THandle(-1) then Exit;
  try
    if not SafeFile(H, Info) or (Info.SizeHigh <> 0) or
       (Info.SizeLow < 150) or (Info.SizeLow > 4194304) then Exit;
    ReadHeldFile(H, Info.SizeLow, Pdb);
    Image := TFileStream.Create(ExpandConstant('{app}\Entryleaf.dll'), fmOpenRead or fmShareDenyWrite);
    try
      if (Image.Size < 1024) or (Image.Size > 4194304) then Exit;
      SetLength(Code, Image.Size);
      Image.ReadBuffer(Code, Image.Size);
    finally
      Image.Free;
    end;
    if IsLegacyPair(Code, Pdb) then begin
      LegacySymbols := H;
      Log('Verified legacy Entryleaf symbols');
    end;
  finally
    if LegacySymbols = 0 then CloseExisting(H);
  end;
end;
