#define AppName "PrintFlow HD"
#ifndef AppVersion
  #define AppVersion "0.7.0"
#endif
[Setup]
AppId={{C8DAAE80-F52C-4E4E-91DC-123DC282A3AD}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=PrintFlow HD
AppPublisherURL=https://github.com/tiago9643-lab/PrintFlow-HD
AppUpdatesURL=https://github.com/tiago9643-lab/PrintFlow-HD/releases
DefaultDirName={localappdata}\Programs\PrintFlow HD
DefaultGroupName=PrintFlow HD
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
UsePreviousAppDir=yes
OutputDir=dist
OutputBaseFilename=PrintFlow-HD-Setup-{#AppVersion}
SetupIconFile=assets\PrintFlowHD.ico
UninstallDisplayIcon={app}\PrintFlowHD.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
AppMutex=Local\PrintFlowHD-App-mutex
CloseApplications=no
RestartApplications=no
MinVersion=10.0
[Languages]
Name: "brazilianportuguese"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; Flags: checkedonce
[Files]
Source: "build\PrintFlowHD.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "LEIA-ME.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "build\PrintFlowChromeBridge.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "ChromeNativeHost.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "ChromeExtension\*"; DestDir: "{app}\ChromeExtension"; Flags: ignoreversion recursesubdirs createallsubdirs
[Registry]
Root: HKCU; Subkey: "Software\Google\Chrome\NativeMessagingHosts\com.printflow.hd.bridge"; ValueType: string; ValueName: ""; ValueData: "{app}\ChromeNativeHost.json"; Flags: uninsdeletevalue uninsdeletekeyifempty
[Icons]
Name: "{autoprograms}\PrintFlow HD"; Filename: "{app}\PrintFlowHD.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\PrintFlow HD"; Filename: "{app}\PrintFlowHD.exe"; Tasks: desktopicon; WorkingDir: "{app}"
[Run]
Filename: "{app}\PrintFlowHD.exe"; Description: "Abrir PrintFlow HD"; Flags: nowait postinstall skipifsilent; Check: NotUpdating
Filename: "{app}\PrintFlowHD.exe"; Parameters: "{code:ResumeArgs}"; Flags: nowait; Check: Updating
[UninstallRun]
Filename: "{app}\PrintFlowHD.exe"; Parameters: "--restore-print-defaults"; RunOnceId: "RestorePrintDefaults"; Flags: waituntilterminated
[Code]
function Updating: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;
function NotUpdating: Boolean;
begin
  Result := not Updating;
end;
function ResumeArgs(Param: String): String;
begin
  if ExpandConstant('{param:RESUME|0}') = '1' then
    Result := '--resume-server'
  else
    Result := '';
end;
