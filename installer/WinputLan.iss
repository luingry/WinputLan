#define AppName "Winput LAN"
#ifndef AppVersion
#define AppVersion "0.1.0"
#endif
#define AppPublisher "luingry"
#define AppExeName "WinputLan.exe"

[Setup]
AppId={{B5A6F11B-0D0F-4A09-9A2C-3AE5F13C3D23}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={autopf}\Winput LAN
DefaultGroupName={#AppName}
OutputDir=..\artifacts\installer
OutputBaseFilename=WinputLan-{#AppVersion}-setup
SetupIconFile=..\assets\brand\winput-lan.ico
UninstallDisplayIcon={app}\winput-lan.ico
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
WizardStyle=modern
; Brand art for the wizard pages; Inno picks the size closest to the display scaling.
WizardImageFile=..\assets\brand\installer\wizard-164x314.bmp,..\assets\brand\installer\wizard-328x628.bmp
WizardSmallImageFile=..\assets\brand\installer\wizard-small-55x58.bmp,..\assets\brand\installer\wizard-small-110x116.bmp
SignedUninstaller=no

[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Files]
Source: "..\src\WinputLan\bin\Release\net48\WinputLan.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\WinputLan.Launcher.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\WinputLan.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\WinputLan.exe.config"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\Microsoft.Web.WebView2.Core.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\Microsoft.Web.WebView2.Wpf.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\src\WinputLan\bin\Release\net48\runtimes\*"; DestDir: "{app}\runtimes"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\assets\brand\winput-lan.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\assets\brand\icon-normalized.png"; DestDir: "{app}\assets\brand"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\Winput LAN"; Filename: "{app}\{#AppExeName}"; WorkingDir: "{app}"; IconFilename: "{app}\winput-lan.ico"

[Run]
; Replace the earlier Private-only rule, and any rule this installer created before, with one rule:
; TCP on the listen port, peers on the local subnet only, every network profile.
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Winput LAN (Private TCP)"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Winput LAN (LAN TCP)"""; Flags: runhidden waituntilterminated
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Winput LAN (LAN TCP)"" description=""Winput LAN secure peer input transport; TCP listen port, local subnet only, all profiles."" dir=in action=allow enable=yes profile=any remoteip=localsubnet protocol=TCP localport=45900 program=""{app}\WinputLan.exe"""; Flags: runhidden waituntilterminated; StatusMsg: "Creating the local-network firewall rule..."
; A sign-in task of an earlier version started the app directly. The app registers the current kind, which goes through
; WinputLan.Launcher.exe, the next time it runs as administrator.
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Winput LAN"" /F"; Flags: runhidden waituntilterminated; Check: OldStartupTaskExists
; Precompile to native code so a sign-in start does not JIT the app while every other startup program competes for the CPU.
; Best effort: if ngen is missing or fails, the app still runs with normal JIT. Reinstalls/updates replace the image.
Filename: "{code:NgenPath}"; Parameters: "install ""{app}\{#AppExeName}"" /nologo /silent"; Flags: runhidden waituntilterminated; StatusMsg: "Precompiling Winput LAN for a faster startup..."; Check: NgenAvailable
Filename: "{app}\{#AppExeName}"; Description: "Abrir Winput LAN"; Flags: nowait postinstall skipifsilent runasoriginaluser
; OTA updates run silently; reopen the app for the signed-in user (not elevated) when they finish.
Filename: "{app}\{#AppExeName}"; Flags: nowait runasoriginaluser; Check: WizardSilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Winput LAN (LAN TCP)"" program=""{app}\WinputLan.exe"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveWinputLanFirewallRule"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Winput LAN (Private TCP)"" program=""{app}\WinputLan.exe"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveWinputLanLegacyFirewallRule"
; "Iniciar com o Windows" entries (per-user Run value and the elevated logon task).
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v WinputLan /f"; Flags: runhidden; RunOnceId: "RemoveWinputLanRunValue"
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""Winput LAN"" /F"; Flags: runhidden; RunOnceId: "RemoveWinputLanStartupTask"
Filename: "{code:NgenPath}"; Parameters: "uninstall ""{app}\{#AppExeName}"" /nologo /silent"; Flags: runhidden waituntilterminated; Check: NgenAvailable; RunOnceId: "RemoveWinputLanNativeImages"

; Settings of administrator mode (see src/WinputLan/Runtime/ElevatedState.cs).
[UninstallDelete]
Type: filesandordirs; Name: "{autopf}\Winput LAN Data"

[Code]
// The Task Scheduler keeps each task as a UTF-16 XML file; without the zero bytes the text can be searched as is.
function OldStartupTaskExists(): Boolean;
var
  Raw: AnsiString;
  Text: String;
begin
  Result := LoadStringFromFile(ExpandConstant('{sys}\Tasks\Winput LAN'), Raw);
  if Result then
  begin
    Text := String(Raw);
    StringChangeEx(Text, #0, '', True);
    Result := Pos('WinputLan.Launcher.exe', Text) = 0;
  end;
end;

// The app is AnyCPU, so on a 64-bit OS it runs (and needs native images) as a 64-bit process.
function NgenPath(Param: String): String;
begin
  if IsWin64 and FileExists(ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe')) then
    Result := ExpandConstant('{win}\Microsoft.NET\Framework64\v4.0.30319\ngen.exe')
  else
    Result := ExpandConstant('{win}\Microsoft.NET\Framework\v4.0.30319\ngen.exe');
end;

function NgenAvailable(): Boolean;
begin
  Result := FileExists(NgenPath(''));
end;
