[Setup]
AppId={{8E9A7B2C-4D3F-4A1E-9C6B-2F5E8D1A4B7C}
AppName=HelloWorld
AppVersion=1.0.0
AppPublisher=HelloWorld
DefaultDirName={localappdata}\Programs\HelloWorld
DefaultGroupName=HelloWorld
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=output
OutputBaseFilename=HelloWorld-Windows-Setup
SetupIconFile=AppIcon.ico
UninstallDisplayIcon={app}\HelloWorld.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=force

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional options:"
Name: "startup"; Description: "Launch HelloWorld automatically when Windows starts"; GroupDescription: "Additional options:"

[Files]
Source: "publish\HelloWorld.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\HelloWorld"; Filename: "{app}\HelloWorld.exe"
Name: "{autodesktop}\HelloWorld"; Filename: "{app}\HelloWorld.exe"; Tasks: desktopicon
Name: "{userstartup}\HelloWorld"; Filename: "{app}\HelloWorld.exe"; Tasks: startup

[Run]
Filename: "{app}\HelloWorld.exe"; Description: "Launch HelloWorld"; Flags: nowait postinstall skipifsilent
