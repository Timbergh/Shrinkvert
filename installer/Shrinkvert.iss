#define AppName "Shrinkvert"
#define AppUrl "https://github.com/Timbergh/Shrinkvert"

[Setup]
AppId={{6C0C3C0E-6B0B-4B57-9E0D-6D3C1B6A5F21}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Timbergh
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
DefaultDirName={localappdata}\Programs\Shrinkvert
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\Shrinkvert.App\app.ico
UninstallDisplayIcon={app}\Shrinkvert.exe
LicenseFile=..\LICENSE
OutputDir=..\artifacts
OutputBaseFilename=Shrinkvert-Setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Files]
Source: "..\artifacts\app\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\Shrinkvert"; Filename: "{app}\Shrinkvert.exe"

[Run]
Filename: "{app}\Shrinkvert.exe"; Parameters: "register"; Flags: runhidden

[UninstallRun]
Filename: "{app}\Shrinkvert.exe"; Parameters: "unregister"; Flags: runhidden; RunOnceId: "Unregister"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\Shrinkvert\ffmpeg"
Type: dirifempty; Name: "{localappdata}\Shrinkvert"
