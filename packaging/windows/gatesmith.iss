; Gatesmith's Windows setup, built by package.ps1, which passes AppVersion, NumericVersion, Source (the app as
; installed: Gatesmith.exe, its libraries, cli\gatesmith.exe, LICENSE.txt), Root (the repository) and OutputDir.
; Installs for the current user only, without administrator rights. The sessions, backups and preferences in
; %LOCALAPPDATA%\Gatesmith are the user's: uninstalling keeps them.

#if Ver < EncodeVer(6, 7, 0)
    #error Inno Setup 6.7 or newer is needed (PathSame).
#endif

[Setup]
; Never change it: Setup tells an update from a second install by it.
AppId={{4576C031-A443-4C8C-8BD7-640CDD1AAA99}
AppName=Gatesmith
AppVersion={#AppVersion}
AppVerName=Gatesmith {#AppVersion}
AppPublisher=Gatesmith contributors
AppPublisherURL=https://github.com/mishamyte/Gatesmith
AppSupportURL=https://github.com/mishamyte/Gatesmith/issues
AppUpdatesURL=https://github.com/mishamyte/Gatesmith/releases
AppCopyright=Copyright (C) 2026 Gatesmith contributors. GPL-3.0-or-later.
VersionInfoVersion={#NumericVersion}
VersionInfoProductTextVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\Gatesmith
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=gatesmith-win-x64-setup
SetupIconFile={#Root}\src\Gatesmith.App\Assets\gatesmith.ico
UninstallDisplayIcon={app}\Gatesmith.exe
UninstallDisplayName=Gatesmith
WizardStyle=modern
SolidCompression=yes
; Closes a running Gatesmith before replacing it.
CloseApplications=yes
RestartApplications=no
; The PATH task changes the user's environment.
ChangesEnvironment=yes
; Logs in the temporary folder keep what a silent run cannot show: why PATH was not changed. The uninstaller writes
; one by itself only when run from Windows' list of apps; run directly, it needs /LOG.
SetupLogging=yes
UninstallLogging=yes
ShowLanguageDialog=auto

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"

[CustomMessages]
english.CommandLine=Command line:
english.AddToPath=Add the command-line tool (gatesmith) to PATH
ukrainian.CommandLine=Командний рядок:
ukrainian.AddToPath=Додати інструмент командного рядка (gatesmith) до PATH
russian.CommandLine=Командная строка:
russian.AddToPath=Добавить инструмент командной строки (gatesmith) в PATH

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "addtopath"; Description: "{cm:AddToPath}"; GroupDescription: "{cm:CommandLine}"; Flags: unchecked

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\Gatesmith"; Filename: "{app}\Gatesmith.exe"
Name: "{autodesktop}\Gatesmith"; Filename: "{app}\Gatesmith.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Gatesmith.exe"; Description: "{cm:LaunchProgram,Gatesmith}"; Flags: nowait postinstall skipifsilent

[Code]
const
    EnvironmentKey = 'Environment';
    { Setup's exit code when it could not change PATH: Inno's own run from 0 to 8. }
    PathNotChanged = 20;

var
    PathFailed: Boolean;

{ The same folder, ignoring case, spaces around the PATH entry and a trailing backslash. }
function SameFolder(const Entry, Folder: String): Boolean;
begin
    Result := PathSame(RemoveBackslashUnlessRoot(Trim(Entry)), RemoveBackslashUnlessRoot(Folder));
end;

{ PATH with the folder on it or off it. Changes nothing else: the other entries, empty ones and a trailing ; stay as
  they were (the folder goes before that ;), and a PATH already as asked comes back the same. }
function ChangedPath(const Path, Folder: String; const OnPath: Boolean): String;
var
    Entries, Kept: TArrayOfString;
    I, Count: Integer;
begin
    Entries := StringSplit(Path, [';'], stAll);
    SetArrayLength(Kept, GetArrayLength(Entries));
    Count := 0;
    for I := 0 to GetArrayLength(Entries) - 1 do
        if not SameFolder(Entries[I], Folder) then
        begin
            Kept[Count] := Entries[I];
            Count := Count + 1;
        end;
    SetArrayLength(Kept, Count);
    if not OnPath then
        Result := StringJoin(';', Kept)
    else if Count < GetArrayLength(Entries) then
        Result := Path
    else if Path = '' then
        Result := Folder
    else if Copy(Path, Length(Path), 1) = ';' then
        Result := Path + Folder + ';'
    else
        Result := Path + ';' + Folder;
end;

{ Tells the user (and the log) and makes Setup exit with PathNotChanged; the uninstaller still exits with 0. }
procedure Fail(const Text: String);
begin
    PathFailed := True;
    SuppressibleMsgBox(Text, mbError, MB_OK, IDOK);
end;

{ Puts the CLI's folder on the user's PATH, or takes it off. Touches PATH only when that changes it, and writes it
  as REG_EXPAND_SZ (deletes the value when nothing is left); says so when it cannot read or write it, and then leaves
  it as it was. }
procedure SetCliOnPath(const OnPath: Boolean);
var
    Path, Changed, Folder: String;
    Written: Boolean;
begin
    Folder := ExpandConstant('{app}\cli');
    if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
    begin
        if RegValueExists(HKCU, EnvironmentKey, 'Path') then
        begin
            Fail('Could not read the user''s PATH, so it was left as it was. Add or remove ' + Folder + ' by hand.');
            Exit;
        end;
        Path := '';
    end;
    Changed := ChangedPath(Path, Folder, OnPath);
    if Changed = Path then
        Exit;
    if Changed = '' then
        Written := RegDeleteValue(HKCU, EnvironmentKey, 'Path')
    else
        Written := RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Changed);
    if not Written then
        if OnPath then
            Fail('Could not add ' + Folder + ' to the user''s PATH. Add it by hand.')
        else
            Fail('Could not remove ' + Folder + ' from the user''s PATH. Remove it by hand.');
end;

function GetCustomSetupExitCode: Integer;
begin
    if PathFailed then
        Result := PathNotChanged
    else
        Result := 0;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
    if CurStep = ssPostInstall then
        SetCliOnPath(WizardIsTaskSelected('addtopath'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
    if CurUninstallStep = usUninstall then
        SetCliOnPath(False);
end;
