; Gatesmith's Windows setup, built by package.ps1, which passes AppVersion, NumericVersion, Source (the app as
; installed: Gatesmith.exe, its libraries, cli\gatesmith.exe, LICENSE.txt), Root (the repository) and OutputDir.
; Installs for the current user only, without administrator rights. The sessions, backups and preferences in
; %LOCALAPPDATA%\Gatesmith are the user's: uninstalling keeps them.

[Setup]
; Never changes: Windows tells an update from a second app by it.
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
Compression=lzma2/max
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

{ The user's PATH without the CLI's folder, compared case-insensitively and ignoring a trailing backslash. }
function PathWithout(const Path, Folder: String): String;
var
  Rest, Entry: String;
  Split: Integer;
begin
  Result := '';
  Rest := Path;
  while Rest <> '' do
  begin
    Split := Pos(';', Rest);
    if Split = 0 then
    begin
      Entry := Rest;
      Rest := '';
    end
    else
    begin
      Entry := Copy(Rest, 1, Split - 1);
      Delete(Rest, 1, Split);
    end;
    if (Entry <> '') and (CompareText(RemoveBackslashUnlessRoot(Entry), RemoveBackslashUnlessRoot(Folder)) <> 0) then
    begin
      if Result <> '' then
        Result := Result + ';';
      Result := Result + Entry;
    end;
  end;
end;

{ Puts the CLI's folder on the user's PATH, or takes it off. Leaves every other entry as it was. }
procedure SetCliOnPath(const OnPath: Boolean);
var
  Path, Folder, Changed: String;
begin
  Folder := ExpandConstant('{app}\cli');
  if not RegQueryStringValue(HKCU, EnvironmentKey, 'Path', Path) then
    Path := '';
  Changed := PathWithout(Path, Folder);
  if OnPath then
  begin
    if Changed <> '' then
      Changed := Changed + ';';
    Changed := Changed + Folder;
  end;
  if Changed = Path then
    Exit;
  if Changed = '' then
    RegDeleteValue(HKCU, EnvironmentKey, 'Path')
  else if not RegWriteExpandStringValue(HKCU, EnvironmentKey, 'Path', Changed) then
    Log('Could not change the user''s PATH');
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
