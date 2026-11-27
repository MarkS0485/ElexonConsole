[Setup]
AppId=ElexonConsole
AppName=ElexonConsole
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\ElexonConsole
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\artifacts\installer
OutputBaseFilename=ElexonConsole-{#AppVersion}-win-x64-Setup
LicenseFile=..\LICENSE
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "Spectre.Console-LICENSE.md"; DestDir: "{app}\licences"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\ElexonConsole"; Filename: "{app}\ElexonConsole.exe"; WorkingDir: "{app}"
