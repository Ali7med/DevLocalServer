; ===========================================================================
;  DevServer.iss — Inno Setup 6 script (CR-8, answered 2026-08-02)
;
;  Produces a PER-USER installer for DevServer: no UAC at install time, install
;  root under %LOCALAPPDATA%\Programs\DevServer, matching CR-13's standard-user
;  posture. Elevation stays on-demand at runtime (machine PATH, .test names)
;  exactly as the running application already does it — the installer never
;  elevates.
;
;  The one supported way to compile this is installer\build-installer.ps1, which
;  publishes the app self-contained (bringing DevServer.exe, DevServer.Elevation.exe,
;  ServiceHost\DevServer.ServiceHost.exe and Content\ into one folder), reads the
;  SemVer from Directory.Build.props, and passes both to ISCC as /D defines below.
;
;  Encoding: UTF-8 without a BOM. Keep it that way.
; ===========================================================================

; --- Version: SemVer from Directory.Build.props, the single source -----------
; build-installer.ps1 passes /DAppVersion=x.y.z (it reads <Version> from
; Directory.Build.props). If this script is compiled directly instead, it reads
; the very same file itself, so the version is never hard-coded in two places.
#ifndef AppVersion
  #define PropsFile SourcePath + "\..\Directory.Build.props"
  #define AppVersion
  #define _VerHandle FileOpen(PropsFile)
  #if !_VerHandle
    #error Cannot open Directory.Build.props to read <Version>. Compile through installer\build-installer.ps1, or pass /DAppVersion=x.y.z.
  #endif
  #define _VerLine
  #for {_VerLine = FileRead(_VerHandle); (AppVersion == "") && !FileEof(_VerHandle); _VerLine = FileRead(_VerHandle)} \
    #if Pos("<Version>", _VerLine) > 0 \
      #define AppVersion Copy(_VerLine, Pos("<Version>", _VerLine) + 9, Pos("</Version>", _VerLine) - Pos("<Version>", _VerLine) - 9) \
    #endif
  #expr FileClose(_VerHandle)
  #if AppVersion == ""
    #error Could not find <Version> in Directory.Build.props. Pass /DAppVersion=x.y.z instead.
  #endif
#endif

; --- Where the published three-executable layout lives -----------------------
; build-installer.ps1 passes /DPublishDir=<absolute path to the publish folder>.
; The default lets a direct compile find a publish folder beside this script.
#ifndef PublishDir
  #define PublishDir SourcePath + "\publish"
#endif

; --- Where the compiled installer is written ---------------------------------
#ifndef OutputDir
  #define OutputDir SourcePath + "\..\artifacts"
#endif

#define AppName "DevServer"
#define AppPublisher "DevServer"
#define AppExeName "DevServer.exe"

