; Inno Setup 6 Script — TouchTech Lab Unified Installer (1 App, 2 Modes: Teacher OR Student)
#ifndef AppVersion
  #define AppVersion "1.1.0"
#endif

[Setup]
AppId={{7A9E44F1-6C2B-4F31-9A14-882D11B09E21}
AppName=TouchTech Lab
AppVersion={#AppVersion}
AppPublisher=TouchTechLab 2026
DefaultDirName={autopf}\TouchTechLab
DefaultGroupName=TouchTech Lab
OutputDir=..\dist\installers
OutputBaseFilename=TouchTechLab-Setup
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
; Teacher Console files (copied only when Teacher mode is selected)
Source: "..\dist\win-x64\Teacher\*"; DestDir: "{app}\Teacher"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsTeacherMode

; Student Service + Tray files (copied only when Student mode is selected)
Source: "..\dist\win-x64\StudentService\*"; DestDir: "{app}\Student\Service"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsStudentMode
Source: "..\dist\win-x64\StudentTray\*"; DestDir: "{app}\Student\Tray"; Flags: ignoreversion recursesubdirs createallsubdirs; Check: IsStudentMode

[Icons]
Name: "{autodesktop}\TouchTech Lab"; Filename: "{app}\Teacher\TouchTechLab.Teacher.exe"; Check: IsTeacherMode
Name: "{group}\TouchTech Lab"; Filename: "{app}\Teacher\TouchTechLab.Teacher.exe"; Check: IsTeacherMode

[Registry]
; Auto-start Student Tray on Windows logon (Student mode only)
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TouchTechLabStudentTray"; ValueData: """{app}\Student\Tray\TouchTechLab.Student.Tray.exe"""; Flags: uninsdeletevalue; Check: IsStudentMode

[Run]
; --- TEACHER MODE: Open LAN Firewall ports on ALL profiles (Private, Domain, Public) ---
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_TLS"""; Flags: runhidden waituntilterminated; Check: IsTeacherMode
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_Discovery"""; Flags: runhidden waituntilterminated; Check: IsTeacherMode
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""TouchTechLab_Teacher_TLS"" dir=in action=allow protocol=TCP localport=48700 profile=any"; Flags: runhidden waituntilterminated; Check: IsTeacherMode
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""TouchTechLab_Teacher_Discovery"" dir=in action=allow protocol=UDP localport=48701 profile=any"; Flags: runhidden waituntilterminated; Check: IsTeacherMode
Filename: "{app}\Teacher\TouchTechLab.Teacher.exe"; Description: "Khởi chạy TouchTech Lab Giáo viên"; Flags: nowait postinstall skipifsilent; Check: IsTeacherMode

; --- STUDENT MODE: Provision LAN link + PBKDF2 Admin Exit Password, harden & start Service ---
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Student_Discovery"""; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""TouchTechLab_Student_Discovery"" dir=in action=allow program=""{app}\Student\Service\TouchTechLab.Student.Service.exe"" profile=any"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "{app}\Student\Service\TouchTechLab.Student.Service.exe"; Parameters: "{code:GetProvisionArgs}"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "stop TouchTechLabStudentService"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "delete TouchTechLabStudentService"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "create TouchTechLabStudentService binPath= ""{app}\Student\Service\TouchTechLab.Student.Service.exe"" start= auto DisplayName= ""TouchTech Lab Student Service"""; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "failure TouchTechLabStudentService reset= 60 actions= restart/3000/restart/5000/restart/10000"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "sdset TouchTechLabStudentService D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)(A;;CCLCSWLOCRRC;;;AU)"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "sc.exe"; Parameters: "start TouchTechLabStudentService"; Flags: runhidden waituntilterminated; Check: IsStudentMode
Filename: "{app}\Student\Tray\TouchTechLab.Student.Tray.exe"; Flags: nowait postinstall skipifsilent; Check: IsStudentMode

[UninstallRun]
Filename: "sc.exe"; Parameters: "stop TouchTechLabStudentService"; Flags: runhidden waituntilterminated
Filename: "sc.exe"; Parameters: "delete TouchTechLabStudentService"; Flags: runhidden waituntilterminated
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_TLS"""; Flags: runhidden waituntilterminated
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""TouchTechLab_Teacher_Discovery"""; Flags: runhidden waituntilterminated

[Code]
var
  ModePage: TInputOptionWizardPage;
  StudentConfigPage: TInputQueryWizardPage;

function IsTeacherMode: Boolean;
begin
  Result := ModePage.SelectedValueIndex = 0;
end;

function IsStudentMode: Boolean;
begin
  Result := ModePage.SelectedValueIndex = 1;
end;

procedure InitializeWizard;
begin
  ModePage := CreateInputOptionPage(wpWelcome,
    'Chọn chế độ cài đặt TouchTech Lab',
    'Chọn vai trò của máy tính này trong phòng máy mạng LAN.',
    'Một bộ cài duy nhất hỗ trợ cả Máy Giáo viên và Máy Học sinh:',
    True, False);
  ModePage.Add('Máy Giáo viên (Quản lý toàn bộ phòng máy qua mạng LAN)');
  ModePage.Add('Máy Học sinh (Kết nối mạng LAN tới máy Giáo viên & bảo vệ mật khẩu thoát)');
  ModePage.SelectedValueIndex := 0;

  StudentConfigPage := CreateInputQueryPage(ModePage.ID,
    'Cấu hình Máy Học sinh (Kết nối theo Tên phòng)',
    'Chỉ cần nhập Tên phòng máy (giống NetSupport School). Mật khẩu mở app & thoát kiểm soát do Giáo viên cài trực tiếp trên máy Giáo viên.',
    'Tên máy mặc định tự động lấy theo tên máy Windows hiện tại (bạn có thể giữ nguyên hoặc sửa lại).');
  StudentConfigPage.Add('Tên phòng máy (ví dụ: PHONG-MAY-01):', False);
  StudentConfigPage.Add('Tên máy (mặc định tự lấy tên máy Windows):', False);
  StudentConfigPage.Add('IP Máy Giáo viên (để trống = Tự động tìm theo Tên phòng):', False);

  StudentConfigPage.Values[0] := ExpandConstant('{param:ROOM|PHONG-MAY-01}');
  StudentConfigPage.Values[1] := ExpandConstant('{param:ACCOUNT|}');
  if StudentConfigPage.Values[1] = '' then
    StudentConfigPage.Values[1] := GetComputerNameString;
  StudentConfigPage.Values[2] := ExpandConstant('{param:SERVER|}');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if PageID = StudentConfigPage.ID then
    Result := IsTeacherMode;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = StudentConfigPage.ID then
  begin
    if Trim(StudentConfigPage.Values[0]) = '' then
    begin
      MsgBox('Vui lòng nhập Tên phòng máy (ví dụ: PHONG-MAY-01).', mbError, MB_OK);
      Result := False;
      Exit;
    end;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  Exec('taskkill.exe', '/F /IM TouchTechLab.Teacher.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM TouchTechLab.Student.Tray.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

function GetProvisionArgs(Param: string): string;
var
  ServerArg: string;
  AccountArg: string;
begin
  ServerArg := Trim(StudentConfigPage.Values[2]);
  if ServerArg = '' then
    ServerArg := 'AUTO';
  AccountArg := Trim(StudentConfigPage.Values[1]);
  if AccountArg = '' then
    AccountArg := GetComputerNameString;
  Result := '--provision-student' +
    ' --room "' + Trim(StudentConfigPage.Values[0]) + '"' +
    ' --server "' + ServerArg + '"' +
    ' --port "48700"' +
    ' --student-account "' + AccountArg + '"';
end;
