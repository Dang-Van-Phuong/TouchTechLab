; Inno Setup 6 Script — TouchTech Lab Teacher Setup (Self-Contained Windows x64)
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{8D2C64E8-91A2-4B73-9C4E-10F48B229101}
AppName=TouchTech Lab Teacher
AppVersion={#AppVersion}
AppPublisher=TouchTech Education Systems
DefaultDirName={autopf}\TouchTechLab\Teacher
DefaultGroupName=TouchTech Lab
OutputDir=..\dist\installers
OutputBaseFilename=TouchTechLab-Teacher-Setup
Compression=lzma2/ultra64
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
DisableProgramGroupPage=yes
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "..\dist\win-x64\Teacher\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\TouchTech Lab Teacher"; Filename: "{app}\TouchTechLab.Teacher.exe"
Name: "{autodesktop}\TouchTech Lab Teacher"; Filename: "{app}\TouchTechLab.Teacher.exe"

[Run]
; Allow LAN-only inbound TLS & UDP Discovery for TouchTech Lab Teacher (never disables Windows Firewall)
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""TouchTechLab_Teacher_TLS"" dir=in action=allow protocol=TCP localport=48700 profile=private,domain enable=yes"; Flags: runhidden waituntilterminated
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""TouchTechLab_Teacher_Discovery"" dir=in action=allow protocol=UDP localport=48701 profile=private,domain enable=yes"; Flags: runhidden waituntilterminated
Filename: "{app}\TouchTechLab.Teacher.exe"; Description: "Khởi chạy TouchTech Lab Teacher ngay bây giờ"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_TLS"""; Flags: runhidden waituntilterminated
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_Discovery"""; Flags: runhidden waituntilterminated
