; Builds the setup program from an already built release: ISCC /DAppVersion=<version> /DSource=<folder> /O<folder> setup.iss
; release.ps1 does this. Saved as UTF-8 with BOM because of the Chinese texts.
#ifndef AppVersion
  #error Pass /DAppVersion=<version>
#endif
#ifndef Source
  #error Pass /DSource=<folder with InputPilot.exe>
#endif
; In administrator mode (AdminMode.cs) an elevated copy runs from Program Files. This setup never touches it, except to have it removed.
; The program updates itself by replacing this whole folder (UpdateInstall.cs), so the folder is fixed and the uninstaller lives next to it.
#define Target "{localappdata}\Programs\InputPilot"
#define Admin "{commonpf64}\InputPilot\app\InputPilot.exe"
#define Data "{localappdata}\InputPilot"

[Setup]
; UpdateInstall.cs keeps the version of this entry in "Installed apps" current, so the id must not change.
AppId=InputPilot
AppName=InputPilot
AppVersion={#AppVersion}
AppPublisher=shuiandy
AppPublisherURL=https://github.com/shuiandy/InputPilot
VersionInfoVersion={#AppVersion}
OutputBaseFilename=InputPilot-Setup-{#AppVersion}
SetupArchitecture=x64
MinVersion=10.0.19041
PrivilegesRequired=lowest
CreateAppDir=no
UninstallFilesDir={#Target}.setup
UninstallDisplayName=InputPilot
UninstallDisplayIcon={#Target}\InputPilot.exe
SetupIconFile=..\src\InputPilot\Assets\inputpilot.ico
WizardStyle=modern dynamic
DisableProgramGroupPage=yes
DisableReadyPage=yes
UsePreviousTasks=no
; Stop() below closes the program, which has no window that Windows could close.
CloseApplications=no
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.Startup=Start with Windows
zh.Startup=开机时启动
en.DeleteData=Also delete the settings and logs of InputPilot?
zh.DeleteData=同时删除 InputPilot 的设置和日志吗？
en.AdminLeft=InputPilot runs in administrator mode. Allow the change when Windows asks, so that this part can be removed too.
zh.AdminLeft=InputPilot 开着管理员模式。请在 Windows 询问时允许更改，这样才能把这部分也删除。
en.StillRunning=InputPilot is still running. Right-click its tray icon and exit it, then run this setup again.
zh.StillRunning=InputPilot 还在运行。请右键点它的托盘图标并退出，然后重新运行安装程序。
en.InUse=Files of InputPilot are in use. Close the programs that use them and try again.%n%n%1
zh.InUse=InputPilot 的文件正在使用中。请关闭占用它们的程序，然后重试。%n%n%1

[Tasks]
; Later this belongs to the switch in the settings, so an update must not touch it.
Name: "startup"; Description: "{cm:Startup}"; Check: FirstInstall

[Files]
Source: "{#Source}\*"; DestDir: "{#Target}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
; A program keeps its working folder open, so it must not be the one that gets replaced.
Name: "{autoprograms}\InputPilot"; Filename: "{#Target}\InputPilot.exe"; WorkingDir: "{%USERPROFILE}"

[Registry]
; The same value as in Startup.cs.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "InputPilot"; ValueData: """{#Target}\InputPilot.exe"" --minimized"; Tasks: startup
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "InputPilot"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{#Target}\InputPilot.exe"; Description: "{cm:LaunchProgram,InputPilot}"; WorkingDir: "{%USERPROFILE}"; Flags: nowait postinstall

[UninstallDelete]
; Files that came with later updates are not in the uninstall log.
Type: filesandordirs; Name: "{#Target}"
Type: filesandordirs; Name: "{#Target}.new"
Type: filesandordirs; Name: "{#Target}.old"

[Code]
function OpenEvent(Access: DWORD; Inherit: BOOL; Name: String): THandle; external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL; external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL; external 'CloseHandle@kernel32.dll stdcall';

var
  First, Stopped, Moved, Installed: Boolean;

function Target: String;
begin
  Result := ExpandConstant('{#Target}');
end;

function FirstInstall: Boolean;
begin
  Result := First;
end;

function Running: Boolean;
begin
  Result := CheckForMutexes('InputPilot.Instance');
end;

{ Asks the program to exit. Versions before 0.7.1 do not listen, the user has to close those. }
function Stop: Boolean;
var
  Event: THandle;
  I: Integer;
begin
  Event := OpenEvent(2, False, 'InputPilot.Exit');
  if Event <> 0 then begin
    SetEvent(Event);
    CloseHandle(Event);
    for I := 1 to 100 do
      if Running then Sleep(100);
    Stopped := not Running;
  end;
  Result := not Running;
end;

{ Windows may hold on to the files for a moment after the program ended. }
function Move(Source, Dest: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to 50 do begin
    Result := RenameFile(Source, Dest);
    if Result then Break;
    Sleep(100);
  end;
end;

function InitializeSetup: Boolean;
begin
  First := not FileExists(Target + '\InputPilot.exe');
  Result := True;
end;

{ Sets the installed version aside, so nothing of it is left over and it can come back when the installation fails. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not Stop then
    Result := CustomMessage('StillRunning')
  else if DirExists(Target) then begin
    DelTree(Target + '.old', True, True, True);
    Moved := Move(Target, Target + '.old');
    if not Moved then Result := FmtMessage(CustomMessage('InUse'), [Target]);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    Installed := True;
    DelTree(Target + '.old', True, True, True);
  end;
end;

{ A virus scanner may still hold a new file, so this keeps trying for a while, like UpdateInstall.cs. }
procedure Restore;
var
  I: Integer;
begin
  for I := 1 to 150 do begin
    DelTree(Target, True, True, True);
    if not DirExists(Target) and RenameFile(Target + '.old', Target) then Break;
    Sleep(100);
  end;
end;

procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if Installed then Exit;
  if Moved then Restore;
  if Stopped then Exec(Target + '\InputPilot.exe', '--minimized', GetEnv('USERPROFILE'), SW_SHOWNORMAL, ewNoWait, Code);
end;

{ Administrator mode has files and a scheduled task that only an administrator can remove. }
function RemoveAdmin: Boolean;
var
  Code: Integer;
begin
  Result := not FileExists(ExpandConstant('{#Admin}'));
  while not Result do begin
    Result := ShellExec('runas', ExpandConstant('{#Admin}'), '--remove-admin', ExpandConstant('{sys}'), SW_SHOWNORMAL, ewWaitUntilTerminated, Code) and (Code = 0);
    if not Result and (SuppressibleMsgBox(CustomMessage('AdminLeft'), mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY) then Break;
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and not Stop do
    Result := SuppressibleMsgBox(FmtMessage(SetupMessage(msgUninstallAppRunningError), ['InputPilot']), mbError, MB_OKCANCEL, IDCANCEL) = IDOK;
  if Result then Result := RemoveAdmin;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and DirExists(ExpandConstant('{#Data}')) then
    if SuppressibleMsgBox(CustomMessage('DeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(ExpandConstant('{#Data}'), True, True, True);
end;
