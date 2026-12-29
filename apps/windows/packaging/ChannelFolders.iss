{ Check the other installation before either setup writes its payload. }
function InstallPathAttributes(Name: String): LongInt;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function LongInstallPath(Name, Buffer: String; Size: Cardinal): Cardinal;
  external 'GetLongPathNameW@kernel32.dll stdcall';

function InstallFolder(const Dir: String; var Folder: String): Boolean;
var
  Current, Parent, Target, Buffer: String;
  Attributes, ErrorCode: LongInt;
  Size: Cardinal;
begin
  Result := False;
  Folder := '';
  Current := PathConvertSuperToNormal(PathNormalizeSlashes(Dir));
  if (ExtractFileDrive(Current) = '') or
    (Copy(Current, Length(ExtractFileDrive(Current)) + 1, 1) <> '\') then Exit;
  Current := RemoveBackslashUnlessRoot(ExpandFileName(Current));
  Target := AddBackslash(Current);
  while Current <> '' do
  begin
    Attributes := InstallPathAttributes(PathConvertNormalToSuper(Current));
    if Attributes = -1 then
    begin
      ErrorCode := DLLGetLastError;
      if (ErrorCode <> 2) and (ErrorCode <> 3) then Exit;
    end
    else
    begin
      { Only ordinary directories. A junction at any level could redirect setup. }
      if (Attributes and $410) <> $10 then Exit;
      if Folder = '' then
      begin
        { Expand 8.3 aliases on the deepest existing parent, even for a new child. }
        SetLength(Buffer, 32768);
        Size := LongInstallPath(PathConvertNormalToSuper(Current), Buffer, Length(Buffer));
        if (Size = 0) or (Size >= Length(Buffer)) then Exit;
        Folder := PathConvertSuperToNormal(Copy(Buffer, 1, Size)) +
          Copy(Target, Length(Current) + 1, Length(Target));
      end;
    end;
    Parent := ExtractFileDir(Current);
    if PathSame(Parent, Current) then Break;
    Current := Parent;
  end;
  Result := Folder <> '';
end;

function Overlaps(const First, Second: String): Boolean;
begin
  { Both inputs end in a separator, so similarly named siblings remain independent. }
  Result := PathStartsWith(First, Second, True) or PathStartsWith(Second, First, True);
end;

function SeparateInstallFolders(const Dir: String): Boolean;
var
  Target, Other, Registered: String;
begin
  Result := False;
  if not InstallFolder(Dir, Target) then Exit;
  if not InstallFolder(ExpandConstant('{localappdata}\Programs\{#OtherModelId}'), Other) then Exit;
  if Overlaps(Target, Other) then Exit;
  { A partial uninstall may leave a registration but no executable. }
  if RegKeyExists(HKCU, OtherUninstallKey) then
  begin
    if not RegQueryStringValue(HKCU, OtherUninstallKey, 'InstallLocation', Registered) then Exit;
    if not InstallFolder(Registered, Other) then Exit;
    if Overlaps(Target, Other) then Exit;
  end;
  Result := True;
end;
