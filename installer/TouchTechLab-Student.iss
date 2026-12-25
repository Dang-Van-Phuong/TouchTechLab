; Inno Setup 6 Script — TouchTech Lab Student Setup (Windows Service + Session Tray Helper)
#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

[Setup]
AppId={{8D2C64E8-91A2-4B73-9C4E-10F48B229102}
AppName=TouchTech Lab Student
AppVersion={#AppVersion}
AppPublisher=TouchTech Education Systems
DefaultDirName={autopf}\TouchTechLab\Student
DefaultGroupName=TouchTech Lab
OutputDir=..\dist\installers
OutputBaseFilename=TouchTechLab-Student-Setup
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
Source: "..\dist\win-x64\StudentService\*"; DestDir: "{app}\Service"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\dist\win-x64\StudentTray\*"; DestDir: "{app}\Tray"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; Auto-start transparent Student Tray Helper on every Windows user logon
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TouchTechLabStudentTray"; ValueData: """{app}\Tray\TouchTechLab.Student.Tray.exe"""; Flags: uninsdeletevalue

[Run]
; Install & start TouchTechLabStudentService with automatic recovery
Filename: "sc.exe"; Parameters: "stop TouchTechLabStudentService"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "delete TouchTechLabStudentService"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "create TouchTechLabStudentService binPath= ""\""{app}\Service\TouchTechLab.Student.Service.exe\"""" start= auto DisplayName= ""TouchTech Lab Student Service"""; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "failure TouchTechLabStudentService reset= 60 actions= restart/5000/restart/5000/restart/10000"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "sdset TouchTechLabStudentService D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;AU)"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "start TouchTechLabStudentService"; Flags: runhidden waituntilterminated

[UninstallRun]
Filename: "sc.exe"; Parameters: "stop TouchTechLabStudentService"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "delete TouchTechLabStudentService"; Flags: runhidden waituntilterminated

[Code]
var
  ServerPage: TInputQueryWizardPage;

procedure InitializeWizard;
begin
  ServerPage := CreateInputQueryPage(wpSelectDir,
    'Cấu hình kết nối Máy chủ TouchTech Lab Teacher',
    'Nhập thông tin phòng máy để đăng ký máy học sinh vào hệ thống mạng LAN.',
    'Các thiết lập này có thể thay đổi lại khi sửa chữa hoặc nâng cấp cài đặt.');
  ServerPage.Add('Địa chỉ IP Máy chủ Giáo viên (LAN):', False);
  ServerPage.Add('Cổng TLS (mặc định 48700):', False);
  ServerPage.Add('Mã phòng máy (ví dụ lab-01):', False);
  ServerPage.Add('Mã đăng ký phòng máy (Enrollment Token):', False);

  ServerPage.Values[0] := ExpandConstant('{param:SERVER|192.168.1.10}');
  ServerPage.Values[1] := ExpandConstant('{param:PORT|48700}');
  ServerPage.Values[2] := ExpandConstant('{param:ROOM|lab-01}');
  ServerPage.Values[3] := ExpandConstant('{param:TOKEN|TTL-LAB-ENROLL-2026}');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ConfigDir, ConfigFile, Json: string;
begin
  if CurStep = ssPostInstall then
  begin
    ConfigDir := ExpandConstant('{commonappdata}\TouchTechLab\Agent');
    ForceDirectories(ConfigDir);
    ConfigFile := ConfigDir + '\agent_config.json';
    Json := '{' + #13#10 +
            '  "DeviceId": "WIN-' + GetComputerNameString + '",' + #13#10 +
            '  "LabId": "' + ServerPage.Values[2] + '",' + #13#10 +
            '  "MachineName": "' + GetComputerNameString + '",' + #13#10 +
            '  "ServerHost": "' + ServerPage.Values[0] + '",' + #13#10 +
            '  "ServerPort": ' + ServerPage.Values[1] + ',' + #13#10 +
            '  "EnrollmentToken": "' + ServerPage.Values[3] + '"' + #13#10 +
            '}';
    SaveStringToFile(ConfigFile, Json, False);
  end;
end;
