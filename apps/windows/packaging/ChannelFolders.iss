{ Check the other installation before either setup writes its payload. }
function InstallPathAttributes(Name: String): LongInt;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function OpenFolder(Name: String; Access, Sharing: Cardinal; Security: THandle;
  Creation, Flags: Cardinal; Template: THandle): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function FinalFolder(Handle: THandle; Buffer: String; Size, Flags: Cardinal): Cardinal;
  external 'GetFinalPathNameByHandleW@kernel32.dll stdcall';
function OpenUser(Access: Cardinal; var Root: THandle): LongInt;
  external 'RegOpenCurrentUser@advapi32.dll stdcall';
function OpenKey(Root: THandle; Name: String; Options, Access: Cardinal; var Key: THandle): LongInt;
  external 'RegOpenKeyExW@advapi32.dll stdcall';
function CloseKey(Key: THandle): LongInt;
  external 'RegCloseKey@advapi32.dll stdcall';

function RegistrationMissing: Boolean;
var
  Root, Key: THandle;
  Status: LongInt;
begin
  { A failed value read can also mean access denied or a damaged registration. }
  Result := False;
  if OpenUser(1, Root) <> 0 then Exit;
  try
    Status := OpenKey(Root, OtherUninstallKey, 0, 1, Key);
    if Status = 0 then CloseKey(Key);
    Result := (Status = 2) or (Status = 3);
  finally
    CloseKey(Root);
  end;
end;

function InstallFolder(const Dir: String; var Folder: String): Boolean;
var
  Current, Parent, Target, Buffer: String;
  Attributes, ErrorCode: LongInt;
  Size: Cardinal;
  Handle: THandle;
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
        { The NT path of the deepest existing directory resolves both SUBST and 8.3 aliases.
          Open for attributes only, with BACKUP_SEMANTICS and OPEN_REPARSE_POINT. }
        Handle := OpenFolder(PathConvertNormalToSuper(Current), $80, 7, 0, 3, $2200000, 0);
        if Handle = THandle(-1) then Exit;
        try
          SetLength(Buffer, 32768);
          Size := FinalFolder(Handle, Buffer, Length(Buffer), 2);
          if (Size = 0) or (Size >= Length(Buffer)) then Exit;
          Folder := AddBackslash(Copy(Buffer, 1, Size)) +
            Copy(Target, Length(AddBackslash(Current)) + 1, Length(Target));
        finally
          CloseHandle(Handle);
        end;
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
  if not RegQueryStringValue(HKCU, OtherUninstallKey, 'InstallLocation', Registered) then
    Result := RegistrationMissing
  else if InstallFolder(Registered, Other) then
    Result := not Overlaps(Target, Other);
end;
