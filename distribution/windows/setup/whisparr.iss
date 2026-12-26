; Whisparr Windows installer (Inno Setup 6.7 or newer).
;
; Build with build-installer.ps1, or by hand:
;   ISCC.exe /DAppVersion=2.3.0.10 /DSource=<packaged Whisparr folder> /DOutputDir=<folder> whisparr.iss
;
; Wizard: program folder, data folder, port / listen address / URL base / firewall, start mode
; (service, at sign-in, manual), service account, update channel, summary. Upgrades read the
; previous choices and the existing config.xml, so Next-Next-Install keeps everything as it was.
;
; Silent install (all optional, defaults = previous install or the values below):
;   /VERYSILENT /DIR="C:\ProgramData\Whisparr" /DATADIR="D:\Whisparr" /PORT=6969 /BIND=all|local
;   /URLBASE=whisparr /FIREWALL=yes|no /STARTMODE=service|startup|none
;   /SERVICEACCOUNT=LocalService|LocalSystem|DOMAIN\user /SERVICEPASSWORD=... /CHANNEL=production|test
;   /AUTOUPDATE=yes|no /DESKTOPICON=yes|no

#ifndef AppVersion
  #define AppVersion GetEnv('WHISPARR_VERSION')
#endif
#if AppVersion == ""
  #undef AppVersion
  #define AppVersion "2.0.0.0"
#endif
#ifndef Runtime
  #define Runtime "win-x64"
#endif
#ifndef Framework
  #define Framework "net10.0"
#endif
#ifndef Source
  #define Source "..\..\..\_artifacts\" + Runtime + "\" + Framework + "\Whisparr"
#endif
#ifndef OutputDir
  #define OutputDir "..\..\..\_artifacts"
#endif
#define AppName "Whisparr"
#define AppPublisher "Team Whisparr"
#define AppURL "https://whisparr.com/"
#define DefaultPort "6969"

