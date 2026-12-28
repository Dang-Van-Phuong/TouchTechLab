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
    'Cấu hình Máy Học sinh & Mật khẩu thoát kiểm soát',
    'Chỉ cần nhập Tên phòng máy (giống NetSupport School) để tự động kết nối máy Giáo viên trong mạng LAN.',
    'Khi học sinh muốn thoát khỏi chế độ kiểm soát, bắt buộc phải nhập đúng mật khẩu quản trị.');
  StudentConfigPage.Add('Tên phòng máy (ví dụ: PHONG-MAY-01):', False);
  StudentConfigPage.Add('Tên tài khoản / Tên máy Học sinh:', False);
  StudentConfigPage.Add('Mật khẩu thoát kiểm soát (Admin):', True);
  StudentConfigPage.Add('Xác nhận mật khẩu thoát kiểm soát:', True);
  StudentConfigPage.Add('IP Máy Giáo viên (để trống = Tự động tìm theo Tên phòng):', False);

  StudentConfigPage.Values[0] := ExpandConstant('{param:ROOM|PHONG-MAY-01}');
  StudentConfigPage.Values[1] := ExpandConstant('{param:ACCOUNT|}');
  if StudentConfigPage.Values[1] = '' then
    StudentConfigPage.Values[1] := GetComputerNameString;
  StudentConfigPage.Values[4] := ExpandConstant('{param:SERVER|}');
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
    if Trim(StudentConfigPage.Values[1]) = '' then
    begin
      MsgBox('Vui lòng nhập tên tài khoản / tên máy học sinh.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
    if Length(StudentConfigPage.Values[2]) < 4 then
    begin
      MsgBox('Mật khẩu thoát kiểm soát phải có ít nhất 4 ký tự.', mbError, MB_OK);
      Result := False;
      Exit;
    end;
    if StudentConfigPage.Values[2] <> StudentConfigPage.Values[3] then
    begin
      MsgBox('Mật khẩu xác nhận không khớp. Vui lòng nhập lại.', mbError, MB_OK);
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
begin
  ServerArg := Trim(StudentConfigPage.Values[4]);
  if ServerArg = '' then
    ServerArg := 'AUTO';
  Result := '--provision-student' +
    ' --room "' + Trim(StudentConfigPage.Values[0]) + '"' +
    ' --server "' + ServerArg + '"' +
    ' --port "48700"' +
    ' --student-account "' + Trim(StudentConfigPage.Values[1]) + '"' +
    ' --exit-password "' + StudentConfigPage.Values[2] + '"';
end;
