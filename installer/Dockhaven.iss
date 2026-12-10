; Dockhaven installer. Build: ISCC.exe /DAppVersion=1.0.6 /DSourceDir="<self-contained publish folder>" /DOutDir="<output folder>" Dockhaven.iss
#ifndef AppVersion
  #define AppVersion "1.0.6"
#endif
#ifndef SourceDir
  #define SourceDir "..\publish"
#endif
#ifndef OutDir
  #define OutDir "..\installer-out"
#endif

[Setup]
AppId={{6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10}
AppName=Dockhaven
AppVersion={#AppVersion}
AppVerName=Dockhaven {#AppVersion}
AppPublisher=Abbas Abdulkareem
AppCopyright=Copyright (c) 2026 Created by Abbas Abdulkareem - IT Engineer and Vibe Coder
DefaultDirName={autopf}\Dockhaven
DefaultGroupName=Dockhaven
DisableProgramGroupPage=yes
; Settings and start at sign-in belong to the current user.
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
LicenseFile=..\LICENSE
SetupIconFile=..\Assets\Dockhaven.ico
UninstallDisplayIcon={app}\Dockhaven.exe
OutputDir={#OutDir}
OutputBaseFilename=Dockhaven-Setup-{#AppVersion}
Compression=lzma2/ultra
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
CloseApplicationsFilter=Dockhaven.exe
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "Start Dockhaven when I sign in to Windows"; GroupDescription: "Startup:"
Name: "replacetaskbar"; Description: "Replace the Windows taskbar when Dockhaven runs"; Check: HasNoDockhavenSettings

[Files]
Source: "{#SourceDir}\Dockhaven.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#SourceDir}\Dockhaven Recovery.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD_PARTY_NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "taskbar-defaults.json"; DestDir: "{localappdata}\Dockhaven"; DestName: "settings.json"; Flags: onlyifdoesntexist uninsneveruninstall; Tasks: replacetaskbar

[Icons]
Name: "{group}\Dockhaven"; Filename: "{app}\Dockhaven.exe"
Name: "{group}\Dockhaven Recovery (restore the Windows taskbar)"; Filename: "{app}\Dockhaven Recovery.exe"
Name: "{group}\Uninstall Dockhaven"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Dockhaven"; Filename: "{app}\Dockhaven.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Dockhaven.exe"; Description: "{cm:LaunchProgram,Dockhaven}"; Flags: nowait postinstall skipifsilent
Filename: "{app}\Dockhaven.exe"; Parameters: "--restart"; Flags: nowait skipifnotsilent; Check: IsDockhavenUpdate

[UninstallRun]
; Puts the Windows taskbar back before the files are removed.
Filename: "{app}\Dockhaven Recovery.exe"; Parameters: "--restore-taskbar"; Flags: runhidden skipifdoesntexist; RunOnceId: "RestoreTaskbar"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  ApprovalKey = 'Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run';

var
  OtherStartupCommand: String;
  StartupInitialized, Upgrading, StartupWasEnabled: Boolean;
  PreviousAppDir: String;

function IsDockhavenUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:DOCKHAVENUPDATE|0}') = '1';
end;

function HasNoDockhavenSettings(): Boolean;
begin
  Result := not FileExists(ExpandConstant('{localappdata}\Dockhaven\settings.json'));
end;

function StartupCommand(): String;
begin
  Result := '"' + ExpandConstant('{app}\Dockhaven.exe') + '"';
end;

function IsThisStartup(Command: String): Boolean;
begin
  Result := (CompareText(Command, StartupCommand()) = 0) or
            (CompareText(Command, StartupCommand() + ' --startup') = 0);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Command, PreviousCommand, Tasks: String;
  Approval: AnsiString;
begin
  if (CurPageID <> wpSelectTasks) or StartupInitialized then exit;
  StartupInitialized := True;
  Upgrading := RegQueryStringValue(HKCU,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{6B7D3F52-1C0E-4C8A-9D6B-5A1E2F7C9D10}_is1',
    'InstallLocation', PreviousAppDir);
  if not Upgrading then exit;
  PreviousCommand := '"' + AddBackslash(PreviousAppDir) + 'Dockhaven.exe"';
  StartupWasEnabled := RegQueryStringValue(HKCU, RunKey, 'Dockhaven', Command) and
    ((CompareText(Command, PreviousCommand) = 0) or (CompareText(Command, PreviousCommand + ' --startup') = 0));
  if RegQueryBinaryValue(HKCU, ApprovalKey, 'Dockhaven', Approval) and (Length(Approval) > 0) then
    StartupWasEnabled := StartupWasEnabled and ((Ord(Approval[1]) and 1) = 0);

  { Explicit unattended task selections take precedence over the live default. }
  Tasks := ',' + Lowercase(ExpandConstant('{param:MERGETASKS|}')) + ',';
  if (ExpandConstant('{param:TASKS|<unset>}') <> '<unset>') or
     (ExpandConstant('{param:LOADINF|}') <> '') or (Pos(',startup,', Tasks) > 0) or
     (Pos(',!startup,', Tasks) > 0) then exit;
  if StartupWasEnabled then WizardSelectTasks('startup')
  else WizardSelectTasks('!startup');
end;

procedure RemoveThisStartup();
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, RunKey, 'Dockhaven', Command) and IsThisStartup(Command) then
    RegDeleteValue(HKCU, RunKey, 'Dockhaven');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep <> ssPostInstall) or IsDockhavenUpdate() then exit;
  if Upgrading and (StartupWasEnabled = WizardIsTaskSelected('startup')) and
     (not StartupWasEnabled or (CompareText(RemoveBackslashUnlessRoot(PreviousAppDir), ExpandConstant('{app}')) = 0)) then exit;
  if WizardIsTaskSelected('startup') then begin
    if RegWriteStringValue(HKCU, RunKey, 'Dockhaven', StartupCommand()) then
      RegDeleteValue(HKCU, ApprovalKey, 'Dockhaven');
  end else
    RemoveThisStartup();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
begin
  if CurUninstallStep = usUninstall then begin
    if RegQueryStringValue(HKCU, RunKey, 'Dockhaven', Command) then begin
      if IsThisStartup(Command) then RemoveThisStartup()
      else OtherStartupCommand := Command;
    end;
  end else if (CurUninstallStep = usPostUninstall) and
    (OtherStartupCommand <> '') and not RegValueExists(HKCU, RunKey, 'Dockhaven') then
    { Upgrades can retain the old uninstaller's unconditional registry deletion. }
    RegWriteStringValue(HKCU, RunKey, 'Dockhaven', OtherStartupCommand);
end;
