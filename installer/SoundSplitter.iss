#ifndef MyVersion
#define MyVersion "0.2.0"
#endif
[Setup]
AppId={{B1A5C92E-0BA8-4AF1-A7F5-4A5C946C2B12}
AppName=Sound Splitter
AppVersion={#MyVersion}
AppPublisher=Maximilian
DefaultDirName={autopf}\Sound Splitter
DefaultGroupName=Sound Splitter
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
MinVersion=10.0.17763
OutputDir=..\artifacts
OutputBaseFilename=SoundSplitter-Setup-{#MyVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\Assets\SoundSplitter.ico
UninstallDisplayIcon={app}\SoundSplitter.exe
CloseApplications=yes
RestartApplications=yes
CloseApplicationsFilter=*.exe
[Languages]
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: "desktopicon"; Description: "Desktop-Verknüpfung erstellen"; Flags: checkedonce
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Sound Splitter"; Filename: "{app}\SoundSplitter.exe"
Name: "{autodesktop}\Sound Splitter"; Filename: "{app}\SoundSplitter.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\SoundSplitter.exe"; Description: "Sound Splitter starten"; Flags: nowait postinstall skipifsilent runasoriginaluser
