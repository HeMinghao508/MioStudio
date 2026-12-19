; Inno Setup 7. Build with Build-Installer.ps1 from a verified publish tree.
#define Product "MioStudio"
#define Exe Product + ".exe"
#define Key "com.miostudio.app"

[Setup]
AppId={#Key}
AppName={#Product}
AppVersion={#Release}
AppPublisher=He Mio
VersionInfoVersion={#Release}.0
VersionInfoTextVersion={#Release}.0
VersionInfoProductName={#Product}
VersionInfoProductVersion={#Release}.0
VersionInfoProductTextVersion={#Release}
VersionInfoDescription=MioStudio Setup (x64)
SetupIconFile=..\..\src\MioStudio\MioStudio.ico
UninstallDisplayIcon={app}\{#Exe}
OutputBaseFilename=MioStudio-{#Release}-win-x64-setup
SetupArchitecture=x64
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\MioStudio
DefaultGroupName=MioStudio
DisableDirPage=no
AllowNoIcons=yes
WizardStyle=modern dynamic
Compression=lzma2/fast
SolidCompression=yes
AppMutex=Local\{#Key}
SetupMutex=Local\{#Key}.setup
CloseApplications=no
RestartApplications=no

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.ForeignDir=Select an empty folder. Existing files and portable copies will not be overwritten.
zh.ForeignDir=请选择空文件夹，避免覆盖已有文件或便携版。
en.OldInstall=Please upgrade in the existing folder, or uninstall the previous version first.
zh.OldInstall=请在原安装目录升级，或先卸载旧版本。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{group}\MioStudio"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; AppUserModelID: "{#Key}"
Name: "{userdesktop}\MioStudio"; Filename: "{app}\{#Exe}"; WorkingDir: "{app}"; AppUserModelID: "{#Key}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "{cm:LaunchProgram,MioStudio}"; WorkingDir: "{app}"; Flags: nowait postinstall skipifsilent

[Code]
function HasEntries(const Dir: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Dir) + '*', Entry) then
  try
    repeat
      Result := (Entry.Name <> '.') and (Entry.Name <> '..');
    until Result or (not FindNext(Entry));
  finally
    FindClose(Entry);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Previous, Target: String;
  Registered: Boolean;
begin
  Result := '';
  Target := AddBackslash(ExpandConstant('{app}'));
  Registered := RegQueryStringValue(HKCU64,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Key}_is1',
    'InstallLocation', Previous);
  if Registered and (CompareText(AddBackslash(Previous), Target) <> 0) then
    Result := CustomMessage('OldInstall')
  else if FileExists(Target + 'portable.flag') or
          ((not Registered) and HasEntries(Target)) then
    Result := CustomMessage('ForeignDir');
end;
