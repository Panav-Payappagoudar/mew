#define MyAppName "Mew Browser"
#define MyAppVersion "1.4.11"
#define MyAppPublisher "Mew Project"
#define MyAppExeName "MewBrowser.exe"
#define PublishDir "..\artifacts\publish\standalone-win-x64"

[Setup]
AppId={{8F3B52A4-7C64-4821-B102-A6B4D501F702}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\Programs\MewBrowser
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
OutputDir=..\artifacts\installer
OutputBaseFilename=MewBrowserSetup-Standalone-win-x64
SetupIconFile=..\Browser\Assets\Mew.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
CloseApplications=yes
CloseApplicationsFilter=MewBrowser.exe

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser"; ValueType: string; ValueName: ""; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Quiet, lightweight native Windows web browser"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "http"; ValueData: "MewBrowserHTML"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities\URLAssociations"; ValueType: string; ValueName: "https"; ValueData: "MewBrowserHTML"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".htm"; ValueData: "MewBrowserHTML"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities\FileAssociations"; ValueType: string; ValueName: ".html"; ValueData: "MewBrowserHTML"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Clients\StartMenuInternet\MewBrowser\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "MewBrowser"; ValueData: "Software\Clients\StartMenuInternet\MewBrowser\Capabilities"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\MewBrowserHTML"; ValueType: string; ValueName: ""; ValueData: "Mew Browser Document"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\MewBrowserHTML\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\MewBrowserHTML\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[Code]
function IsWebView2Installed: Boolean;
var
  Ver: String;
begin
  Result :=
    RegQueryStringValue(HKLM, 'SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Ver) or
    RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Ver) or
    RegQueryStringValue(HKCU, 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Ver);
end;

procedure DeleteAppPayload(const Dir: String);
var
  FindRec: TFindRec;
  FullPath: String;
begin
  if not DirExists(Dir) then Exit;
  if FindFirst(Dir + '\*', FindRec) then
  begin
    try
      repeat
        if (FindRec.Name = '.') or (FindRec.Name = '..') then Continue;
        FullPath := Dir + '\' + FindRec.Name;
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
        begin
          DeleteAppPayload(FullPath);
          RemoveDir(FullPath);
        end
        else
        begin
          if (CompareText(FindRec.Name, 'unins000.exe') <> 0) and
             (CompareText(FindRec.Name, 'unins000.dat') <> 0) and
             (CompareText(FindRec.Name, 'unins000.msg') <> 0) then
          begin
            DeleteFile(FullPath);
          end;
        end;
      until not FindNext(FindRec);
    finally
      FindClose(FindRec);
    end;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
  begin
    // Purge stale files from any earlier Lightweight/versioned install before extracting
    DeleteAppPayload(ExpandConstant('{app}'));
  end;
end;

function InitializeSetup: Boolean;
begin
  Result := True;
  if not IsWebView2Installed then
  begin
    if MsgBox('Microsoft Edge WebView2 Runtime is required by Mew Browser and was not detected.'#13#10#13#10'Continue installation anyway?', mbConfirmation, MB_YESNO) = IDNO then
    begin
      Result := False;
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  UserDataDir: String;
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent()) then
  begin
    UserDataDir := ExpandConstant('{localappdata}\MewBrowser');
    if DirExists(UserDataDir) then
    begin
      if MsgBox('Keep your Mew Browser bookmarks, history, spaces, and settings for future reinstalls?'#13#10#13#10'Click Yes to keep your profile data (recommended), or No to remove local Mew data from this PC.', mbConfirmation, MB_YESNO) = IDNO then
      begin
        DelTree(UserDataDir, True, True, True);
      end;
    end;
  end;
end;
