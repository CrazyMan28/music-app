; MusicApp for Windows - Inno Setup 6 script. Builds MusicApp-Setup-<version>.exe.
;
;   iscc /DAppVersion=0.3.0 /DPublishDir=<dotnet publish output> /DOutputDir=<folder> MusicApp.iss
;
; build.ps1 next to this file does the publish and passes these. What it guarantees:
;   * Per-user install, no admin rights: %LOCALAPPDATA%\Programs\MusicApp. That is NOT the data folder
;     (%LOCALAPPDATA%\MusicApp: music-app.db, music\, settings), which setup and uninstall never touch.
;   * A fixed AppId, so a newer setup upgrades in place.
;   * The old Java/Compose PC app (a jpackage MSI) is removed first, after copying the library database
;     to the data folder's backups\ folder. The library itself carries over: same data folder.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\..\artifacts\publish\MusicApp.Windows"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts\installer"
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
; Closes a running MusicApp (Restart Manager) before replacing its files, and reopens it afterwards.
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

var
  OldProductCodes: array of String;
  OldProductNames: array of String;
  OldPerMachine: array of Boolean;
  OldAppPage: TOutputMsgWizardPage;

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
  Size := 512;
  Buffer := StringOfChar(#0, Size);
  if MsiGetProductInfo(ProductCode, PropertyName, Buffer, Size) = MsiErrorSuccess then
    Result := TrimAtNull(Buffer)
  else
    Result := '';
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
    SetArrayLength(OldPerMachine, Count + 1);
    OldProductCodes[Count] := Code;
    Version := ProductInfo(Code, 'VersionString');
    OldProductNames[Count] := Trim(ProductInfo(Code, 'ProductName') + ' ' + Version);
    if OldProductNames[Count] = '' then
      OldProductNames[Count] := 'MusicApp (old version)';
    { AssignmentType 1 = installed for all users (Program Files): removing it needs admin rights. }
    OldPerMachine[Count] := ProductInfo(Code, 'AssignmentType') = '1';
    Log(Format('Old MusicApp found: %s %s (all users: %d)', [Code, OldProductNames[Count], Ord(OldPerMachine[Count])]));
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

function DataFolder: String;
begin
  Result := ExpandConstant('{localappdata}\MusicApp');
end;

{ Copies the library database (and its write-ahead log) to backups\ before the old app goes. }
procedure BackUpLibrary;
var
  Db, Backups, Stamp, Target: String;
begin
  Db := DataFolder + '\music-app.db';
  if not FileExists(Db) then
  begin
    Log('No library database to back up at ' + Db);
    Exit;
  end;
  Backups := DataFolder + '\backups';
  ForceDirectories(Backups);
  Stamp := GetDateTimeString('yyyymmdd-hhnnss', '-', '-');
  Target := Backups + '\before-old-app-removal-' + Stamp + '.db';
  if FileCopy(Db, Target, False) then
    Log('Library backed up to ' + Target)
  else
    Log('Could not back up the library to ' + Target);
  if FileExists(Db + '-wal') then
    FileCopy(Db + '-wal', Target + '-wal', False);
  if FileExists(Db + '-shm') then
    FileCopy(Db + '-shm', Target + '-shm', False);
end;

{ Closes the old app if it is still running, so the uninstaller can remove its files. }
procedure CloseOldApp;
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/IM MusicApp.exe /F', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log(Format('taskkill MusicApp.exe: %d', [ResultCode]));
  Sleep(500);
end;

function RemoveOldProduct(Index: Integer): Boolean;
var
  Params: String;
  ResultCode: Integer;
  Started: Boolean;
begin
  Params := '/x ' + OldProductCodes[Index] + ' /qn /norestart REBOOT=ReallySuppress';
  if OldPerMachine[Index] then
    { Installed for all users: msiexec asks Windows for admin rights (a UAC prompt). }
    Started := ShellExec('runas', ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
  else
    Started := Exec(ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Log(Format('Removing %s: started=%d, exit code %d', [OldProductCodes[Index], Ord(Started), ResultCode]));
  Result := Started and ((ResultCode = MsiErrorSuccess) or (ResultCode = MsiErrorUnknownProduct)
    or (ResultCode = MsiErrorSuccessRebootRequired) or (ResultCode = MsiErrorSuccessRebootInitiated));
  if Started and (ResultCode = ErrorCancelled) then
    Result := False;
end;

procedure InitializeWizard;
var
  Message: String;
begin
  FindOldApp;
  if GetArrayLength(OldProductCodes) = 0 then
    Exit;
  Message :=
    'Setup found the previous version of MusicApp (' + OldProductNames[0] + ') on this PC. ' +
    'It will be removed before the new MusicApp is installed.' + #13#10#13#10 +
    'Your songs, playlists and settings are kept: they live in ' + DataFolder + ', which setup does not touch, ' +
    'and the new MusicApp opens them. A copy of your library is saved to the backups folder there first.' + #13#10#13#10 +
    'If the old MusicApp is open, it will be closed.';
  if AnyPerMachine then
    Message := Message + #13#10#13#10 +
      'The old version was installed for all users, so Windows will ask for permission to remove it. ' +
      'If you say no, setup still installs the new MusicApp; you can remove the old one later in ' +
      'Settings > Apps > Installed apps.';
  OldAppPage := CreateOutputMsgPage(wpWelcome, 'Replacing the old MusicApp', 'Your music stays where it is.', Message);
end;

{ Runs after the user clicks Install, before any file is copied. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
  Failed: Boolean;
begin
  Result := '';
  if GetArrayLength(OldProductCodes) = 0 then
    Exit;
  WizardForm.PreparingLabel.Caption := 'Removing the old MusicApp. Your songs and playlists are kept...';
  CloseOldApp;
  BackUpLibrary;
  Failed := False;
  for I := 0 to GetArrayLength(OldProductCodes) - 1 do
    if not RemoveOldProduct(I) then
      Failed := True;
  if Failed then
    SuppressibleMsgBox(
      'The old MusicApp could not be removed automatically. The new MusicApp will be installed anyway and uses ' +
      'the same songs and playlists.' + #13#10#13#10 +
      'You can remove the old one later in Settings > Apps > Installed apps (it may be listed as "MusicApp").',
      mbInformation, MB_OK, IDOK);
end;