[Setup]
; A never-changing AppId is what lets an upgrade recognise a prior install and a
; user uninstall it. Do not regenerate it.
AppId={{DA1F4D4F-A1D2-45E4-B15E-9026D80C9726}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
VersionInfoVersion={#AppVersion}

; Per-user, no UAC. PrivilegesRequired=lowest keeps the whole install inside the
; user's own profile; PrivilegesRequiredOverridesAllowed is left empty so nothing
; can silently turn this into a machine-wide, elevated install.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=

; Install root: %LOCALAPPDATA%\Programs\DevServer. This is NOT the same directory
; as the user's data — see the [UninstallDelete] note at the foot of this file.
DefaultDirName={localappdata}\Programs\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto

; The language of Windows, without a question. It is asked for only where Windows speaks neither of the two.
ShowLanguageDialog=auto

; win-x64 self-contained payload → install and run in 64-bit mode on 64-bit Windows.
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

OutputDir={#OutputDir}
OutputBaseFilename={#AppName}-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayName={#AppName} {#AppVersion}
UninstallDisplayIcon={app}\{#AppExeName}

; ---------------------------------------------------------------------------
;  CODE SIGNING — disabled now, one uncomment away from live (CR-8).
;
;  Two things must be signed for a clean first run on a user's machine: the three
;  executables INSIDE the payload, and the installer this script emits.
;
;   1. The three executables are signed BEFORE they are bundled, in
;      installer\build-installer.ps1 (see the commented Sign-Payload block there).
;      They must be signed before this [Files] section copies them in, because the
;      bytes ISCC compresses are the bytes the user runs.
;
;   2. The installer itself is signed by ISCC via a named "SignTool". Uncomment the
;      directive below and register the command on the ISCC command line (or in the
;      IDE's Tools > Configure Sign Tools). $f is the file ISCC substitutes:
;
;        ISCC.exe installer\DevServer.iss ^
;          "/Sdevserver=signtool.exe sign /sha1 <THUMBPRINT> /fd sha256 ^
;            /tr http://timestamp.digicert.com /td sha256 $f"
;
;      SHA-256 digest (/fd sha256) and an RFC-3161 timestamp (/tr + /td sha256) so
;      the signature outlives the certificate. Swap the timestamp URL for your CA's
;      if you prefer. Applying a real certificate later is: buy it, uncomment the
;      next line, supply the thumbprint. No restructuring.
;
; SignTool=devserver
; SignedUninstaller=yes
; ---------------------------------------------------------------------------

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
; The compiler's own file, official since Inno Setup 6.4.1. It also turns the wizard from right to left.
Name: "arabic"; MessagesFile: "compiler:Languages\Arabic.isl"

[CustomMessages]
english.StillRunning=DevServer or one of its services is still running. Stop them in DevServer, then try again.
arabic.StillRunning=ما زال DevServer أو إحدى خدماته قيد التشغيل. أوقفها من داخل DevServer، ثم حاول مجدداً.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; The ENTIRE publish folder, recursively — this is what carries ServiceHost\ (with
; its own runtime) and Content\ along with the two root executables. If the publish
; layout is right, this line ships it whole; if it is wrong, nothing here can repair
; it, which is why the layout is proven at publish time, not here.
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
; An update started from inside DevServer runs silently and opens the new version afterwards.
Filename: "{app}\{#AppExeName}"; Flags: nowait; Check: StartedByDevServer

; ---------------------------------------------------------------------------
;  UNINSTALL — removes the program, LEAVES the user's data. Deliberate.
;
;  Everything this installer writes lives under {app}
;  (%LOCALAPPDATA%\Programs\DevServer); the uninstaller removes exactly that and
;  nothing else. The user's installed tools, databases and configuration live in a
;  DIFFERENT directory, %LOCALAPPDATA%\DevServer, which this installer never creates
;  or touches. There is intentionally no [UninstallDelete] entry for it: a package
;  the user installed and a database they filled are theirs, and the application
;  itself treats that data as the user's. Uninstalling the program must not delete
;  it. If a future "remove my data too" option is wanted, it belongs behind an
;  explicit, opt-in prompt — never as a silent side effect of uninstall.
; ---------------------------------------------------------------------------

[Code]
// DevServer's services keep running after its window closes, and they hold ServiceHost\ open.
// "--shutdown" closes the window and stops them properly, so that no database is killed to
// free a file.
function CloseDevServer(): Boolean;
var
  ExitCode: Integer;
begin
  Result := not FileExists(ExpandConstant('{app}\{#AppExeName}'));
  if not Result then
    Result := Exec(ExpandConstant('{app}\{#AppExeName}'), '--shutdown', '', SW_HIDE, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
end;

function StartedByDevServer(): Boolean;
begin
  Result := ExpandConstant('{param:RELAUNCH|0}') = '1';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if not CloseDevServer() then
  begin
    Result := CustomMessage('StillRunning');
    // The window may already be closed by now, and nothing else would bring it back.
    if StartedByDevServer() then
      Exec(ExpandConstant('{app}\{#AppExeName}'), '', '', SW_SHOWNORMAL, ewNoWait, ExitCode);
  end;
end;

// The certificate for local HTTPS must not outlive DevServer. Windows asks the user about it, so
// a silent uninstallation only destroys its key: what stays trusted can then never sign anything.
procedure RemoveLocalHttps();
var
  ExitCode: Integer;
  Arguments: String;
begin
  Arguments := '--remove-https';
  if UninstallSilent() then
    Arguments := Arguments + ' --unattended';
  if FileExists(ExpandConstant('{app}\{#AppExeName}')) then
    Exec(ExpandConstant('{app}\{#AppExeName}'), Arguments, '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

// The switch "Start DevServer when I sign in" (CR-105). An entry of another copy is not ours to remove.
procedure RemoveStartWithWindows();
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DevServer', Command) and
     (Pos(Lowercase(ExpandConstant('{app}\{#AppExeName}')), Lowercase(Command)) > 0) then
  begin
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'DevServer');
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run', 'DevServer');
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := CloseDevServer();
  if not Result then
    SuppressibleMsgBox(CustomMessage('StillRunning'), mbError, MB_OK, IDOK)
  else
  begin
    RemoveLocalHttps();
    RemoveStartWithWindows();
  end;
end;
