; Gatesmith's Windows setup, built by package.ps1, which passes AppVersion, NumericVersion, Source (the app as
; installed: Gatesmith.exe, its libraries, cli\gatesmith.exe, LICENSE.txt), Root (the repository) and OutputDir.
; Installs for the current user only, without administrator rights. The sessions, backups and preferences in
; %LOCALAPPDATA%\Gatesmith are the user's: uninstalling keeps them.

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

{ The same folder, ignoring case and a trailing backslash. }
function SameFolder(const A, B: String): Boolean;
begin
    Result := CompareText(RemoveBackslashUnlessRoot(Trim(A)), RemoveBackslashUnlessRoot(B)) = 0;
end;

{ PATH with the folder on it or off it. Changes nothing else: the other entries, empty ones and a trailing ; stay as
  they were, and a PATH that already is as asked comes back the same. }
function ChangedPath(const Path, Folder: String; const OnPath: Boolean): String;
var
    Entries, Kept: TArrayOfString;
    I, Count: Integer;
    Found: Boolean;
begin
    Result := Path;
    Entries := StringSplit(Path, [';'], stAll);
    Found := False;
    for I := 0 to GetArrayLength(Entries) - 1 do
        if SameFolder(Entries[I], Folder) then
            Found := True;
    if Found = OnPath then
        Exit;
    if OnPath then
    begin
        if (Path <> '') and (Copy(Path, Length(Path), 1) <> ';') then
            Result := Path + ';' + Folder
        else
            Result := Path + Folder;
        Exit;
    end;
    SetArrayLength(Kept, GetArrayLength(Entries));
    Count := 0;
    for I := 0 to GetArrayLength(Entries) - 1 do
        if not SameFolder(Entries[I], Folder) then
        begin
            Kept[Count] := Entries[I];
            Count := Count + 1;
        end;
    SetArrayLength(Kept, Count);
    Result := StringJoin(';', Kept);
end;

procedure Fail(const Text: String);
begin
    Log(Text);
    SuppressibleMsgBox(Text, mbError, MB_OK, IDOK);
end;

{ Puts the CLI's folder on the user's PATH, or takes it off. Touches PATH only when that changes it; says so when it
  cannot read or write it, and then leaves it as it was. }
procedure SetCliOnPath(const OnPath: Boolean);
var
    Path, Changed, Folder: String;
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
    begin
        if not RegDeleteValue(HKCU, EnvironmentKey, 'Path') then
            Fail('Could not remove ' + Folder + ' from the user''s PATH. Remove it by hand.');
    end
    else if not RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Changed) then
        if OnPath then
            Fail('Could not add ' + Folder + ' to the user''s PATH. Add it by hand.')
        else
            Fail('Could not remove ' + Folder + ' from the user''s PATH. Remove it by hand.');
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
