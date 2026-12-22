; MusicApp for Windows - Inno Setup 6 script. Builds MusicApp-Setup-<version>.exe.
;
;   iscc /DAppVersion=0.3.0 /DPublishDir=<dotnet publish output> /DOutputDir=<folder> MusicApp.iss
;
; build.ps1 next to this file does the publish and passes these. What it guarantees:
;   * Per-user install, no admin rights: %LOCALAPPDATA%\Programs\MusicApp. That is NOT the data folder
;     (%LOCALAPPDATA%\MusicApp: music-app.db, deleted-songs.json, music\, settings), which this setup and
;     its uninstaller never delete anything from.
;   * A fixed AppId, so a newer setup upgrades in place.
;   * The old Java/Compose PC app (a jpackage MSI) is removed first. DANGER, and the reason for most of the
;     code section below: the old app installed INTO the data folder (jpackage, perUserInstall, default dir
;     %LOCALAPPDATA%\MusicApp), and its MSI deletes its whole install folder on uninstall
;     (util:RemoveFolderEx on INSTALLDIR, path read from HKCU\Software\CrazyMan28\MusicApp\<ver>\RM_RF*).
;     So before `msiexec /x` setup: copies the database to %LOCALAPPDATA%\MusicApp-backups, points the
;     RM_RF* value at an empty folder, and renames the data folder to %LOCALAPPDATA%\MusicApp.keep-<stamp>.
;     After the uninstall it moves the folder back (it wins over anything the uninstall left) and deletes
;     only the old program files (MusicApp.exe, app\, runtime\). If the data folder can't be renamed
;     (in use), the old app is NOT uninstalled and setup stops, asking to close MusicApp and retry. If
;     setup dies between the two renames, the new app moves MusicApp.keep-* back at its next start
;     (MusicApp.Presentation/KeptDataFolderRecovery.cs).

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\publish\MusicApp.Windows"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
#endif

#if VER < EncodeVer(6,3,0)
  #error Inno Setup 6.3 or newer is needed (ExecAndLogOutput)
#endif

#define AppName "MusicApp"
#define AppExe "MusicApp.exe"
#define AppPublisher "CrazyMan28"
#define AppUrl "https://github.com/CrazyMan28/music-app"

; The old PC app's MSI UpgradeCode (the removed desktopApp/build.gradle.kts, windows.upgradeUuid), in MSI's
; braced upper-case form. Every old version (0.1.x, 0.2.x) shares it.
#define OldAppUpgradeCode "{8F2B6B2E-6C1A-4E7A-9C3A-2A1E6F7D9B10}"