[Setup]
; Same AppId as the original Whisparr installer, so this one upgrades it in place.
AppId={{56C1065D-3523-4025-B76D-6F73F67F7F69}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}
AppUpdatesURL={#AppURL}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Setup
AppCopyright=GNU GPL v3
DefaultDirName={commonappdata}\Whisparr
UsePreviousAppDir=yes
DisableDirPage=no
; Runs elevated, so it lives apart from the files Whisparr itself may change
UninstallFilesDir={app}\uninstall
UninstallLogMode=overwrite
DisableProgramGroupPage=yes
DisableWelcomePage=no
DisableReadyPage=no
AllowUNCPath=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=Whisparr.{#AppVersion}.{#Runtime}-installer
Compression=lzma2/max
SolidCompression=yes
SetupLogging=yes
CloseApplications=no
RestartApplications=no
SetupIconFile=..\..\..\src\NzbDrone.Host\Whisparr.ico
UninstallDisplayIcon={app}\bin\Whisparr.exe
UninstallDisplayName={#AppName}
WizardStyle=modern dark windows11 includetitlebar
; Surface 2 of the "Afterglow" brand (docs/brand), same as the wizard images
WizardBackColor=#15151F
WizardSizePercent=110
WizardImageFile=images\wizard-100.bmp,images\wizard-150.bmp,images\wizard-200.bmp,images\wizard-250.bmp
WizardSmallImageFile=images\wizard-small-100.bmp,images\wizard-small-150.bmp,images\wizard-small-200.bmp,images\wizard-small-250.bmp

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
WelcomeLabel2=This wizard installs [name/ver] on your computer.%n%nYou can choose where Whisparr keeps its data, which port the web interface uses, whether it runs as a Windows service and which update channel it follows.%n%nAn existing installation is upgraded in place: your database and settings are kept.
SelectDirDesc=Where should the Whisparr program be installed?
SelectDirLabel3=The program files go into a "bin" sub folder of this folder. Whisparr updates itself there, so the default (under ProgramData) is the best choice for most people.
FinishedHeadingLabel=Whisparr is ready

[Dirs]
; Permissions are set by Configure-Whisparr.ps1 -Phase Lock, before any file is copied
Name: "{app}"
Name: "{app}\uninstall"; Flags: uninsalwaysuninstall

[InstallDelete]
; The bin folder is replaced on every install; data next to it is kept.
; {app}\bin was already emptied by Configure-Whisparr.ps1 -Phase Lock
; The uninstaller of older versions, now in the uninstall folder
Type: files; Name: "{app}\unins000.*"
; Recreated below when still wanted, so switching start mode or the desktop icon off cleans up.
Type: files; Name: "{userstartup}\Whisparr.lnk"
Type: files; Name: "{autodesktop}\Whisparr.lnk"
Type: files; Name: "{autoprograms}\Whisparr.lnk"

[Files]
Source: "{#Source}\*"; Excludes: "Whisparr.Update"; DestDir: "{app}\bin"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "Configure-Whisparr.ps1"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\Whisparr"; Filename: "{app}\bin\Whisparr.exe"; Parameters: "/icon {code:DataArg}"; WorkingDir: "{app}\bin"; Check: IsNotServiceMode
Name: "{autoprograms}\Whisparr web interface"; Filename: "{code:WebUrl}"; IconFilename: "{app}\bin\Whisparr.exe"
Name: "{autodesktop}\Whisparr"; Filename: "{app}\bin\Whisparr.exe"; Parameters: "/icon {code:DataArg}"; WorkingDir: "{app}\bin"; Check: WantDesktopIcon and IsNotServiceMode
; A service already runs and only its account may use the data folder, so open the web interface instead
Name: "{autodesktop}\Whisparr"; Filename: "{code:WebUrl}"; IconFilename: "{app}\bin\Whisparr.exe"; Check: WantDesktopIcon and IsServiceMode
Name: "{userstartup}\Whisparr"; Filename: "{app}\bin\Whisparr.exe"; Parameters: "{code:DataArg}"; WorkingDir: "{app}\bin"; Check: IsStartupMode

[Registry]
Root: HKLM; Subkey: "Software\Whisparr\Setup"; ValueType: string; ValueName: "DataFolder"; ValueData: "{code:GetDataFolder}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\Whisparr\Setup"; ValueType: string; ValueName: "StartMode"; ValueData: "{code:GetStartMode}"

[Run]
Filename: "{code:WebUrl}"; Description: "Open Whisparr in your browser"; Flags: postinstall shellexec nowait skipifsilent runasoriginaluser; Check: IsServiceMode
Filename: "{app}\bin\Whisparr.exe"; Parameters: "{code:DataArg}"; WorkingDir: "{app}\bin"; Description: "Start Whisparr"; Flags: postinstall nowait skipifsilent runasoriginaluser; Check: IsNotServiceMode

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Stop-Service Whisparr -Force -ErrorAction SilentlyContinue; Get-Process Whisparr,Whisparr.Console -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; if (Get-Service Whisparr -ErrorAction SilentlyContinue) {{ sc.exe delete Whisparr }; Get-NetFirewallRule -Group Whisparr -ErrorAction SilentlyContinue | Remove-NetFirewallRule"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveWhisparrService"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\bin"

[Code]
const
  ModeService = 0;
  ModeStartup = 1;
  ModeNone = 2;
  AcctLocalService = 0;
  AcctLocalSystem = 1;
  AcctUser = 2;

var
  DataPage: TInputDirWizardPage;
  NetworkPage, StartPage, AccountPage, UpdatePage: TWizardPage;
  PortEdit, UrlBaseEdit, UserEdit: TNewEdit;
  PasswordEdit: TPasswordEdit;
  BindAllRadio, BindLocalRadio: TNewRadioButton;
  FirewallCheck, DesktopCheck, AutoUpdateCheck: TNewCheckBox;
  ServiceRadio, StartupRadio, NoneRadio: TNewRadioButton;
  LocalServiceRadio, LocalSystemRadio, UserRadio: TNewRadioButton;
  ProductionRadio, TestRadio: TNewRadioButton;
  UserLabel, PasswordLabel: TNewStaticText;

  ExistingInstall: Boolean;
  ServiceExists: Boolean;
  ExistingServiceAccount: String;
  ExistingPort: Integer;
  ExistingBind: String;
  LoadedConfigFolder: String;
  UninstallDataFolder: String;

function SetEnvironmentVariable(lpName, lpValue: String): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';
function LogonUser(lpszUsername, lpszDomain, lpszPassword: String; dwLogonType, dwLogonProvider: Integer; var phToken: THandle): Boolean;
  external 'LogonUserW@advapi32.dll stdcall';
function CloseHandle(hObject: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';

{ ---------- small helpers ---------- }

function DefaultDataFolder: String;
begin
  Result := ExpandConstant('{commonappdata}\Whisparr');
end;

function NormalizeFolder(const Folder: String): String;
begin
  Result := RemoveBackslashUnlessRoot(Trim(Folder));
end;

function SameFolder(const A, B: String): Boolean;
begin
  Result := CompareText(NormalizeFolder(A), NormalizeFolder(B)) = 0;
end;

function IsYes(const Value: String): Boolean;
var
  V: String;
begin
  V := Lowercase(Trim(Value));
  Result := (V = 'yes') or (V = 'true') or (V = '1');
end;

function XmlValue(const Xml, Tag: String): String;
var
  S, E: Integer;
begin
  Result := '';
  S := Pos('<' + Tag + '>', Xml);
  if S > 0 then
  begin
    S := S + Length(Tag) + 2;
    E := Pos('</' + Tag + '>', Xml);
    if E > S then
      Result := Trim(Copy(Xml, S, E - S));
  end;
end;

function AddText(Page: TWizardPage; Top: Integer; const Caption: String; Bold: Boolean): TNewStaticText;
begin
  Result := TNewStaticText.Create(Page);
  Result.Parent := Page.Surface;
  Result.Top := Top;
  Result.Left := 0;
  Result.AutoSize := True;
  Result.WordWrap := True;
  Result.Width := Page.SurfaceWidth;
  Result.Caption := Caption;
  if Bold then
    Result.Font.Style := [fsBold];
end;

function AddRadio(Page: TWizardPage; Top, Indent: Integer; const Caption: String): TNewRadioButton;
begin
  Result := TNewRadioButton.Create(Page);
  Result.Parent := Page.Surface;
  Result.Top := Top;
  Result.Left := Indent;
  Result.Width := Page.SurfaceWidth - Indent;
  Result.Height := ScaleY(17);
  Result.Caption := Caption;
end;

function AddCheck(Page: TWizardPage; Top: Integer; const Caption: String): TNewCheckBox;
begin
  Result := TNewCheckBox.Create(Page);
  Result.Parent := Page.Surface;
  Result.Top := Top;
  Result.Left := 0;
  Result.Width := Page.SurfaceWidth;
  Result.Height := ScaleY(17);
  Result.Caption := Caption;
end;

function AddEdit(Page: TWizardPage; Top, Left, Width: Integer; const Text: String): TNewEdit;
begin
  Result := TNewEdit.Create(Page);
  Result.Parent := Page.Surface;
  Result.Top := Top;
  Result.Left := Left;
  Result.Width := Width;
  Result.Text := Text;
end;

function Below(Control: TControl; Gap: Integer): Integer;
begin
  Result := Control.Top + Control.Height + ScaleY(Gap);
end;

{ ---------- values used by the [Sections] ---------- }

function GetDataFolder(Param: String): String;
begin
  Result := NormalizeFolder(DataPage.Values[0]);
end;

function GetPort: Integer;
begin
  Result := StrToIntDef(Trim(PortEdit.Text), 0);
end;

function GetBindAddress: String;
begin
  if BindLocalRadio.Checked then
    Result := '127.0.0.1'
  else if (ExistingBind <> '') and (ExistingBind <> '*') and (ExistingBind <> '127.0.0.1') then
    Result := ExistingBind
  else
    Result := '*';
end;

function GetUrlBase: String;
begin
  Result := Trim(UrlBaseEdit.Text);
  while (Length(Result) > 0) and (Result[1] = '/') do
    Delete(Result, 1, 1);
  while (Length(Result) > 0) and (Result[Length(Result)] = '/') do
    Delete(Result, Length(Result), 1);
end;

function GetStartModeIndex: Integer;
begin
  if StartupRadio.Checked then
    Result := ModeStartup
  else if NoneRadio.Checked then
    Result := ModeNone
  else
    Result := ModeService;
end;

function GetStartMode(Param: String): String;
begin
  case GetStartModeIndex of
    ModeStartup: Result := 'startup';
    ModeNone: Result := 'none';
  else
    Result := 'service';
  end;
end;

function IsServiceMode: Boolean;
begin
  Result := GetStartModeIndex = ModeService;
end;

function IsNotServiceMode: Boolean;
begin
  Result := not IsServiceMode;
end;

function IsStartupMode: Boolean;
begin
  Result := GetStartModeIndex = ModeStartup;
end;

function WantDesktopIcon: Boolean;
begin
  Result := DesktopCheck.Checked;
end;

function DataArg(Param: String): String;
begin
  if SameFolder(GetDataFolder(''), DefaultDataFolder) then
    Result := ''
  else
    Result := '"-data=' + GetDataFolder('') + '"';
end;

function WebUrl(Param: String): String;
begin
  Result := 'http://localhost:' + IntToStr(GetPort);
  if GetUrlBase <> '' then
    Result := Result + '/' + GetUrlBase;
end;

function GetUserName: String;
begin
  Result := Trim(UserEdit.Text);
  if (Result <> '') and (Pos('\', Result) = 0) and (Pos('@', Result) = 0) then
    Result := '.\' + Result;
end;

function KeepServiceAccount: Boolean;
begin
  { Re-running setup cannot read the stored password: keep the existing account when it is unchanged. }
  Result := ServiceExists and UserRadio.Checked and (PasswordEdit.Text = '') and
    (CompareText(GetUserName, ExistingServiceAccount) = 0);
end;

function GetServiceAccountArg: String;
begin
  if LocalSystemRadio.Checked then
    Result := 'LocalSystem'
  else if UserRadio.Checked then
  begin
    if KeepServiceAccount then
      Result := 'Keep'
    else
      Result := GetUserName;
  end
  else
    Result := 'LocalService';
end;

function GetServiceAccountText: String;
begin
  if LocalSystemRadio.Checked then
    Result := 'Local System'
  else if UserRadio.Checked then
    Result := GetUserName
  else
    Result := 'Local Service';
end;

{ ---------- reading the existing installation ---------- }

procedure LoadExistingConfig(const Folder: String);
var
  Xml: AnsiString;
  S: String;
begin
  LoadedConfigFolder := NormalizeFolder(Folder);
  ExistingPort := 0;
  if not LoadStringFromFile(AddBackslash(LoadedConfigFolder) + 'config.xml', Xml) then
    exit;

  ExistingPort := StrToIntDef(XmlValue(Xml, 'Port'), 0);
  if ExistingPort > 0 then
    PortEdit.Text := IntToStr(ExistingPort);

  ExistingBind := XmlValue(Xml, 'BindAddress');
  if ExistingBind = '127.0.0.1' then
    BindLocalRadio.Checked := True
  else
    BindAllRadio.Checked := True;
  if (ExistingBind <> '') and (ExistingBind <> '*') and (ExistingBind <> '127.0.0.1') then
    BindAllRadio.Caption := 'Keep the current listen address (' + ExistingBind + ')';

  UrlBaseEdit.Text := XmlValue(Xml, 'UrlBase');
  S := Lowercase(XmlValue(Xml, 'Branch'));
  if S = 'v2-develop' then
    TestRadio.Checked := True
  else
    ProductionRadio.Checked := True;
  AutoUpdateCheck.Checked := CompareText(XmlValue(Xml, 'UpdateAutomatically'), 'True') = 0;
end;

function ServiceImagePath: String;
begin
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\Whisparr', 'ImagePath', Result) then
    Result := '';
end;

function DataFolderFromService: String;
var
  ImagePath: String;
  P: Integer;
begin
  { "C:\...\Whisparr.Console.exe" "-data=D:\Whisparr" or /data=D:\Whisparr }
  Result := '';
  ImagePath := ServiceImagePath;
  P := Pos('data=', Lowercase(ImagePath));
  if P = 0 then
    exit;
  Result := Copy(ImagePath, P + 5, Length(ImagePath));
  P := Pos('"', Result);
  if P > 0 then
    Result := Copy(Result, 1, P - 1);
  Result := NormalizeFolder(Result);
end;

{ ---------- validation ---------- }

function PortInUse(Port: Integer): Boolean;
var
  Code: Integer;
begin
  Result := False;
  if Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -Command "if (Get-NetTCPConnection -State Listen -LocalPort ' + IntToStr(Port) +
      ' -ErrorAction SilentlyContinue) { exit 3 } else { exit 0 }"', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Result := Code = 3;
end;

function CheckCredentials(var Error: String): Boolean;
var
  Name, Domain, User: String;
  P: Integer;
  Token: THandle;
begin
  Name := GetUserName;
  P := Pos('\', Name);
  if P > 0 then
  begin
    Domain := Copy(Name, 1, P - 1);
    User := Copy(Name, P + 1, Length(Name));
  end
  else
  begin
    Domain := '';
    User := Name;
  end;
  { Network logon checks the password without needing "Log on as a service", which setup grants later. }
  Result := LogonUser(User, Domain, PasswordEdit.Text, 3, 0, Token);
  if Result then
    CloseHandle(Token)
  else
    Error := SysErrorMessage(DLLGetLastError);
end;

function ValidFolderText(const Folder: String): Boolean;
begin
  Result := (Pos('=', Folder) = 0) and (Pos('"', Folder) = 0);
end;

function ValidUrlBase(const Value: String): Boolean;
var
  I: Integer;
  C: Char;
begin
  Result := True;
  for I := 1 to Length(Value) do
  begin
    C := Value[I];
    if not (((C >= 'a') and (C <= 'z')) or ((C >= 'A') and (C <= 'Z')) or ((C >= '0') and (C <= '9')) or
        (C = '-') or (C = '_') or (C = '.') or (C = '/')) then
    begin
      Result := False;
      exit;
    end;
  end;
end;

{ ---------- wizard ---------- }

procedure AccountRadioClick(Sender: TObject);
begin
  UserEdit.Enabled := UserRadio.Checked;
  PasswordEdit.Enabled := UserRadio.Checked;
  UserLabel.Enabled := UserRadio.Checked;
  PasswordLabel.Enabled := UserRadio.Checked;
end;

procedure CreateNetworkPage;
var
  T: TNewStaticText;
  Y: Integer;
begin
  NetworkPage := CreateCustomPage(DataPage.ID, 'Network', 'How can Whisparr be reached?');

  T := AddText(NetworkPage, 0, 'Port of the web interface', True);
  PortEdit := AddEdit(NetworkPage, Below(T, 4), 0, ScaleX(80), '{#DefaultPort}');
  T := AddText(NetworkPage, PortEdit.Top + ScaleY(3), '', False);
  T.Left := ScaleX(92);
  T.Width := NetworkPage.SurfaceWidth - ScaleX(92);
  T.Caption := 'Default 6969. Browse to http://<this computer>:<port>';

  T := AddText(NetworkPage, Below(PortEdit, 14), 'Listen on', True);
  BindAllRadio := AddRadio(NetworkPage, Below(T, 4), 0, 'All network interfaces (phones, TVs and other computers can connect)');
  BindLocalRadio := AddRadio(NetworkPage, Below(BindAllRadio, 2), 0, 'This computer only (127.0.0.1)');
  BindAllRadio.Checked := True;

  T := AddText(NetworkPage, Below(BindLocalRadio, 14), 'URL base (optional)', True);
  UrlBaseEdit := AddEdit(NetworkPage, Below(T, 4), 0, ScaleX(160), '');
  T := AddText(NetworkPage, UrlBaseEdit.Top + ScaleY(3), '', False);
  T.Left := ScaleX(172);
  T.Width := NetworkPage.SurfaceWidth - ScaleX(172);
  T.Caption := 'Only for a reverse proxy, e.g. "whisparr"';

  Y := Below(UrlBaseEdit, 16);
  FirewallCheck := AddCheck(NetworkPage, Y, 'Allow this port through Windows Firewall (domain and private networks)');
  FirewallCheck.Checked := True;
end;

procedure CreateStartPage;
var
  T: TNewStaticText;
begin
  StartPage := CreateCustomPage(NetworkPage.ID, 'Start', 'How should Whisparr start?');

  ServiceRadio := AddRadio(StartPage, 0, 0, 'As a Windows service (recommended)');
  ServiceRadio.Font.Style := [fsBold];
  T := AddText(StartPage, Below(ServiceRadio, 0), 'Starts with the computer, before anyone signs in, and keeps running in the background.', False);
  T.Left := ScaleX(18);
  T.Width := StartPage.SurfaceWidth - ScaleX(18);

  StartupRadio := AddRadio(StartPage, Below(T, 10), 0, 'When I sign in to Windows');
  StartupRadio.Font.Style := [fsBold];
  T := AddText(StartPage, Below(StartupRadio, 0), 'Runs in the system tray of your Windows session and stops when you sign out.', False);
  T.Left := ScaleX(18);
  T.Width := StartPage.SurfaceWidth - ScaleX(18);

  NoneRadio := AddRadio(StartPage, Below(T, 10), 0, 'Only when I start it myself');
  NoneRadio.Font.Style := [fsBold];

  DesktopCheck := AddCheck(StartPage, Below(NoneRadio, 22), 'Create a desktop shortcut');
  DesktopCheck.Checked := True;
  ServiceRadio.Checked := True;
end;

procedure CreateAccountPage;
var
  T: TNewStaticText;
begin
  AccountPage := CreateCustomPage(StartPage.ID, 'Service account', 'Which Windows account should the service use?');

  LocalServiceRadio := AddRadio(AccountPage, 0, 0, 'Local Service (most secure, local disks only)');
  LocalSystemRadio := AddRadio(AccountPage, Below(LocalServiceRadio, 4), 0, 'Local System (full access to this computer)');
  UserRadio := AddRadio(AccountPage, Below(LocalSystemRadio, 4), 0, 'This account (needed for network shares and NAS folders):');
  LocalServiceRadio.OnClick := @AccountRadioClick;
  LocalSystemRadio.OnClick := @AccountRadioClick;
  UserRadio.OnClick := @AccountRadioClick;

  UserLabel := AddText(AccountPage, Below(UserRadio, 8), 'User name', False);
  UserLabel.Left := ScaleX(18);
  UserLabel.Width := ScaleX(90);
  UserEdit := AddEdit(AccountPage, UserLabel.Top - ScaleY(3), ScaleX(110), ScaleX(220), '');
  PasswordLabel := AddText(AccountPage, Below(UserEdit, 10), 'Password', False);
  PasswordLabel.Left := ScaleX(18);
  PasswordLabel.Width := ScaleX(90);
  PasswordEdit := TPasswordEdit.Create(AccountPage);
  PasswordEdit.Parent := AccountPage.Surface;
  PasswordEdit.Top := PasswordLabel.Top - ScaleY(3);
  PasswordEdit.Left := ScaleX(110);
  PasswordEdit.Width := ScaleX(220);

  T := AddText(AccountPage, Below(PasswordEdit, 14),
    'Use .\name for a local account or DOMAIN\name for a domain account. Setup checks the password and grants the account ' +
    '"Log on as a service" and access to the Whisparr folders. Give it access to your media folders yourself.', False);
  LocalServiceRadio.Checked := True;
end;

procedure CreateUpdatePage;
var
  T: TNewStaticText;
begin
  UpdatePage := CreateCustomPage(AccountPage.ID, 'Updates', 'Which updates should Whisparr offer?');

  ProductionRadio := AddRadio(UpdatePage, 0, 0, 'Production (stable releases)');
  ProductionRadio.Font.Style := [fsBold];
  T := AddText(UpdatePage, Below(ProductionRadio, 0), 'Tested releases only. Recommended.', False);
  T.Left := ScaleX(18);
  T.Width := UpdatePage.SurfaceWidth - ScaleX(18);
  TestRadio := AddRadio(UpdatePage, Below(T, 10), 0, 'Test (pre-releases)');
  TestRadio.Font.Style := [fsBold];
  T := AddText(UpdatePage, Below(TestRadio, 0), 'New features first, from the development branch. You can switch later under Info.', False);
  T.Left := ScaleX(18);
  T.Width := UpdatePage.SurfaceWidth - ScaleX(18);

  AutoUpdateCheck := AddCheck(UpdatePage, Below(T, 22), 'Install updates automatically');
  ProductionRadio.Checked := True;
end;

procedure ApplyCommandLine;
var
  S: String;
begin
  S := ExpandConstant('{param:DATADIR|}');
  if S <> '' then
    DataPage.Values[0] := S;
  if not SameFolder(DataPage.Values[0], LoadedConfigFolder) then
    LoadExistingConfig(DataPage.Values[0]);

  S := ExpandConstant('{param:PORT|}');
  if S <> '' then PortEdit.Text := S;
  S := Lowercase(ExpandConstant('{param:BIND|}'));
  if S = 'local' then BindLocalRadio.Checked := True else if S = 'all' then BindAllRadio.Checked := True;
  S := ExpandConstant('{param:URLBASE|}');
  if S <> '' then UrlBaseEdit.Text := S;
  S := ExpandConstant('{param:FIREWALL|}');
  if S <> '' then FirewallCheck.Checked := IsYes(S);

  S := Lowercase(ExpandConstant('{param:STARTMODE|}'));
  if S = 'service' then ServiceRadio.Checked := True
  else if S = 'startup' then StartupRadio.Checked := True
  else if S = 'none' then NoneRadio.Checked := True;
  S := ExpandConstant('{param:DESKTOPICON|}');
  if S <> '' then DesktopCheck.Checked := IsYes(S);

  S := ExpandConstant('{param:SERVICEACCOUNT|}');
  if CompareText(S, 'LocalService') = 0 then LocalServiceRadio.Checked := True
  else if CompareText(S, 'LocalSystem') = 0 then LocalSystemRadio.Checked := True
  else if S <> '' then
  begin
    UserRadio.Checked := True;
    UserEdit.Text := S;
  end;
  S := ExpandConstant('{param:SERVICEPASSWORD|}');
  if S <> '' then PasswordEdit.Text := S;

  S := Lowercase(ExpandConstant('{param:CHANNEL|}'));
  if S = 'test' then TestRadio.Checked := True else if S = 'production' then ProductionRadio.Checked := True;
  S := ExpandConstant('{param:AUTOUPDATE|}');
  if S <> '' then AutoUpdateCheck.Checked := IsYes(S);
  AccountRadioClick(nil);
end;

procedure InitializeWizard;
var
  Data, Mode: String;
begin
  ExistingInstall := GetPreviousData('StartMode', '') <> '';
  ServiceExists := RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\Whisparr', 'ObjectName', ExistingServiceAccount);
  if not ServiceExists then
    ExistingServiceAccount := '';
  ExistingInstall := ExistingInstall or ServiceExists or
    FileExists(ExpandConstant('{commonappdata}\Whisparr\bin\Whisparr.exe'));

  DataPage := CreateInputDirPage(wpSelectDir, 'Data folder',
    'Where should Whisparr keep its database, settings, logs and backups?',
    'Keep the default unless you want the data on another disk. When this folder already contains a Whisparr ' +
    'database it is used as is, and the settings below are read from it.', False, 'Whisparr');
  DataPage.Add('');

  CreateNetworkPage;
  CreateStartPage;
  CreateAccountPage;
  CreateUpdatePage;

  { Defaults: previous choices, then the existing service, then the standard values. }
  Data := GetPreviousData('DataFolder', '');
  if Data = '' then Data := DataFolderFromService;
  if Data = '' then Data := DefaultDataFolder;
  DataPage.Values[0] := Data;
  LoadExistingConfig(Data);

  Mode := GetPreviousData('StartMode', '');
  if Mode = '' then
  begin
    if ServiceExists then
      Mode := 'service'
    else if FileExists(ExpandConstant('{userstartup}\Whisparr.lnk')) then
      Mode := 'startup'
    else if ExistingInstall then
      Mode := 'none'
    else
      Mode := 'service';
  end;
  if Mode = 'startup' then StartupRadio.Checked := True
  else if Mode = 'none' then NoneRadio.Checked := True
  else ServiceRadio.Checked := True;
  if ExistingInstall then
    DesktopCheck.Checked := FileExists(ExpandConstant('{autodesktop}\Whisparr.lnk'));
  if GetPreviousData('Firewall', '') <> '' then
    FirewallCheck.Checked := IsYes(GetPreviousData('Firewall', ''));

  if ServiceExists then
  begin
    if CompareText(ExistingServiceAccount, 'LocalSystem') = 0 then
      LocalSystemRadio.Checked := True
    else if (Pos('localservice', Lowercase(ExistingServiceAccount)) > 0) or (ExistingServiceAccount = '') then
      LocalServiceRadio.Checked := True
    else
    begin
      UserRadio.Checked := True;
      UserEdit.Text := ExistingServiceAccount;
    end;
  end;

  ApplyCommandLine;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'DataFolder', GetDataFolder(''));
  SetPreviousData(PreviousDataKey, 'StartMode', GetStartMode(''));
  if FirewallCheck.Checked then
    SetPreviousData(PreviousDataKey, 'Firewall', 'yes')
  else
    SetPreviousData(PreviousDataKey, 'Firewall', 'no');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = AccountPage.ID) and not IsServiceMode;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = AccountPage.ID then
    AccountRadioClick(nil);
  if CurPageID = wpFinished then
    WizardForm.FinishedLabel.Caption :=
      'Whisparr ' + '{#AppVersion}' + ' is installed.' + #13#10#13#10 +
      'Web interface: ' + WebUrl('') + #13#10 +
      'Data folder: ' + GetDataFolder('') + #13#10#13#10 +
      'On first start Whisparr asks you to choose a user name and password.';
end;

function ValidatePages(CurPageID: Integer; Silent: Boolean): Boolean;
var
  Port: Integer;
  Error, App: String;
begin
  Result := True;

  if (CurPageID = wpSelectDir) or (CurPageID = DataPage.ID) then
  begin
    App := NormalizeFolder(WizardDirValue);
    if not ValidFolderText(App) or not ValidFolderText(DataPage.Values[0]) then
    begin
      SuppressibleMsgBox('Folder names cannot contain = or ".', mbError, MB_OK, IDOK);
      Result := False;
      exit;
    end;
  end;

  if CurPageID = DataPage.ID then
  begin
    if Length(GetDataFolder('')) <= 3 then
    begin
      SuppressibleMsgBox('Choose a folder, not the root of a drive.', mbError, MB_OK, IDOK);
      Result := False;
    end
    else if Pos(Lowercase(AddBackslash(NormalizeFolder(WizardDirValue)) + 'bin\'), Lowercase(AddBackslash(GetDataFolder('')))) = 1 then
    begin
      SuppressibleMsgBox('The data folder cannot be inside the program''s bin folder, which is replaced on every update.', mbError, MB_OK, IDOK);
      Result := False;
    end
    else if not SameFolder(GetDataFolder(''), LoadedConfigFolder) then
      LoadExistingConfig(GetDataFolder(''));
  end;

  if CurPageID = NetworkPage.ID then
  begin
    Port := GetPort;
    if (Port < 1) or (Port > 65535) then
    begin
      SuppressibleMsgBox('Enter a port between 1 and 65535.', mbError, MB_OK, IDOK);
      Result := False;
    end
    else if not ValidUrlBase(GetUrlBase) then
    begin
      SuppressibleMsgBox('The URL base may only contain letters, digits, "-", "_", "." and "/".', mbError, MB_OK, IDOK);
      Result := False;
    end
    else if not (ExistingInstall and (Port = ExistingPort)) and not (ExistingInstall and (ExistingPort = 0) and (Port = {#DefaultPort})) and PortInUse(Port) then
      Result := SuppressibleMsgBox('Port ' + IntToStr(Port) + ' is already used by another program on this computer. ' +
        'Whisparr will not start on a port that is taken.' + #13#10#13#10 + 'Use this port anyway?',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES;
  end;

  if (CurPageID = AccountPage.ID) and IsServiceMode and UserRadio.Checked then
  begin
    if Trim(UserEdit.Text) = '' then
    begin
      SuppressibleMsgBox('Enter the account name, or choose Local Service or Local System.', mbError, MB_OK, IDOK);
      Result := False;
    end
    else if not KeepServiceAccount and not CheckCredentials(Error) then
    begin
      SuppressibleMsgBox('Windows did not accept this user name and password:' + #13#10 + Error, mbError, MB_OK, IDOK);
      Result := False;
    end;
  end;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := ValidatePages(CurPageID, False);
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var
  S: String;
begin
  S := 'Program folder:' + NewLine + Space + AddBackslash(NormalizeFolder(WizardDirValue)) + 'bin' + NewLine + NewLine;
  S := S + 'Data folder:' + NewLine + Space + GetDataFolder('');
  if FileExists(AddBackslash(GetDataFolder('')) + 'config.xml') then
    S := S + '  (existing data is kept)';
  S := S + NewLine + NewLine;
  S := S + 'Web interface:' + NewLine + Space + WebUrl('') + NewLine + Space;
  if BindLocalRadio.Checked then
    S := S + 'Reachable from this computer only'
  else
    S := S + 'Reachable from your network (' + GetBindAddress + ')';
  if FirewallCheck.Checked and not BindLocalRadio.Checked then
    S := S + NewLine + Space + 'Windows Firewall rule for TCP ' + IntToStr(GetPort);
  S := S + NewLine + NewLine + 'Start:' + NewLine + Space;
  case GetStartModeIndex of
    ModeService:
      begin
        S := S + 'Windows service, account ' + GetServiceAccountText;
        if KeepServiceAccount then
          S := S + ' (unchanged)';
      end;
    ModeStartup: S := S + 'When you sign in to Windows';
  else
    S := S + 'Manually';
  end;
  if DesktopCheck.Checked then
    S := S + NewLine + Space + 'Desktop shortcut';
  S := S + NewLine + NewLine + 'Updates:' + NewLine + Space;
  if TestRadio.Checked then S := S + 'Test channel' else S := S + 'Production channel';
  if AutoUpdateCheck.Checked then S := S + ', installed automatically' else S := S + ', installed when you choose';
  Result := S;
end;

function ConfigureParams(const Phase: String): String;
begin
  Result := '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Configure-Whisparr.ps1') + '"' +
    ' -Phase ' + Phase +
    ' -BinFolder "' + ExpandConstant('{app}\bin') + '"' +
    ' -DataFolder "' + GetDataFolder('') + '"' +
    ' -StartMode ' + GetStartMode('') +
    ' -ServiceAccount "' + GetServiceAccountArg + '"';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code, I: Integer;
  Error: AnsiString;
begin
  Result := '';
  { Silent installs never click Next, so check the values here as well. }
  if WizardSilent then
    for I := 0 to 4 do
    begin
      case I of
        0: Code := wpSelectDir;
        1: Code := DataPage.ID;
        2: Code := NetworkPage.ID;
        3: Code := AccountPage.ID;
      else
        Code := -1;
      end;
      if (Code <> -1) and not ValidatePages(Code, True) then
      begin
        Result := 'The command line options are not valid; see the setup log.';
        exit;
      end;
    end;

  { Stop a running Whisparr so its files can be replaced. }
  Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -Command "Stop-Service Whisparr -Force -ErrorAction SilentlyContinue; ' +
    'Get-Process Whisparr,Whisparr.Console -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue; ' +
    'Start-Sleep -Seconds 2"', '', SW_HIDE, ewWaitUntilTerminated, Code);

  { Before copying anything, so nobody else can slip a file in between. }
  ExtractTemporaryFile('Configure-Whisparr.ps1');
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), ConfigureParams('Lock'), '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Code := -1;
  if Code <> 0 then
  begin
    Result := 'Whisparr was not installed, because its folders could not be protected against other users (code ' + IntToStr(Code) + ').';
    if LoadStringFromFile(ExpandConstant('{tmp}\lock-error.txt'), Error) then
      Result := Result + #13#10#13#10 + UTF8Decode(Error);
    Log(Result);
    if ServiceExists then
      Exec(ExpandConstant('{sys}\sc.exe'), 'start Whisparr', '', SW_HIDE, ewWaitUntilTerminated, Code);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Params, LogFile: String;
  Code: Integer;
begin
  if CurStep <> ssPostInstall then
    exit;

  WizardForm.StatusLabel.Caption := 'Configuring Whisparr and starting it...';
  WizardForm.ProgressGauge.Style := npbstMarquee;
  Params := ConfigureParams('Configure') +
    ' -Port ' + IntToStr(GetPort) +
    ' -BindAddress "' + GetBindAddress + '"' +
    ' -UrlBase "' + GetUrlBase + '"';
  if TestRadio.Checked then Params := Params + ' -Branch v2-develop' else Params := Params + ' -Branch v2';
  if AutoUpdateCheck.Checked then Params := Params + ' -UpdateAutomatically true' else Params := Params + ' -UpdateAutomatically false';
  if FirewallCheck.Checked then Params := Params + ' -Firewall true' else Params := Params + ' -Firewall false';

  if IsServiceMode and UserRadio.Checked and not KeepServiceAccount then
    SetEnvironmentVariable('WHISPARR_SERVICE_PASSWORD', PasswordEdit.Text);
  try
    if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Code := -1;
  finally
    SetEnvironmentVariable('WHISPARR_SERVICE_PASSWORD', '');
  end;

  LogFile := AddBackslash(GetDataFolder('')) + 'logs\setup.log';
  if Code <> 0 then
    SuppressibleMsgBox('Whisparr was installed, but applying the settings failed (code ' + IntToStr(Code) + ').' + #13#10 +
      'Details are in ' + LogFile, mbError, MB_OK, IDOK);
end;

{ ---------- uninstall ---------- }

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
  begin
    if not RegQueryStringValue(HKLM, 'Software\Whisparr\Setup', 'DataFolder', UninstallDataFolder) then
      UninstallDataFolder := '';
  end;

  if (CurUninstallStep = usPostUninstall) and (Length(UninstallDataFolder) > 3) and
     (FileExists(AddBackslash(UninstallDataFolder) + 'config.xml') or FileExists(AddBackslash(UninstallDataFolder) + 'whisparr2.db')) then
  begin
    if SuppressibleMsgBox('Also delete the Whisparr data in ' + UninstallDataFolder + '?' + #13#10#13#10 +
        'This removes the database, settings, logs and backups. Your media files are not touched.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES then
      DelTree(UninstallDataFolder, True, True, True);
  end;
end;