[Setup]
; Never change AppId: it is how setup recognises (and upgrades) an existing install.
AppId={{9FD2350B-846A-45CA-86A5-A540503A179D}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup

PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#AppName}
DisableDirPage=yes
UsePreviousAppDir=no
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes

ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809, the Windows App SDK's minimum.
MinVersion=10.0.17763

OutputDir={#OutputDir}
OutputBaseFilename=MusicApp-Setup-{#AppVersion}
SetupIconFile=..\..\src\MusicApp.Windows\Assets\MusicApp.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; Closes a running new MusicApp (Restart Manager) before replacing its files; doesn't reopen it afterwards
; (the [Run] entry offers to open it). The old app is stopped separately, by its path (StopOldApp).
CloseApplications=yes
RestartApplications=no
ChangesAssociations=no
ChangesEnvironment=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[InstallDelete]
; An upgrade replaces the whole program folder, so no stale DLLs from an older version are left behind.
; {app} is the program folder only - never the data folder.
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Comment: "Find, download and play music"
Name: "{userdesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "Open {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Only the program folder. Songs, playlists and settings in %LOCALAPPDATA%\MusicApp stay.
Type: filesandordirs; Name: "{app}"

[Code]
const
  MsiErrorSuccess = 0;
  MsiErrorUnknownProduct = 1605;
  MsiErrorSuccessRebootRequired = 3010;
  MsiErrorSuccessRebootInitiated = 1641;
  ErrorCancelled = 1223;
  OldAppRegistryKey = 'Software\CrazyMan28\MusicApp';

var
  OldProductCodes: array of String;
  OldProductNames: array of String;
  OldInstallDirs: array of String;
  OldPerMachine: array of Boolean;
  OldAppPage: TOutputMsgWizardPage;
  { One stamp per setup run, for the kept folder, the backup and the uninstall logs. }
  RunStamp: String;

function MsiEnumRelatedProducts(lpUpgradeCode: String; dwReserved: DWORD; iProductIndex: DWORD; lpProductBuf: String): UINT;
  external 'MsiEnumRelatedProductsW@msi.dll stdcall';

function MsiGetProductInfo(szProduct: String; szProperty: String; lpValueBuf: String; var pcchValueBuf: DWORD): UINT;
  external 'MsiGetProductInfoW@msi.dll stdcall';

function TrimAtNull(const Value: String): String;
var
  P: Integer;
begin
  P := Pos(#0, Value);
  if P > 0 then
    Result := Copy(Value, 1, P - 1)
  else
    Result := Value;
end;

function ProductInfo(const ProductCode, PropertyName: String): String;
var
  Buffer: String;
  Size: DWORD;
begin
  Size := 1024;
  Buffer := StringOfChar(#0, Size);
  if MsiGetProductInfo(ProductCode, PropertyName, Buffer, Size) = MsiErrorSuccess then
    Result := TrimAtNull(Buffer)
  else
    Result := '';
end;

function DataFolder: String;
begin
  Result := ExpandConstant('{localappdata}\MusicApp');
end;

{ Outside the data folder (and outside anything the old uninstaller deletes): backups and logs of this run. }
function SafetyFolder: String;
begin
  Result := ExpandConstant('{localappdata}\MusicApp-backups');
end;

function KeptFolder: String;
begin
  Result := DataFolder + '.keep-' + RunStamp;
end;

{ Lower case, no trailing backslash, for comparing folders. }
function NormalizeDir(const Dir: String): String;
begin
  Result := Lowercase(RemoveBackslashUnlessRoot(Trim(Dir)));
end;

{ True if Path is Folder or inside it. }
function IsSameOrInside(const Path, Folder: String): Boolean;
var
  P, F: String;
begin
  P := NormalizeDir(Path);
  F := NormalizeDir(Folder);
  Result := (F <> '') and ((P = F) or (Pos(AddBackslash(F), P) = 1));
end;

{ Every installed product of the old PC app (normally one). }
procedure FindOldApp;
var
  Index: DWORD;
  Code, Version: String;
  Count: Integer;
begin
  SetArrayLength(OldProductCodes, 0);
  SetArrayLength(OldProductNames, 0);
  SetArrayLength(OldInstallDirs, 0);
  SetArrayLength(OldPerMachine, 0);
  Index := 0;
  while True do
  begin
    Code := StringOfChar(#0, 39);
    if MsiEnumRelatedProducts('{#OldAppUpgradeCode}', 0, Index, Code) <> MsiErrorSuccess then
      Break;
    Code := TrimAtNull(Code);
    Count := GetArrayLength(OldProductCodes);
    SetArrayLength(OldProductCodes, Count + 1);
    SetArrayLength(OldProductNames, Count + 1);
    SetArrayLength(OldInstallDirs, Count + 1);
    SetArrayLength(OldPerMachine, Count + 1);
    OldProductCodes[Count] := Code;
    Version := ProductInfo(Code, 'VersionString');
    OldProductNames[Count] := Trim(ProductInfo(Code, 'ProductName') + ' ' + Version);
    if OldProductNames[Count] = '' then
      OldProductNames[Count] := 'MusicApp (old version)';
    { AssignmentType 1 = installed for all users (Program Files): removing it needs admin rights. }
    OldPerMachine[Count] := ProductInfo(Code, 'AssignmentType') = '1';
    { The old MSI sets ARPINSTALLLOCATION to its INSTALLDIR. Unknown (empty): assume the per-user default,
      which is the data folder - the dangerous case, so the careful path is taken. }
    OldInstallDirs[Count] := RemoveBackslashUnlessRoot(ProductInfo(Code, 'InstallLocation'));
    if OldInstallDirs[Count] = '' then
    begin
      Log(Format('Old MusicApp %s reports no InstallLocation; assuming %s', [Code, DataFolder]));
      OldInstallDirs[Count] := DataFolder;
    end;
    Log(Format('Old MusicApp found: %s "%s", installed in "%s" (all users: %d)', [Code,
      OldProductNames[Count], OldInstallDirs[Count], Ord(OldPerMachine[Count])]));
    Index := Index + 1;
  end;
end;

function AnyPerMachine: Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 0 to GetArrayLength(OldPerMachine) - 1 do
    if OldPerMachine[I] then
      Result := True;
end;

{ The old app installed into the data folder: its uninstaller would delete the library. }
function InstalledInDataFolder(Index: Integer): Boolean;
begin
  Result := NormalizeDir(OldInstallDirs[Index]) = NormalizeDir(DataFolder);
end;

{ Installed in a folder that CONTAINS the data folder (say %LOCALAPPDATA%): the uninstaller's recursive
  delete would take the data folder and any sibling we could move it to. Setup won't remove that one. }
function InstalledAboveDataFolder(Index: Integer): Boolean;
begin
  Result := IsSameOrInside(DataFolder, OldInstallDirs[Index]) and not InstalledInDataFolder(Index);
end;

{ True if any file exists anywhere under Dir. }
function HasFiles(const Dir: String): Boolean;
var
  Rec: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Dir) + '*', Rec) then
  try
    repeat
      if (Rec.Name <> '.') and (Rec.Name <> '..') then
      begin
        if (Rec.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then
          Result := True
        else if HasFiles(AddBackslash(Dir) + Rec.Name) then
          Result := True;
      end;
    until Result or not FindNext(Rec);
  finally
    FindClose(Rec);
  end;
end;

{ Renames a folder, retrying a few times (a virus scanner or the indexer may hold it for a moment). }
function RenameFolder(const FromDir, ToDir: String): Boolean;
var
  Attempt: Integer;
begin
  Result := False;
  for Attempt := 1 to 5 do
  begin
    if RenameFile(FromDir, ToDir) then
    begin
      Log(Format('Renamed "%s" to "%s"', [FromDir, ToDir]));
      Result := True;
      Exit;
    end;
    Log(Format('Could not rename "%s" to "%s" (attempt %d of 5; in use?)', [FromDir, ToDir, Attempt]));
    Sleep(1000);
  end;
end;

{ Copies the library database (and its write-ahead log) to %LOCALAPPDATA%\MusicApp-backups first. }
procedure BackUpLibrary;
var
  Target: String;
  I: Integer;
  Names: array of String;
begin
  if not FileExists(DataFolder + '\music-app.db') then
  begin
    Log('No library database to back up at ' + DataFolder + '\music-app.db');
    Exit;
  end;
  Target := SafetyFolder + '\before-old-app-removal-' + RunStamp;
  if not ForceDirectories(Target) then
  begin
    Log('Could not create ' + Target);
    Exit;
  end;
  SetArrayLength(Names, 5);
  Names[0] := 'music-app.db';
  Names[1] := 'music-app.db-wal';
  Names[2] := 'music-app.db-shm';
  Names[3] := 'deleted-songs.json';
  Names[4] := 'native-settings.json';
  for I := 0 to GetArrayLength(Names) - 1 do
    if FileExists(DataFolder + '\' + Names[I]) then
    begin
      if FileCopy(DataFolder + '\' + Names[I], Target + '\' + Names[I], False) then
        Log('Backed up ' + Names[I] + ' to ' + Target)
      else
        Log('Could not back up ' + Names[I] + ' to ' + Target);
    end;
end;

{ Stops the old app if it is running: only processes whose exe is inside its install folder, so a
  running new MusicApp (%LOCALAPPDATA%\Programs\MusicApp, same exe name) is left alone. }
procedure StopOldApp(Index: Integer);
var
  Dir, Script: String;
  ResultCode: Integer;
begin
  Dir := AddBackslash(OldInstallDirs[Index]);
  StringChangeEx(Dir, '''', '''''', True);
  Script :=
    '$dir = ''' + Dir + '''; ' +
    '$p = @(Get-Process -Name MusicApp -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase) }); ' +
    'if ($p.Count -eq 0) { ''No old MusicApp running from '' + $dir } ' +
    'else { $p | ForEach-Object { ''Stopping old MusicApp pid '' + $_.Id + '': '' + $_.Path }; $p | Stop-Process -Force; Start-Sleep -Milliseconds 800 }';
  if not ExecAndLogOutput(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' + Script + '"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode, nil) then
    Log('Could not run PowerShell to stop the old app: ' + SysErrorMessage(ResultCode))
  else
    Log(Format('Stopping the old app: PowerShell exit code %d', [ResultCode]));
end;

{ The old MSI reads the folder its uninstaller deletes recursively from HKCU\Software\CrazyMan28\MusicApp\
  <version>\RM_RF*. Point every such value at an empty folder of our own, so even if the data folder can't
  be moved (or something goes wrong later), the uninstall only removes the files it installed. }
procedure DisarmOldRecursiveDelete;
var
  Versions, Values: TArrayOfString;
  I, J: Integer;
  Key, Guard: String;
begin
  if not RegGetSubkeyNames(HKCU, OldAppRegistryKey, Versions) then
  begin
    Log('No ' + OldAppRegistryKey + ' in HKCU');
    Exit;
  end;
  Guard := ExpandConstant('{tmp}\old-app-remove-folder-guard');
  ForceDirectories(Guard);
  for I := 0 to GetArrayLength(Versions) - 1 do
  begin
    Key := OldAppRegistryKey + '\' + Versions[I];
    if RegGetValueNames(HKCU, Key, Values) then
      for J := 0 to GetArrayLength(Values) - 1 do
        if Pos('RM_RF', Uppercase(Values[J])) = 1 then
        begin
          if RegWriteStringValue(HKCU, Key, Values[J], Guard) then
            Log(Format('Disarmed the old uninstaller''s folder delete: HKCU\%s\%s -> %s', [Key, Values[J], Guard]))
          else
            Log(Format('Could not change HKCU\%s\%s', [Key, Values[J]]));
        end;
  end;
end;

function RemoveOldProduct(Index: Integer): Boolean;
var
  Params, MsiLog: String;
  ResultCode: Integer;
  Started: Boolean;
begin
  ForceDirectories(SafetyFolder);
  MsiLog := SafetyFolder + '\old-app-uninstall-' + RunStamp + '-' + IntToStr(Index) + '.log';
  Params := '/x ' + OldProductCodes[Index] + ' /qn /norestart REBOOT=ReallySuppress /l*v "' + MsiLog + '"';
  Log('Running msiexec ' + Params);
  if OldPerMachine[Index] then
    { Installed for all users: msiexec asks Windows for admin rights (a UAC prompt). }
    Started := ShellExec('runas', ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
  else
    Started := Exec(ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log(Format('Removing %s: started=%d, exit code %d, msiexec log %s', [OldProductCodes[Index], Ord(Started), ResultCode, MsiLog]));
  Result := Started and ((ResultCode = MsiErrorSuccess) or (ResultCode = MsiErrorUnknownProduct)
    or (ResultCode = MsiErrorSuccessRebootRequired) or (ResultCode = MsiErrorSuccessRebootInitiated));
  if Started and (ResultCode = ErrorCancelled) then
    Result := False;
end;

{ Puts the kept data folder back. If the uninstall left a MusicApp folder behind: empty, it goes; with any
  file in it, it is renamed MusicApp.leftover-<stamp> (nothing is deleted) and the kept folder wins. }
function RestoreDataFolder: Boolean;
var
  Leftover: String;
begin
  Result := False;
  if not DirExists(KeptFolder) then
  begin
    Log('No kept folder to restore at ' + KeptFolder);
    Result := True;
    Exit;
  end;
  if DirExists(DataFolder) then
  begin
    if not HasFiles(DataFolder) then
    begin
      Log(DataFolder + ' was left by the uninstall with no files in it: removing it');
      DelTree(DataFolder, True, False, True);
    end;
    if DirExists(DataFolder) then
    begin
      Leftover := DataFolder + '.leftover-' + RunStamp;
      Log(DataFolder + ' has files the uninstall left behind: moving them to ' + Leftover);
      if not RenameFolder(DataFolder, Leftover) then
      begin
        Log('Could not move the leftover folder aside; the library stays in ' + KeptFolder + ' and MusicApp moves it back when it starts');
        Exit;
      end;
    end;
  end;
  Result := RenameFolder(KeptFolder, DataFolder);
  if not Result then
    Log('Could not move ' + KeptFolder + ' back; MusicApp moves it back when it starts');
end;

procedure DeleteIfExists(const FileName: String);
begin
  if FileExists(FileName) then
  begin
    if DeleteFile(FileName) then
      Log('Deleted old program file ' + FileName)
    else
      Log('Could not delete old program file ' + FileName);
  end;
end;

{ The old app's program files, which the uninstall couldn't remove because the folder was moved away.
  Only jpackage's layout, and each folder only if it really is jpackage's: never user data. }
procedure RemoveOldProgramFiles(const Dir: String);
begin
  DeleteIfExists(Dir + '\MusicApp.exe');
  DeleteIfExists(Dir + '\MusicApp.ico');
  DeleteIfExists(Dir + '\.jpackage.xml');
  if FileExists(Dir + '\app\MusicApp.cfg') or FileExists(Dir + '\app\.jpackage.xml') then
  begin
    if DelTree(Dir + '\app', True, True, True) then
      Log('Deleted the old app''s ' + Dir + '\app')
    else
      Log('Could not fully delete ' + Dir + '\app');
  end
  else if DirExists(Dir + '\app') then
    Log(Dir + '\app is not the old app''s (no MusicApp.cfg): left alone');
  if FileExists(Dir + '\runtime\release') or FileExists(Dir + '\runtime\bin\java.dll') then
  begin
    if DelTree(Dir + '\runtime', True, True, True) then
      Log('Deleted the old app''s Java runtime ' + Dir + '\runtime')
    else
      Log('Could not fully delete ' + Dir + '\runtime');
  end
  else if DirExists(Dir + '\runtime') then
    Log(Dir + '\runtime is not a Java runtime: left alone');
end;

function InitializeSetup: Boolean;
begin
  RunStamp := GetDateTimeString('yyyymmdd-hhnnss', '-', '-');
  Log('Data folder: ' + DataFolder + '; safety copies and logs: ' + SafetyFolder);
  FindOldApp;
  Result := True;
end;

procedure InitializeWizard;
var
  Message: String;
begin
  if GetArrayLength(OldProductCodes) = 0 then
    Exit;
  Message :=
    'Setup found the previous version of MusicApp (' + OldProductNames[0] + ') on this PC. ' +
    'It will be removed before the new MusicApp is installed.' + #13#10#13#10 +
    'Your songs, playlists and settings are kept: they stay in ' + DataFolder + ' and the new MusicApp ' +
    'opens them. Setup moves that folder out of the way while the old version is removed, then puts it ' +
    'back, and saves a copy of your library to ' + SafetyFolder + ' first.' + #13#10#13#10 +
    'If the old MusicApp is open, it will be closed.';
  if AnyPerMachine then
    Message := Message + #13#10#13#10 +
      'The old version was installed for all users, so Windows will ask for permission to remove it.';
  OldAppPage := CreateOutputMsgPage(wpWelcome, 'Replacing the old MusicApp', 'Your music stays where it is.', Message);
end;

{ Runs after the user clicks Install, before any file is copied. A non-empty result stops setup with that
  message, before anything was changed. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
  Failed, Moved, Removed, AnyInDataFolder: Boolean;
begin
  Result := '';
  if GetArrayLength(OldProductCodes) = 0 then
  begin
    Log('No old MusicApp installed');
    Exit;
  end;

  for I := 0 to GetArrayLength(OldProductCodes) - 1 do
    if InstalledAboveDataFolder(I) then
    begin
      Log('Refusing to remove ' + OldProductCodes[I] + ': it is installed in ' + OldInstallDirs[I] +
        ', which contains the data folder, and its uninstaller deletes that whole folder');
      Result :=
        'The old MusicApp is installed in ' + OldInstallDirs[I] + ', which also holds your songs (' + DataFolder +
        '). Removing it there could delete them, so setup stopped without changing anything.' + #13#10#13#10 +
        'Copy ' + DataFolder + ' somewhere safe, then run setup again, or ask for help at {#AppUrl}/issues.';
      Exit;
    end;

  WizardForm.PreparingLabel.Caption := 'Removing the old MusicApp. Your songs and playlists are kept...';
  for I := 0 to GetArrayLength(OldProductCodes) - 1 do
    StopOldApp(I);
  BackUpLibrary;
  DisarmOldRecursiveDelete;

  AnyInDataFolder := False;
  for I := 0 to GetArrayLength(OldProductCodes) - 1 do
    if InstalledInDataFolder(I) then
      AnyInDataFolder := True;

  Moved := False;
  if AnyInDataFolder and DirExists(DataFolder) then
  begin
    Log('The old app is installed in the data folder: moving ' + DataFolder + ' to ' + KeptFolder + ' while it is removed');
    if not RenameFolder(DataFolder, KeptFolder) then
    begin
      Log('The data folder is in use; the old app was NOT removed');
      Result :=
        'Setup could not set your music folder (' + DataFolder + ') aside, so it did not remove the old MusicApp: ' +
        'something is still using it.' + #13#10#13#10 +
        'Close MusicApp (check the system tray too) and any window showing that folder, then run setup again. ' +
        'Nothing was changed.';
      Exit;
    end;
    Moved := True;
  end;

  Failed := False;
  for I := 0 to GetArrayLength(OldProductCodes) - 1 do
  begin
    Removed := RemoveOldProduct(I);
    if not Removed then
      Failed := True;
  end;

  if Moved then
  begin
    if RestoreDataFolder then
    begin
      if not Failed then
        RemoveOldProgramFiles(DataFolder)
      else
        Log('The old app is still installed: its program files in ' + DataFolder + ' are left as they are');
    end
    else
      SuppressibleMsgBox(
        'Your songs and playlists are safe in ' + KeptFolder + '. Setup could not move them back to ' + DataFolder +
        ' yet; MusicApp does that by itself the next time it starts.', mbInformation, MB_OK, IDOK);
  end;

  if Failed then
    SuppressibleMsgBox(
      'The old MusicApp could not be removed automatically. The new MusicApp will be installed anyway and uses ' +
      'the same songs and playlists.' + #13#10#13#10 +
      'Please don''t remove the old one yourself in Settings > Apps: run this setup again instead, so your ' +
      'music folder is set aside first. Details are in ' + SafetyFolder + '.',
      mbInformation, MB_OK, IDOK);
end;
