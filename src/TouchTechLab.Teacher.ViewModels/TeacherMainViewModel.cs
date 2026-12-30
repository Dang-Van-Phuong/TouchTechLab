using System.Collections.ObjectModel;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Security;
using TouchTechLab.Server;

namespace TouchTechLab.Teacher.ViewModels;

public sealed partial class NavigationItemViewModel : ObservableObject
{
    public NavigationSection Section { get; init; }
    public string Title { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;

    [ObservableProperty] private bool _isActive;
}

public sealed class NavigationGroupViewModel
{
    public string GroupTitle { get; init; } = string.Empty;
    public ObservableCollection<NavigationItemViewModel> Items { get; } = new();
}

public sealed partial class StudentMachineItemViewModel : ObservableObject
{
    public string DeviceId { get; init; } = string.Empty;

    [ObservableProperty] private string _machineName = string.Empty;
    [ObservableProperty] private string _ipAddress = string.Empty;
    [ObservableProperty] private string _loggedInUser = string.Empty;
    [ObservableProperty] private string _operatingSystem = string.Empty;
    [ObservableProperty] private double _cpuUsagePercent;
    [ObservableProperty] private string _ramSummary = "-";
    [ObservableProperty] private string _driveCSummary = "-";
    [ObservableProperty] private string _driveDSummary = "-";
    [ObservableProperty] private string _activeApp = "-";
    [ObservableProperty] private string _activeWebsite = "-";
    [ObservableProperty] private MachineStatus _status;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isRemoteControlled;
    [ObservableProperty] private int _floorX;
    [ObservableProperty] private int _floorY;
    [ObservableProperty] private string _deepFreezeLabel = "Không cài";
    [ObservableProperty] private byte[]? _latestThumbnailBytes;

    public string StatusDisplay => IsRemoteControlled
        ? "Điều khiển từ xa"
        : Status switch
        {
            MachineStatus.Online => "Trực tuyến",
            MachineStatus.Locked => "Đang khóa",
            MachineStatus.Updating => "Đang cập nhật",
            MachineStatus.Revoked => "Đã thu hồi",
            _ => "Ngoại tuyến"
        };

    public void UpdateFrom(StudentDevice device)
    {
        MachineName = device.MachineName;
        IpAddress = device.IpAddress;
        Status = device.Status;
        FloorX = device.FloorX;
        FloorY = device.FloorY;

        if (device.LatestTelemetry is { } t)
        {
            LoggedInUser = string.IsNullOrWhiteSpace(t.LoggedInUser) ? "Chưa đăng nhập" : t.LoggedInUser;
            OperatingSystem = t.OperatingSystem;
            CpuUsagePercent = t.CpuUsagePercent;
            RamSummary = $"{t.RamUsedMb / 1024.0:0.0} / {t.RamTotalMb / 1024.0:0.0} GB";
            DriveCSummary = t.DriveC is null ? "-" : $"{t.DriveC.FreeBytes / (1024.0 * 1024 * 1024):0.0} GB trống ({t.DriveC.UsedPercent:0}%)";
            DriveDSummary = t.DriveD is null ? "-" : $"{t.DriveD.FreeBytes / (1024.0 * 1024 * 1024):0.0} GB trống ({t.DriveD.UsedPercent:0}%)";
            ActiveApp = string.IsNullOrWhiteSpace(t.ActiveProcessName) ? "Màn hình nền" : t.ActiveProcessName;
            ActiveWebsite = string.IsNullOrWhiteSpace(t.ActiveWebsite) ? "-" : t.ActiveWebsite;
            DeepFreezeLabel = t.DeepFreezeState switch
            {
                DeepFreezeState.Frozen => "Đóng băng (Frozen)",
                DeepFreezeState.Thawed => "Mở băng (Thawed)",
                DeepFreezeState.Unknown => "Không rõ",
                _ => "Không cài"
            };
        }
        OnPropertyChanged(nameof(StatusDisplay));
    }
}

/// <summary>
/// Primary MVVM ViewModel for TouchTech Lab Teacher Console covering all 19 navigation sections,
/// grouped sidebar, collapsible Inspector Panel, 5 KPI Dashboard stats, 16:9 live thumbnail scaling,
/// right-click actions, permission gating, and Light/Dark themes.
/// </summary>
public sealed partial class TeacherMainViewModel : ObservableObject
{
    private readonly TeacherServer _server;
    private readonly Action<Action> _uiDispatch;

    [ObservableProperty] private AuthenticatedSession? _currentSession;
    [ObservableProperty] private bool _isDarkMode;
    [ObservableProperty] private bool _isSidebarCollapsed;
    [ObservableProperty] private bool _isInspectorOpen;
    [ObservableProperty] private string _activeInspectorTab = "DeviceInfo";
    [ObservableProperty] private StudentMachineItemViewModel? _selectedMachine;
    [ObservableProperty] private double _thumbnailCardWidth = 264;
    [ObservableProperty] private NavigationSection _activeSection = NavigationSection.Overview;
    [ObservableProperty] private string _activeSectionTitle = "Tổng quan phòng máy";
    [ObservableProperty] private ScreenViewMode _viewMode = ScreenViewMode.Grid;
    [ObservableProperty] private LabRoom? _selectedLab;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _statusBanner = "Hệ thống TouchTech Lab sẵn sàng — Kết nối LAN TLS 1.3.";
    [ObservableProperty] private MultiControlSessionState _multiControlState = MultiControlSessionState.Idle;
    [ObservableProperty] private bool _isBroadcasting;

    // 5 Dashboard KPI Counters
    [ObservableProperty] private int _totalMachinesCount;
    [ObservableProperty] private int _onlineCount;
    [ObservableProperty] private int _lockedCount;
    [ObservableProperty] private int _offlineCount;
    [ObservableProperty] private int _helpRequestsPendingCount;
    [ObservableProperty] private int _selectedCount;

    // Policy editor properties (bound directly to real TeacherServer commands)
    [ObservableProperty] private InternetPolicyMode _internetMode = InternetPolicyMode.AllowAll;
    [ObservableProperty] private string _websiteListText = "edu.vn\nwikipedia.org";
    [ObservableProperty] private ApplicationPolicyMode _appPolicyMode = ApplicationPolicyMode.AllowAll;
    [ObservableProperty] private string _appListText = "steam\nrobloxplayerbeta";
    [ObservableProperty] private bool _blockPortableApps = true;
    [ObservableProperty] private DriveInstallRestrictionMode _driveBlockMode = DriveInstallRestrictionMode.BlockBothCAndD;
    [ObservableProperty] private PolicyEnforcementMode _driveEnforcementMode = PolicyEnforcementMode.AuditOnly;
    [ObservableProperty] private string _installExceptionsText = @"C:\Tools\DevCpp\*";
    [ObservableProperty] private WallpaperFitStyle _wallpaperFitStyle = WallpaperFitStyle.Fill;
    [ObservableProperty] private bool _lockWallpaperChanges = true;
    [ObservableProperty] private string _selectedWallpaperPath = string.Empty;
    [ObservableProperty] private string _browserHomepageUrl = "https://lms.truonghoc.edu.vn";
    [ObservableProperty] private string _browserStartupUrlsText = "https://lms.truonghoc.edu.vn";
    [ObservableProperty] private bool _browserAutoOpenLogon;
    [ObservableProperty] private bool _lockBrowserSettings = true;
    [ObservableProperty] private bool _blockUsbStorage;
    [ObservableProperty] private bool _blockUsbCopy;
    [ObservableProperty] private bool _blockPrinters;
    [ObservableProperty] private bool _blockWebcam;
    [ObservableProperty] private bool _muteAudio;
    [ObservableProperty] private string _announcementText = string.Empty;
    [ObservableProperty] private string _quickOpenTarget = "https://";
    [ObservableProperty] private string _newLabName = string.Empty;
    [ObservableProperty] private string _newLabBuilding = string.Empty;
    [ObservableProperty] private string _recoveryDeviceId = string.Empty;
    [ObservableProperty] private string _recoveryChallengeNonce = string.Empty;
    [ObservableProperty] private string _generatedRecoveryCode = string.Empty;
    [ObservableProperty] private string _multiControlRequiredApp = string.Empty;

    // Drive Freeze (Đóng băng ổ C / D)
    [ObservableProperty] private DriveFreezeMode _driveFreezeMode = DriveFreezeMode.FreezeC;
    [ObservableProperty] private DriveFreezeBackend _driveFreezeBackend = DriveFreezeBackend.UnifiedWriteFilter;
    [ObservableProperty] private string _driveFreezeExclusionsText = "C:\\ProgramData\\TouchTechLab\\Agent\nD:\\BaiTap";
    [ObservableProperty] private int _driveFreezeOverlayMb = 2048;

    // Tamper Protection (Chống tắt ứng dụng / Task Manager)
    [ObservableProperty] private bool _tamperProtectionEnabled = true;
    [ObservableProperty] private bool _tamperBlockTaskManager = true;
    [ObservableProperty] private bool _tamperProtectServiceStop = true;
    [ObservableProperty] private bool _tamperAutoRelaunchTray = true;

    // Remote Control & Multi-Control source
    [ObservableProperty] private bool _lockStudentMouseDuringRemoteControl = true;
    [ObservableProperty] private string _multiControlSourceMode = "Teacher";

    // File Send / Linked Collection Folder
    [ObservableProperty] private string _sendFileDestination = "Desktop"; // Desktop | Documents | LinkedServerFolder
    [ObservableProperty] private string _linkedFolderName = "BaiTap_LienKet";

    // Quick Open (App & Web + Note)
    [ObservableProperty] private string _quickOpenAppTarget = "notepad.exe";
    [ObservableProperty] private string _quickOpenWebUrl = "https://";
    [ObservableProperty] private string _quickOpenNote = string.Empty;

    // Auto-Update (Teacher Console + Bulk Student Agents)
    [ObservableProperty] private string _currentAppVersion = "2.2.0";
    [ObservableProperty] private string _lastCreatedSharedFolderPath = @"D:\TouchTechLab_Shared\BaiTap_Chung";
    [ObservableProperty] private string _currentTeacherEmail = string.Empty;
    [ObservableProperty] private string _currentSchoolName = string.Empty;
    [ObservableProperty] private string _currentProvince = string.Empty;
    [ObservableProperty] private string _googleOAuthClientId = string.Empty;
    [ObservableProperty] private string _googleOAuthClientSecret = string.Empty;
    [ObservableProperty] private string _cloudRegistryUrl = string.Empty;
    [ObservableProperty] private UserAccount? _selectedRegisteredTeacher;
    [ObservableProperty] private int _totalRegisteredTeachersCount;
    [ObservableProperty] private int _activeTeacherRoomsCount;
    [ObservableProperty] private int _distinctSchoolsCount;
    [ObservableProperty] private string? _broadcastSourceStudentDeviceId;
    [ObservableProperty] private string _teacherRoomName = "PHONG-MAY-01";
    [ObservableProperty] private string _roomSaveFeedback = string.Empty;

    // Lesson Countdown Timer (strictly teaching timer — NEVER auto-unlocks student machines)
    [ObservableProperty] private int _lessonTimerSecondsRemaining = 45 * 60;
    [ObservableProperty] private bool _isLessonTimerRunning;
    public string LessonTimerDisplay => $"{LessonTimerSecondsRemaining / 60:00}:{LessonTimerSecondsRemaining % 60:00}";
    public string LessonTimerActionLabel => IsLessonTimerRunning ? "Tạm dừng" : "Tiếp tục giờ";

    // Tutor & Connectivity Gateway Configuration
    [ObservableProperty] private string _tutorDisplayName = "Giáo viên phụ trách";
    [ObservableProperty] private string _lessonTitle = "Thực hành Tin học — Phòng LAB-01";
    [ObservableProperty] private string _lessonObjectives = "Nắm vững kiến thức trọng tâm và hoàn thành bài thực hành đúng thời gian.";
    [ObservableProperty] private string _roomSecurityKey = "TTL-LAB-ENROLL-2026";
    [ObservableProperty] private string _directLanPort = "48700";
    [ObservableProperty] private bool _enableInternetGateway;
    [ObservableProperty] private string _gatewayHost = "127.0.0.1";
    [ObservableProperty] private string _gatewayPort = "5057";
    [ObservableProperty] private string _broadcastFps = "10";

    // Student Toolbar Toggle & Floor Plan Designer
    [ObservableProperty] private bool _isStudentToolbarEnabled;
    public string StudentToolbarButtonLabel => IsStudentToolbarEnabled ? "Toolbar HS: Bật" : "Toolbar HS: Ẩn";
    [ObservableProperty] private bool _isFloorPlanEditMode;

    // Interactive Blocked Websites & Blocked Apps lists
    [ObservableProperty] private string _newBlockedWebsite = string.Empty;
    [ObservableProperty] private string? _selectedBlockedWebsite;
    public ObservableCollection<string> BlockedWebsites { get; } = new() { "facebook.com", "tiktok.com", "poki.com", "y8.com", "youtube.com" };

    [ObservableProperty] private string _newBlockedApp = string.Empty;
    [ObservableProperty] private string? _selectedBlockedApp;
    public ObservableCollection<string> BlockedApps { get; } = new() { "steam", "roblox", "discord", "garena" };

    [ObservableProperty] private bool _broadcastGameToStudents = true;
    [ObservableProperty] private bool _gameAudienceAllOnline = true;
    [ObservableProperty] private string _randomGameWinner = string.Empty;
    [ObservableProperty] private string _updateFeedUrl = "https://github.com/Dang-Van-Phuong/TouchTechLab/releases/latest/download/update-manifest.json";

    // Exam Paper PDF Builder (Đề thi Tin học chuẩn A4)
    [ObservableProperty] private string _examOrgLine1 = "SỞ GIÁO DỤC VÀ ĐÀO TẠO";
    [ObservableProperty] private string _examOrgLine2 = "TỈNH AN GIANG";
    [ObservableProperty] private string _examPaperType = "ĐỀ THI CHÍNH THỨC";
    [ObservableProperty] private string _examTitleLine1 = "KỲ THI CHỌN HỌC SINH GIỎI CẤP TỈNH THPT";
    [ObservableProperty] private string _examTitleLine2 = "NĂM HỌC 2025 – 2026";
    [ObservableProperty] private string _examSubject = "TIN HỌC";
    [ObservableProperty] private string _examDuration = "180 phút (không kể thời gian giao đề)";
    [ObservableProperty] private string _examDate = "13/3/2026";
    [ObservableProperty] private string _examPageNote = "(Đề thi có 03 trang, gồm 03 bài)";
    [ObservableProperty] private string _examGeneralNotes = "Dấu * được thay thế bởi PAS hoặc CPP hoặc PY tương ứng với ngôn ngữ lập trình Pascal hoặc C++ hoặc Python.\nMỗi bài gồm nhiều subtask, mỗi subtask bao gồm nhiều test đơn, điểm của thí sinh được tính theo từng test đơn.";
    [ObservableProperty] private ExamPaperProblemViewModel? _selectedExamProblem;
    public ObservableCollection<ExamPaperProblemViewModel> ExamProblems { get; } = new()
    {
        new ExamPaperProblemViewModel
        {
            Index = 1, Title = "BIẾN ĐỔI", SubmitFile = "BIENDOI.*", InputFile = "BIENDOI.INP", OutputFile = "BIENDOI.OUT",
            TimeLimit = "1 giây", MemoryLimit = "1024 MB", Points = "6",
            Statement = "Cho dãy số nguyên A gồm N phần tử A1, A2, ..., AN.\nYêu cầu: Thực hiện biến đổi dãy A theo các yêu cầu sau:"
        },
        new ExamPaperProblemViewModel
        {
            Index = 2, Title = "SỐ ĐẸP", SubmitFile = "SODEP.*", InputFile = "SODEP.INP", OutputFile = "SODEP.OUT",
            TimeLimit = "1 giây", MemoryLimit = "1024 MB", Points = "7",
            Statement = "Một số nguyên dương được gọi là số đẹp nếu thỏa mãn điều kiện cho trước.\nYêu cầu: Đếm số lượng số đẹp trong đoạn [L, R]."
        },
        new ExamPaperProblemViewModel
        {
            Index = 3, Title = "DÃY CON", SubmitFile = "DAYCON.*", InputFile = "DAYCON.INP", OutputFile = "DAYCON.OUT",
            TimeLimit = "1 giây", MemoryLimit = "1024 MB", Points = "7",
            Statement = "Cho dãy số nguyên gồm N phần tử.\nYêu cầu: Tìm dãy con liên tiếp có tổng lớn nhất thỏa mãn điều kiện."
        }
    };
    [ObservableProperty] private bool _autoCheckUpdatesOnStartup = true;
    [ObservableProperty] private bool _hasUpdateAvailable;
    [ObservableProperty] private string _availableUpdateVersion = string.Empty;
    [ObservableProperty] private string _availableUpdateNotes = string.Empty;
    [ObservableProperty] private string _updateStatusMessage = "Chưa kiểm tra cập nhật.";
    [ObservableProperty] private int _updateProgressPercent;
    [ObservableProperty] private bool _isUpdating;
    [ObservableProperty] private string _sendFilePath = string.Empty;
    private UpdateFeedManifest? _latestManifest;

    public event Action<string>? TeacherUpdaterScriptReady;

    public bool IsMonitorWorkspaceActive => ActiveSection is
        NavigationSection.Overview or
        NavigationSection.Labs or
        NavigationSection.Monitoring or
        NavigationSection.RemoteControl or
        NavigationSection.MultiControl or
        NavigationSection.Broadcast;

    public string ServerCertThumbprintShort => _server.ServerCertThumbprint.Length > 16
        ? _server.ServerCertThumbprint[..16] + "..."
        : _server.ServerCertThumbprint;

    public double SidebarWidth => IsSidebarCollapsed ? 68 : 232;
    public double ThumbnailImageHeight => Math.Round((ThumbnailCardWidth - 24) * 9.0 / 16.0);
    public string ConnectionSummary => _server.IsRunning
        ? $"LAN TLS · Cổng {_server.BoundPort} · {_server.ConnectedCount} kết nối"
        : "Máy chủ tạm dừng";
    public string CurrentUserDisplay => CurrentSession is null
        ? "Chưa đăng nhập"
        : $"{CurrentSession.DisplayName} ({CurrentSession.Role})";

    // Permission + live-state aware toolbar enabling
    public bool CanLockUnlock => RbacPolicy.HasPermission(CurrentSession, Permission.LockUnlock);
    public bool CanMultiControl => RbacPolicy.HasPermission(CurrentSession, Permission.MultiControl);
    public bool CanBroadcast => RbacPolicy.HasPermission(CurrentSession, Permission.Broadcast);
    public bool CanPowerControl => RbacPolicy.HasPermission(CurrentSession, Permission.PowerControl);
    public bool CanManageDriveFreeze => RbacPolicy.HasPermission(CurrentSession, Permission.ManageDriveFreeze);
    public bool CanManageTamperProtection => RbacPolicy.HasPermission(CurrentSession, Permission.ManageTamperProtection);
    public bool HasSelectedMachines => SelectedCount > 0 || TotalMachinesCount > 0;
    public bool CanExecuteLockAction => CanLockUnlock && (SelectedCount > 0 || OnlineCount > 0 || LockedCount > 0);
    public bool CanExecuteEmergencyStop => CanMultiControl && MultiControlState is MultiControlSessionState.Running or MultiControlSessionState.Paused;
    public bool CanExecutePowerAction => CanPowerControl && TotalMachinesCount > 0;

    public bool IsSuperAdmin => CurrentSession?.Role == UserRole.SuperAdmin;
    public string TeacherSchoolSummary
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(CurrentSchoolName) && !string.IsNullOrWhiteSpace(CurrentProvince))
                return $"{CurrentSchoolName} • {CurrentProvince}";
            if (!string.IsNullOrWhiteSpace(CurrentSchoolName))
                return CurrentSchoolName;
            if (!string.IsNullOrWhiteSpace(CurrentProvince))
                return CurrentProvince;
            return "Bấm để cập nhật Trường & Tỉnh/Thành";
        }
    }

    public ObservableCollection<NavigationItemViewModel> NavigationItems { get; } = new();
    public ObservableCollection<NavigationGroupViewModel> NavigationGroups { get; } = new();
    public ObservableCollection<LabRoom> Labs { get; } = new();
    public ObservableCollection<StudentMachineItemViewModel> Machines { get; } = new();
    public ObservableCollection<LabModeProfile> LabModes { get; } = new();
    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = new();
    public ObservableCollection<HelpRequest> HelpRequests { get; } = new();
    public ObservableCollection<ChatMessage> ChatMessages { get; } = new();
    public ObservableCollection<WallpaperLibraryItem> Wallpapers { get; } = new();
    public ObservableCollection<ApprovedSoftwarePackage> ApprovedPackages { get; } = new();
    public ObservableCollection<CommandExecutionResult> LastCommandResults { get; } = new();
    public ObservableCollection<UserAccount> RegisteredTeachers { get; } = new();

    public TeacherServer Server => _server;

    public TeacherMainViewModel(TeacherServer server, Action<Action>? uiDispatch = null)
    {
        _server = server;
        _uiDispatch = uiDispatch ?? (a => a());
        _teacherRoomName = _server.RoomName;

        BuildNavigationItems();
        WireServerEvents();
        LoadGoogleAuthSettingsAndProfile();
        RefreshAllData();
        ReloadRegisteredTeachersFromDb();
    }

    partial void OnCurrentSchoolNameChanged(string value) => OnPropertyChanged(nameof(TeacherSchoolSummary));
    partial void OnCurrentProvinceChanged(string value) => OnPropertyChanged(nameof(TeacherSchoolSummary));
    partial void OnIsSidebarCollapsedChanged(bool value) => OnPropertyChanged(nameof(SidebarWidth));
    partial void OnThumbnailCardWidthChanged(double value) => OnPropertyChanged(nameof(ThumbnailImageHeight));
    partial void OnMultiControlStateChanged(MultiControlSessionState value) => OnPropertyChanged(nameof(CanExecuteEmergencyStop));
    partial void OnLessonTimerSecondsRemainingChanged(int value) => OnPropertyChanged(nameof(LessonTimerDisplay));
    partial void OnIsLessonTimerRunningChanged(bool value) => OnPropertyChanged(nameof(LessonTimerActionLabel));
    partial void OnIsStudentToolbarEnabledChanged(bool value) => OnPropertyChanged(nameof(StudentToolbarButtonLabel));
    partial void OnCurrentSessionChanged(AuthenticatedSession? value)
    {
        OnPropertyChanged(nameof(CurrentUserDisplay));
        OnPropertyChanged(nameof(IsSuperAdmin));
        OnPropertyChanged(nameof(CanLockUnlock));
        OnPropertyChanged(nameof(CanMultiControl));
        OnPropertyChanged(nameof(CanBroadcast));
        OnPropertyChanged(nameof(CanPowerControl));
        OnPropertyChanged(nameof(CanManageDriveFreeze));
        OnPropertyChanged(nameof(CanManageTamperProtection));
        OnPropertyChanged(nameof(CanExecuteLockAction));
        OnPropertyChanged(nameof(CanExecuteEmergencyStop));
        OnPropertyChanged(nameof(CanExecutePowerAction));
    }
    partial void OnSelectedLabChanged(LabRoom? value) => RefreshMachines();

    private void BuildNavigationItems()
    {
        NavigationItems.Clear();
        NavigationGroups.Clear();

        // Grouped navigation using Segoe Fluent / MDL2 vector icon glyphs
        (string Group, (NavigationSection Section, string Title, string Glyph)[] Items)[] groups =
        {
            ("Giám sát & Điều hành", new[]
            {
                (NavigationSection.Overview, "Giám sát & Điều khiển", "\uE7F4"),
                (NavigationSection.MultiControl, "Đồng bộ thao tác", "\uE945")
            }),
            ("Chính sách & Bảo mật", new[]
            {
                (NavigationSection.Internet, "Internet", "\uE774"),
                (NavigationSection.Applications, "Ứng dụng", "\uE74C"),
                (NavigationSection.SoftwareDeployment, "Cài đặt phần mềm", "\uE896")
            }),
            ("Cấu hình thiết bị", new[]
            {
                (NavigationSection.Wallpaper, "Hình nền", "\uEB9F"),
                (NavigationSection.Browser, "Trình duyệt", "\uE774"),
                (NavigationSection.Devices, "Thiết bị", "\uE88E")
            }),
            ("Giảng dạy & Tương tác", new[]
            {
                (NavigationSection.Files, "Gửi và thu bài", "\uE8B7"),
                (NavigationSection.Communication, "Giao tiếp", "\uE8BD"),
                (NavigationSection.Exams, "Kiểm tra", "\uE7C3"),
                (NavigationSection.RandomPicker, "Random học sinh", "\uE8B1"),
                (NavigationSection.Whiteboard, "Bảng trắng", "\uE70F")
            }),
            ("Quản trị hệ thống", new[]
            {
                (NavigationSection.AuditLogs, "Nhật ký", "\uE81C"),
                (NavigationSection.Administration, "Quản trị", "\uEA18"),
                (NavigationSection.Updates, "Cập nhật", "\uE895"),
                (NavigationSection.Settings, "Cài đặt", "\uE713"),
                (NavigationSection.UserGuide, "Hướng dẫn sử dụng", "\uE897")
            })
        };

        foreach (var (groupTitle, items) in groups)
        {
            var g = new NavigationGroupViewModel { GroupTitle = groupTitle };
            foreach (var (section, title, glyph) in items)
            {
                var vm = new NavigationItemViewModel
                {
                    Section = section,
                    Title = title,
                    IconGlyph = glyph,
                    Category = groupTitle,
                    IsActive = section == ActiveSection
                };
                NavigationItems.Add(vm);
                g.Items.Add(vm);
            }
            NavigationGroups.Add(g);
        }
    }

    private void WireServerEvents()
    {
        _server.DeviceUpdated += dev => _uiDispatch(() =>
        {
            UpsertMachineVm(dev);
            OnPropertyChanged(nameof(ConnectionSummary));
        });
        _server.ScreenFrameReceived += frame =>
        {
            if (string.IsNullOrEmpty(frame.ImageBase64)) return;
            byte[] decoded;
            try { decoded = Convert.FromBase64String(frame.ImageBase64); }
            catch { return; }

            _uiDispatch(() =>
            {
                var vm = Machines.FirstOrDefault(m => m.DeviceId == frame.DeviceId);
                if (vm is not null) vm.LatestThumbnailBytes = decoded;
            });
        };
        _server.ChatMessageReceived += msg => _uiDispatch(() => ChatMessages.Add(msg));
        _server.HelpRequestReceived += req => _uiDispatch(() =>
        {
            HelpRequests.Insert(0, req);
            HelpRequestsPendingCount = HelpRequests.Count(h => !h.IsResolved);
            StatusBanner = $"Yêu cầu trợ giúp từ {req.MachineName} ({req.StudentName}): {req.Message}";
        });
        _server.MultiControl.StateChanged += (st, _) => _uiDispatch(() => MultiControlState = st);
    }

    public bool Login(string username, string password)
    {
        var session = _server.Database.AuthenticateUser(username, password);
        if (session is null)
        {
            StatusBanner = "Đăng nhập thất bại: sai tên tài khoản hoặc mật khẩu.";
            return false;
        }
        CurrentSession = session;
        StatusBanner = $"Đã đăng nhập: {session.DisplayName} ({session.Role}).";
        RefreshAllData();
        return true;
    }

    public void RefreshAllData()
    {
        Labs.Clear();
        foreach (var l in _server.Database.GetLabs()) Labs.Add(l);
        SelectedLab ??= Labs.FirstOrDefault();

        LabModes.Clear();
        foreach (var m in _server.Database.GetLabModeProfiles()) LabModes.Add(m);

        Wallpapers.Clear();
        foreach (var w in _server.Database.GetWallpapers()) Wallpapers.Add(w);

        ApprovedPackages.Clear();
        foreach (var p in _server.Database.GetApprovedPackages()) ApprovedPackages.Add(p);

        RefreshMachines();
        RefreshAuditLogs();
        OnPropertyChanged(nameof(ConnectionSummary));
    }

    [RelayCommand]
    public void RefreshMachines()
    {
        var devices = _server.GetDevices(null, SearchQuery);
        Machines.Clear();
        foreach (var d in devices)
        {
            var vm = new StudentMachineItemViewModel { DeviceId = d.DeviceId };
            vm.UpdateFrom(d);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(StudentMachineItemViewModel.IsSelected))
                {
                    RecalculateCounters();
                }
            };
            Machines.Add(vm);
        }
        SelectedMachine ??= Machines.FirstOrDefault();
        RecalculateCounters();
    }

    [RelayCommand]
    public void RefreshAuditLogs()
    {
        AuditLogs.Clear();
        foreach (var a in _server.Database.GetAuditLogs(150)) AuditLogs.Add(a);
    }

    private void UpsertMachineVm(StudentDevice device)
    {
        var existing = Machines.FirstOrDefault(m => m.DeviceId == device.DeviceId);
        if (existing is null)
        {
            var vm = new StudentMachineItemViewModel { DeviceId = device.DeviceId };
            vm.UpdateFrom(device);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(StudentMachineItemViewModel.IsSelected))
                {
                    RecalculateCounters();
                }
            };
            Machines.Add(vm);
            SelectedMachine ??= vm;
        }
        else
        {
            existing.UpdateFrom(device);
        }
        RecalculateCounters();
    }

    private void RecalculateCounters()
    {
        TotalMachinesCount = Machines.Count;
        OnlineCount = Machines.Count(m => m.Status == MachineStatus.Online);
        LockedCount = Machines.Count(m => m.Status == MachineStatus.Locked);
        OfflineCount = Machines.Count(m => m.Status == MachineStatus.Offline);
        SelectedCount = Machines.Count(m => m.IsSelected);
        HelpRequestsPendingCount = HelpRequests.Count(h => !h.IsResolved);
        OnPropertyChanged(nameof(HasSelectedMachines));
        OnPropertyChanged(nameof(CanExecuteLockAction));
        OnPropertyChanged(nameof(CanExecutePowerAction));
    }

    [RelayCommand]
    private void ResolveHelpRequest(HelpRequest? request)
    {
        if (!EnsureLoggedIn() || request is null) return;
        _server.ResolveHelpRequest(CurrentSession!, request.RequestId);
        int idx = HelpRequests.IndexOf(request);
        if (idx >= 0)
        {
            HelpRequests[idx] = request with { IsResolved = true, ResolvedAtUtc = DateTime.UtcNow };
        }
        RecalculateCounters();
        StatusBanner = $"Đã xử lý yêu cầu hỗ trợ của {request.MachineName}.";
    }

    public List<string> GetTargetDeviceIdsOrAllOnline()
    {
        var selected = Machines.Where(m => m.IsSelected).Select(m => m.DeviceId).ToList();
        return selected.Count > 0 ? selected : Machines.Select(m => m.DeviceId).ToList();
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    [RelayCommand]
    private void ToggleInspector() => IsInspectorOpen = !IsInspectorOpen;

    [RelayCommand]
    private void OpenInspectorTab(string tabKey)
    {
        ActiveInspectorTab = tabKey;
        IsInspectorOpen = true;
    }

    [RelayCommand]
    private void InspectMachine(StudentMachineItemViewModel? machine)
    {
        if (machine is null) return;
        SelectedMachine = machine;
        ActiveInspectorTab = "DeviceInfo";
        IsInspectorOpen = true;
    }

    [RelayCommand]
    private void SelectAllMachines()
    {
        foreach (var m in Machines) m.IsSelected = true;
        RecalculateCounters();
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var m in Machines) m.IsSelected = false;
        RecalculateCounters();
    }

    [RelayCommand]
    private void ToggleTheme() => IsDarkMode = !IsDarkMode;

    [RelayCommand]
    private void SetViewMode(ScreenViewMode mode) => ViewMode = mode;

    [RelayCommand]
    private void Navigate(NavigationSection section)
    {
        ActiveSection = section;
        OnPropertyChanged(nameof(IsMonitorWorkspaceActive));
        foreach (var item in NavigationItems)
        {
            item.IsActive = item.Section == section;
        }
        ActiveSectionTitle = NavigationItems.FirstOrDefault(i => i.Section == section)?.Title ?? "TouchTech Lab";
        if (section == NavigationSection.AuditLogs) RefreshAuditLogs();
    }

    // --- Single-Machine Context Menu Commands ---
    [RelayCommand]
    private async Task LockSingleMachineAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn() || machine is null) return;
        var res = await _server.SetLockStateAsync(CurrentSession!, new[] { machine.DeviceId }, lockInput: true, blankScreen: false);
        ApplyResults($"Khóa {machine.MachineName}", res);
    }

    [RelayCommand]
    private async Task BlankSingleMachineAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn() || machine is null) return;
        var res = await _server.SetLockStateAsync(CurrentSession!, new[] { machine.DeviceId }, lockInput: true, blankScreen: true);
        ApplyResults($"Làm đen màn hình {machine.MachineName}", res);
    }

    [RelayCommand]
    private async Task UnlockSingleMachineAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn() || machine is null) return;
        var res = await _server.SetLockStateAsync(CurrentSession!, new[] { machine.DeviceId }, lockInput: false, blankScreen: false);
        ApplyResults($"Mở khóa {machine.MachineName}", res);
    }

    [RelayCommand]
    private async Task ScreenshotSingleMachineAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn() || machine is null) return;
        var res = await _server.CaptureScreenshotAsync(CurrentSession!, new[] { machine.DeviceId });
        ApplyResults($"Chụp màn hình {machine.MachineName}", res);
    }

    [RelayCommand]
    private async Task WakeSingleMachineAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn() || machine is null) return;
        var res = await _server.SendWakeOnLanAsync(CurrentSession!, new[] { machine.DeviceId });
        ApplyResults($"Wake-on-LAN {machine.MachineName}", res);
    }

    // --- Bulk Toolbar & Policy Commands (All wired to real TeacherServer!) ---
    [RelayCommand]
    private async Task LockSelectedAsync()
    {
        if (!EnsureLoggedIn()) return;
        var results = await _server.SetLockStateAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), lockInput: true, blankScreen: false);
        ApplyResults("Khóa bàn phím & chuột", results);
    }

    [RelayCommand]
    private async Task BlankScreenSelectedAsync()
    {
        if (!EnsureLoggedIn()) return;
        var results = await _server.SetLockStateAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), lockInput: true, blankScreen: true);
        ApplyResults("Làm đen màn hình", results);
    }

    [RelayCommand]
    private async Task UnlockAllMachinesAsync()
    {
        if (!EnsureLoggedIn()) return;
        var selected = Machines.Where(m => m.IsSelected).Select(m => m.DeviceId).ToList();
        var results = selected.Count > 0
            ? await _server.SetLockStateAsync(CurrentSession!, selected, lockInput: false, blankScreen: false)
            : await _server.UnlockAllAsync(CurrentSession!, labId: null);
        ApplyResults(selected.Count > 0 ? $"Mở khóa {selected.Count} máy đã chọn" : "Mở khóa tất cả máy", results);
    }

    [RelayCommand]
    private async Task StartMultiControlAsync()
    {
        if (!EnsureLoggedIn()) return;
        string sid = await _server.StartMultiControlAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
            string.IsNullOrWhiteSpace(MultiControlRequiredApp) ? null : MultiControlRequiredApp);
        StatusBanner = $"Đã bắt đầu Multi-Control ({sid[..8]}). Nhấn Dừng khẩn cấp để ngắt ngay.";
    }

    [RelayCommand]
    private async Task PauseResumeMultiControlAsync()
    {
        if (!EnsureLoggedIn()) return;
        bool pause = MultiControlState == MultiControlSessionState.Running;
        await _server.SetMultiControlPausedAsync(CurrentSession!, pause);
        StatusBanner = pause ? "Đã tạm dừng Multi-Control." : "Đã tiếp tục Multi-Control.";
    }

    [RelayCommand]
    private async Task EmergencyStopMultiControlAsync()
    {
        if (!EnsureLoggedIn()) return;
        await _server.StopMultiControlAsync(CurrentSession!, isEmergencyStop: true);
        StatusBanner = "ĐÃ DỪNG KHẨN CẤP MULTI-CONTROL trên toàn bộ máy mục tiêu.";
    }

    [RelayCommand]
    private async Task ToggleBroadcastAsync()
    {
        if (!EnsureLoggedIn()) return;
        var targets = GetTargetDeviceIdsOrAllOnline();
        if (!IsBroadcasting)
        {
            var res = await _server.StartBroadcastAsync(CurrentSession!, targets,
                new BroadcastStartDto(Guid.NewGuid().ToString("N"), BroadcastSourceKind.TeacherScreen, "Màn hình giáo viên", true, true));
            IsBroadcasting = true;
            ApplyResults("Bắt đầu trình chiếu", res);
        }
        else
        {
            var res = await _server.StopBroadcastAsync(CurrentSession!, targets, string.Empty);
            IsBroadcasting = false;
            ApplyResults("Dừng trình chiếu", res);
        }
    }

    [RelayCommand]
    private async Task ApplyInternetPolicyAsync()
    {
        if (!EnsureLoggedIn()) return;
        var domains = WebsiteListText.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var pol = new InternetPolicy
        {
            Mode = InternetMode,
            AllowedDomains = InternetMode == InternetPolicyMode.AllowListOnly ? domains : new(),
            BlockedDomains = InternetMode == InternetPolicyMode.BlockList ? domains : new(),
            PreserveTeacherLanConnection = true
        };
        var res = await _server.ApplyInternetPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol);
        ApplyResults($"Chính sách Internet ({InternetMode})", res);
    }

    [RelayCommand]
    private async Task ApplyApplicationPolicyAsync()
    {
        if (!EnsureLoggedIn()) return;
        var procs = AppListText.Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var pol = new ApplicationPolicy
        {
            Mode = AppPolicyMode,
            BlockedProcesses = AppPolicyMode == ApplicationPolicyMode.BlockList ? procs : new(),
            AllowedProcesses = AppPolicyMode == ApplicationPolicyMode.AllowListOnly ? procs : new(),
            BlockPortableApps = BlockPortableApps
        };
        var res = await _server.ApplyApplicationPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol);
        ApplyResults($"Chính sách ứng dụng ({AppPolicyMode})", res);
    }

    [RelayCommand]
    private async Task ApplyInstallRestrictionAsync()
    {
        if (!EnsureLoggedIn()) return;
        var exceptions = InstallExceptionsText
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => new InstallExceptionRule($"Ngoại lệ {Path.GetFileName(p)}", "Path", p))
            .ToList();

        var pol = new InstallRestrictionPolicy
        {
            Mode = DriveBlockMode,
            EnforcementMode = DriveEnforcementMode,
            BlockExeInstallers = true,
            BlockMsiInstallers = true,
            BlockMsixAppx = true,
            BlockPortableExecutables = true,
            PreserveDocumentWriteAccess = true,
            Exceptions = exceptions
        };
        var res = await _server.ApplyInstallRestrictionPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol);
        ApplyResults($"Chặn cài đặt ({DriveBlockMode} / {DriveEnforcementMode})", res);
    }

    [RelayCommand]
    private async Task RollbackInstallRestrictionAsync()
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.RollbackInstallRestrictionPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline());
        ApplyResults("Khôi phục chính sách chặn cài đặt", res);
    }

    [RelayCommand]
    private async Task ApplyWallpaperAsync()
    {
        if (!EnsureLoggedIn()) return;
        var pol = new WallpaperPolicy
        {
            FitStyle = WallpaperFitStyle,
            LockWallpaperChanges = LockWallpaperChanges,
            RestorePrevious = false
        };
        var res = await _server.ApplyWallpaperAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol,
            string.IsNullOrWhiteSpace(SelectedWallpaperPath) ? null : SelectedWallpaperPath);
        ApplyResults("Cài đặt hình nền", res);
    }

    [RelayCommand]
    private async Task RestoreWallpaperAsync()
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.ApplyWallpaperAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), new WallpaperPolicy { RestorePrevious = true });
        ApplyResults("Khôi phục hình nền cũ", res);
    }

    [RelayCommand]
    private async Task ApplyBrowserPolicyAsync()
    {
        if (!EnsureLoggedIn()) return;
        var startups = BrowserStartupUrlsText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var pol = new BrowserPolicy
        {
            HomepageUrl = BrowserHomepageUrl,
            StartupUrls = startups,
            AutoOpenOnWindowsLogon = BrowserAutoOpenLogon,
            LockBrowserSettings = LockBrowserSettings,
            ApplyToChrome = true,
            ApplyToEdge = true
        };
        var res = await _server.ApplyBrowserPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol);
        ApplyResults("Cấu hình trình duyệt", res);
    }

    [RelayCommand]
    private async Task ApplyDeviceControlAsync()
    {
        if (!EnsureLoggedIn()) return;
        var pol = new DeviceControlPolicy
        {
            BlockUsbStorage = BlockUsbStorage,
            BlockUsbDataCopy = BlockUsbCopy,
            BlockPrinters = BlockPrinters,
            BlockWebcam = BlockWebcam,
            MuteAudio = MuteAudio
        };
        var res = await _server.ApplyDeviceControlPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), pol);
        ApplyResults("Chính sách thiết bị", res);
    }

    [RelayCommand]
    private async Task ApplyLabModeProfileAsync(LabModeProfile? profile)
    {
        if (!EnsureLoggedIn() || profile is null || SelectedLab is null) return;
        var res = await _server.ApplyLabModeAsync(CurrentSession!, SelectedLab.LabId, profile);
        ApplyResults($"Áp dụng {profile.Name}", res);
    }

    [RelayCommand]
    private async Task SendAnnouncementAsync()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(AnnouncementText)) return;
        var res = await _server.SendNotificationAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), "Thông báo", AnnouncementText);
        AnnouncementText = string.Empty;
        ApplyResults("Gửi thông báo", res);
    }

    [RelayCommand]
    private async Task OpenQuickTargetAsync()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(QuickOpenTarget)) return;
        bool isUrl = QuickOpenTarget.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var res = await _server.OpenTargetOnStudentsAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), QuickOpenTarget, isUrl: isUrl);
        ApplyResults($"Mở '{QuickOpenTarget}'", res);
    }

    [RelayCommand]
    private async Task PowerActionAsync(string action)
    {
        if (!EnsureLoggedIn()) return;
        if (action.Equals("WakeOnLan", StringComparison.OrdinalIgnoreCase))
        {
            var wolRes = await _server.SendWakeOnLanAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline());
            ApplyResults("Wake-on-LAN", wolRes);
            return;
        }
        var res = await _server.ExecutePowerActionAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), new PowerActionDto(action));
        ApplyResults($"Lệnh nguồn: {action}", res);
    }

    [RelayCommand]
    private async Task RequestAttendanceAsync()
    {
        if (!EnsureLoggedIn() || SelectedLab is null) return;
        var res = await _server.RequestAttendanceAsync(CurrentSession!, SelectedLab.LabId);
        ApplyResults("Điểm danh", res);
    }

    [RelayCommand]
    private void PickRandomStudent()
    {
        if (!EnsureLoggedIn() || SelectedLab is null) return;
        var picked = _server.PickRandomOnlineStudent(CurrentSession!, SelectedLab.LabId);
        StatusBanner = picked is null
            ? "Không có máy học sinh trực tuyến."
            : $"Chọn ngẫu nhiên: {picked.MachineName} ({picked.LatestTelemetry?.LoggedInUser ?? picked.IpAddress})";
    }

    [RelayCommand]
    private void CreateNewLab()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(NewLabName)) return;
        RbacPolicy.EnsurePermission(CurrentSession, Permission.ManageLabs, "Tạo phòng máy mới");
        var lab = new LabRoom
        {
            Name = NewLabName.Trim(),
            Building = string.IsNullOrWhiteSpace(NewLabBuilding) ? "Khu thực hành" : NewLabBuilding.Trim()
        };
        _server.Database.UpsertLab(lab);
        NewLabName = string.Empty;
        NewLabBuilding = string.Empty;
        RefreshAllData();
        SelectedLab = Labs.FirstOrDefault(l => l.LabId == lab.LabId);
        StatusBanner = $"Đã tạo phòng máy: {lab.Name}.";
    }

    [RelayCommand]
    private void GenerateEmergencyRecoveryCode()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(RecoveryDeviceId) || string.IsNullOrWhiteSpace(RecoveryChallengeNonce))
        {
            StatusBanner = "Vui lòng nhập Mã thiết bị và Chuỗi thử thách.";
            return;
        }
        try
        {
            GeneratedRecoveryCode = _server.GenerateEmergencyRecoveryCode(CurrentSession!, RecoveryDeviceId.Trim(), RecoveryChallengeNonce.Trim());
            StatusBanner = $"Mã phục hồi khẩn cấp cho {RecoveryDeviceId}: {GeneratedRecoveryCode}";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi sinh mã phục hồi: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ApplyDriveFreezeAsync()
    {
        if (!EnsureLoggedIn()) return;
        try
        {
            var exclusions = DriveFreezeExclusionsText
                .Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
            var policy = new DriveFreezePolicy
            {
                Mode = DriveFreezeMode,
                Backend = DriveFreezeBackend,
                ExclusionPaths = exclusions,
                OverlayMaxSizeMb = DriveFreezeOverlayMb,
                ThawForMaintenance = false
            };
            var res = await _server.ApplyDriveFreezePolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), policy);
            ApplyResults($"Đóng băng ổ đĩa ({DriveFreezeMode})", res);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi đóng băng ổ đĩa: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ThawDriveFreezeAsync()
    {
        if (!EnsureLoggedIn()) return;
        try
        {
            var policy = new DriveFreezePolicy
            {
                Mode = DriveFreezeMode.None,
                Backend = DriveFreezeBackend,
                ThawForMaintenance = true
            };
            var res = await _server.ApplyDriveFreezePolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), policy);
            ApplyResults("Xả băng ổ đĩa", res);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi xả băng ổ đĩa: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ClearDriveDAsync()
    {
        if (!EnsureLoggedIn()) return;
        try
        {
            var res = await _server.ClearDriveDAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline());
            ApplyResults("Làm rỗng ổ đĩa D:", res);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi làm rỗng ổ D:: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task ApplyTamperProtectionAsync(string? adminExitPassword)
    {
        if (!EnsureLoggedIn()) return;
        try
        {
            var res = await _server.ApplyTamperProtectionPolicyAsync(
                CurrentSession!,
                GetTargetDeviceIdsOrAllOnline(),
                TamperProtectionEnabled,
                TamperBlockTaskManager,
                TamperProtectServiceStop,
                TamperAutoRelaunchTray,
                adminExitPassword);
            ApplyResults(TamperProtectionEnabled ? "Bật chống tắt (Task Manager)" : "Tắt chế độ chống tắt", res);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi cấu hình chống tắt ứng dụng: {ex.Message}";
        }
    }

    // --- 2-Mode Broadcast (1: Teacher -> All, 2: Selected Student -> All) ---
    [RelayCommand]
    private async Task BroadcastTeacherScreenAsync()
    {
        if (!EnsureLoggedIn()) return;
        var targets = Machines.Where(m => m.Status != MachineStatus.Offline).Select(m => m.DeviceId).ToList();
        if (targets.Count == 0)
        {
            StatusBanner = "Chưa có máy học sinh trực tuyến để trình chiếu.";
            return;
        }
        BroadcastSourceStudentDeviceId = null;
        IsBroadcasting = true;
        var res = await _server.StartBroadcastAsync(CurrentSession!, targets,
            new BroadcastStartDto(Guid.NewGuid().ToString("N"), BroadcastSourceKind.TeacherScreen, "Màn hình Giáo viên", true, true));
        ApplyResults("Trình chiếu màn hình Giáo viên → cả lớp", res);
    }

    [RelayCommand]
    private async Task BroadcastSelectedStudentScreenAsync()
    {
        if (!EnsureLoggedIn()) return;
        var source = SelectedMachine ?? Machines.FirstOrDefault(m => m.IsSelected) ?? Machines.FirstOrDefault(m => m.Status != MachineStatus.Offline);
        if (source is null)
        {
            StatusBanner = "Vui lòng chọn trước 1 máy học sinh để trình chiếu cho cả lớp.";
            return;
        }
        var targets = Machines
            .Where(m => m.DeviceId != source.DeviceId && m.Status != MachineStatus.Offline)
            .Select(m => m.DeviceId).ToList();
        if (targets.Count == 0) targets = new List<string> { source.DeviceId };
        BroadcastSourceStudentDeviceId = source.DeviceId;
        IsBroadcasting = true;
        var res = await _server.StartBroadcastAsync(CurrentSession!, targets,
            new BroadcastStartDto(Guid.NewGuid().ToString("N"), BroadcastSourceKind.StudentScreen, $"Màn hình {source.MachineName}", true, true));
        ApplyResults($"Trình chiếu {source.MachineName} → cả lớp", res);
    }

    [RelayCommand]
    private async Task StopBroadcastAsync()
    {
        if (!EnsureLoggedIn()) return;
        var targets = Machines.Select(m => m.DeviceId).ToList();
        var res = await _server.StopBroadcastAsync(CurrentSession!, targets, string.Empty);
        BroadcastSourceStudentDeviceId = null;
        IsBroadcasting = false;
        ApplyResults("Đã dừng trình chiếu", res);
    }

    // --- Remote Control: Lock student mouse/keyboard while teacher operates directly ---
    [RelayCommand]
    private async Task ToggleRemoteControlStudentInputLockAsync(StudentMachineItemViewModel? machine)
    {
        if (!EnsureLoggedIn()) return;
        var target = machine ?? SelectedMachine ?? Machines.FirstOrDefault(m => m.IsSelected);
        if (target is null)
        {
            StatusBanner = "Vui lòng chọn máy học sinh để điều khiển trực tiếp.";
            return;
        }
        LockStudentMouseDuringRemoteControl = !LockStudentMouseDuringRemoteControl;
        var res = await _server.SetLockStateAsync(CurrentSession!, new[] { target.DeviceId },
            lockInput: LockStudentMouseDuringRemoteControl,
            blankScreen: false,
            lockMessage: LockStudentMouseDuringRemoteControl ? "Giáo viên đang thao tác trực tiếp trên máy này." : string.Empty);
        ApplyResults(LockStudentMouseDuringRemoteControl
            ? $"Đã khóa chuột/phím {target.MachineName} để giáo viên thao tác"
            : $"Đã mở lại chuột/phím {target.MachineName}", res);
    }

    // --- Multi-Control: From Teacher OR From Selected Student ---
    [RelayCommand]
    private async Task StartMultiControlFromTeacherAsync()
    {
        if (!EnsureLoggedIn()) return;
        MultiControlSourceMode = "Teacher";
        string sid = await _server.StartMultiControlAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
            string.IsNullOrWhiteSpace(MultiControlRequiredApp) ? null : MultiControlRequiredApp);
        StatusBanner = $"Multi-Control đang đồng bộ theo máy Giáo viên ({sid[..8]}).";
    }

    [RelayCommand]
    private async Task StartMultiControlFromSelectedStudentAsync()
    {
        if (!EnsureLoggedIn()) return;
        var source = SelectedMachine ?? Machines.FirstOrDefault(m => m.IsSelected);
        if (source is null)
        {
            StatusBanner = "Vui lòng chọn 1 máy học sinh mẫu để đồng bộ thao tác cho các máy khác.";
            return;
        }
        MultiControlSourceMode = $"Student:{source.MachineName}";
        var targets = Machines.Where(m => m.DeviceId != source.DeviceId).Select(m => m.DeviceId).ToList();
        string sid = await _server.StartMultiControlAsync(CurrentSession!, targets,
            string.IsNullOrWhiteSpace(MultiControlRequiredApp) ? null : MultiControlRequiredApp);
        StatusBanner = $"Multi-Control đang đồng bộ thao tác từ {source.MachineName} → {targets.Count} máy ({sid[..8]}).";
    }

    // --- 2-Mode Internet (Open / Close, always preserving LAN) ---
    [RelayCommand]
    private async Task OpenInternetAsync()
    {
        if (!EnsureLoggedIn()) return;
        InternetMode = InternetPolicyMode.AllowAll;
        var res = await _server.ApplyInternetPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
            new InternetPolicy { Mode = InternetPolicyMode.AllowAll, PreserveTeacherLanConnection = true });
        ApplyResults("Mở Internet", res);
    }

    [RelayCommand]
    private async Task CloseInternetAsync()
    {
        if (!EnsureLoggedIn()) return;
        InternetMode = InternetPolicyMode.BlockAll;
        var res = await _server.ApplyInternetPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
            new InternetPolicy { Mode = InternetPolicyMode.BlockAll, PreserveTeacherLanConnection = true });
        ApplyResults("Đóng Internet (giữ mạng LAN)", res);
    }

    // --- Linked Submission Folder (Tạo thư mục liên kết & Thu bài) ---
    [RelayCommand]
    private async Task CreateLinkedSubmissionFolderAsync()
    {
        if (!EnsureLoggedIn()) return;
        string folderName = string.IsNullOrWhiteSpace(LinkedFolderName) ? "BaiTap_LienKet" : LinkedFolderName.Trim();
        string studentFolderPath = $@"D:\TouchTechLab_Shared\{folderName}";
        var targets = Machines.Select(m => m.DeviceId).ToList();
        var res = await _server.SendNotificationAsync(CurrentSession!, targets,
            "Thư mục nộp bài liên kết",
            $"Giáo viên đã tạo thư mục nộp bài '{folderName}' tại {studentFolderPath}. Học sinh lưu bài vào thư mục này để máy chủ thu bài.");
        ApplyResults($"Tạo thư mục liên kết '{folderName}'", res);
    }

    [RelayCommand]
    private async Task CollectLinkedFolderSubmissionsAsync()
    {
        if (!EnsureLoggedIn()) return;
        string folderName = string.IsNullOrWhiteSpace(LinkedFolderName) ? "BaiTap_LienKet" : LinkedFolderName.Trim();
        string studentFolderPath = $@"D:\TouchTechLab_Shared\{folderName}";
        var res = await _server.CollectHomeworkAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), studentFolderPath);
        ApplyResults($"Thu bài từ thư mục '{folderName}'", res);
    }

    // --- Quick Open: 1. App + Note, 2. Web URL + Note ---
    [RelayCommand]
    private async Task QuickOpenAppAsync()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(QuickOpenAppTarget)) return;
        var targets = GetTargetDeviceIdsOrAllOnline();
        var res = await _server.OpenTargetOnStudentsAsync(CurrentSession!, targets, QuickOpenAppTarget.Trim(), isUrl: false);
        if (!string.IsNullOrWhiteSpace(QuickOpenNote))
        {
            await _server.SendNotificationAsync(CurrentSession!, targets, $"Mở ứng dụng: {QuickOpenAppTarget.Trim()}", QuickOpenNote.Trim());
        }
        ApplyResults($"Mở ứng dụng '{QuickOpenAppTarget.Trim()}'", res);
    }

    [RelayCommand]
    private async Task QuickOpenWebAsync()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(QuickOpenWebUrl)) return;
        var targets = GetTargetDeviceIdsOrAllOnline();
        var res = await _server.OpenTargetOnStudentsAsync(CurrentSession!, targets, QuickOpenWebUrl.Trim(), isUrl: true);
        if (!string.IsNullOrWhiteSpace(QuickOpenNote))
        {
            await _server.SendNotificationAsync(CurrentSession!, targets, $"Mở trang web: {QuickOpenWebUrl.Trim()}", QuickOpenNote.Trim());
        }
        ApplyResults($"Mở website '{QuickOpenWebUrl.Trim()}'", res);
    }

    // --- 4-Mode Power Control ---
    [RelayCommand]
    private async Task WakeAllOfflineMachinesAsync()
    {
        if (!EnsureLoggedIn()) return;
        var offlineIds = Machines.Where(m => m.Status == MachineStatus.Offline).Select(m => m.DeviceId).ToList();
        var targets = offlineIds.Count > 0 ? offlineIds : Machines.Select(m => m.DeviceId).ToList();
        var res = await _server.SendWakeOnLanAsync(CurrentSession!, targets);
        ApplyResults("Bật tất cả máy đang tắt (Wake-on-LAN)", res);
    }

    [RelayCommand]
    private async Task ShutdownAllMachinesAsync()
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.ExecutePowerActionAsync(CurrentSession!, Machines.Select(m => m.DeviceId).ToList(), new PowerActionDto("Shutdown"));
        ApplyResults("Tắt tất cả máy", res);
    }

    [RelayCommand]
    private async Task RestartAllMachinesAsync()
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.ExecutePowerActionAsync(CurrentSession!, Machines.Select(m => m.DeviceId).ToList(), new PowerActionDto("Restart"));
        ApplyResults("Khởi động lại (Reset) tất cả máy", res);
    }

    [RelayCommand]
    private async Task ShutdownSelectedMachinesAsync()
    {
        if (!EnsureLoggedIn()) return;
        var selected = Machines.Where(m => m.IsSelected).Select(m => m.DeviceId).ToList();
        if (selected.Count == 0)
        {
            StatusBanner = "Vui lòng chọn ít nhất 1 máy học sinh để tắt.";
            return;
        }
        var res = await _server.ExecutePowerActionAsync(CurrentSession!, selected, new PowerActionDto("Shutdown"));
        ApplyResults($"Tắt {selected.Count} máy đã chọn", res);
    }

    // --- Reconnect / Refresh all student screen thumbnails (fixes black thumbnails on large labs) ---
    [RelayCommand]
    private async Task ReconnectAllScreensAsync()
    {
        if (!EnsureLoggedIn()) return;
        RefreshMachines();
        var targets = Machines.Where(m => m.Status != MachineStatus.Offline).Select(m => m.DeviceId).ToList();
        if (targets.Count == 0)
        {
            StatusBanner = "Đã làm mới danh sách. Chưa có máy học sinh trực tuyến.";
            return;
        }
        var streamCfg = AdaptiveStreamPolicy.ComputeThumbnailConfig(targets.Count, avgRttMs: 5);
        await _server.ConfigureScreenMonitoringAsync(CurrentSession!, targets, streamCfg);
        var res = await _server.CaptureScreenshotAsync(CurrentSession!, targets);
        ApplyResults($"Làm mới & kết nối luồng màn hình tốc độ cao ({targets.Count} máy)", res);
    }

    // --- Auto-Update (Check Feed -> Self-Update Teacher -> Bulk Update Student Agents via LAN) ---
    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsUpdating) return;
        IsUpdating = true;
        UpdateProgressPercent = 0;
        UpdateStatusMessage = "Đang kiểm tra phiên bản mới...";
        try
        {
            var svc = new UpdateFeedService(_server.Options.UpdatesDirectory);
            var check = await svc.CheckForUpdateAsync(CurrentAppVersion, UpdateFeedUrl);
            HasUpdateAvailable = check.UpdateAvailable;
            AvailableUpdateVersion = check.LatestVersion;
            AvailableUpdateNotes = check.Manifest?.ReleaseNotes ?? string.Empty;
            _latestManifest = check.Manifest;
            UpdateStatusMessage = check.Message;
            StatusBanner = check.Message;
        }
        finally
        {
            IsUpdating = false;
        }
    }

    [RelayCommand]
    private async Task ApplyTeacherSelfUpdateAsync()
    {
        if (!EnsureLoggedIn() || _latestManifest is null || IsUpdating) return;
        IsUpdating = true;
        UpdateProgressPercent = 5;
        UpdateStatusMessage = $"Đang tải bản cập nhật Giáo viên v{_latestManifest.LatestVersion}...";
        try
        {
            var svc = new UpdateFeedService(_server.Options.UpdatesDirectory);
            var progress = new Progress<int>(p => UpdateProgressPercent = p);
            var (ok, localPath, msg) = await svc.DownloadAndVerifyPackageAsync(
                _latestManifest.TeacherPackagePathOrUrl,
                _latestManifest.TeacherSha256,
                $"TouchTechLab_Teacher_{_latestManifest.LatestVersion}{Path.GetExtension(_latestManifest.TeacherPackagePathOrUrl)}",
                progress);

            if (!ok || string.IsNullOrEmpty(localPath))
            {
                UpdateStatusMessage = msg;
                StatusBanner = msg;
                return;
            }

            string scriptPath = svc.PrepareTeacherUpdaterScript(localPath, AppContext.BaseDirectory);
            UpdateStatusMessage = $"Đã tải và xác thực v{_latestManifest.LatestVersion}. Đang khởi chạy trình cập nhật tự động...";
            StatusBanner = UpdateStatusMessage;
            TeacherUpdaterScriptReady?.Invoke(scriptPath);
        }
        finally
        {
            IsUpdating = false;
        }
    }

    [RelayCommand]
    private async Task SendSelectedFileAsync()
    {
        if (string.IsNullOrWhiteSpace(SendFilePath) || !File.Exists(SendFilePath))
        {
            StatusBanner = "Vui lòng chọn tệp hợp lệ để gửi xuống máy học sinh.";
            return;
        }
        await SendMultipleFilesAsync(new[] { SendFilePath }, SendFileDestination);
    }

    public async Task SendMultipleFilesAsync(
        IReadOnlyList<string> filePaths,
        string destinationKey,
        Action<int, string>? onProgress = null)
    {
        if (!EnsureLoggedIn()) return;
        var validFiles = filePaths.Where(File.Exists).Select(p => (p, Path.GetFileName(p))).ToList();
        if (validFiles.Count == 0)
        {
            StatusBanner = "Vui lòng chọn tệp hợp lệ để gửi xuống máy học sinh.";
            return;
        }

        string destDir = destinationKey switch
        {
            "Desktop" => @"%USERPROFILE%\Desktop",
            "Documents" => @"%USERPROFILE%\Documents",
            "DriveD" => @"D:\TouchTechLab_BaiTap",
            _ => $@"D:\TouchTechLab_Shared\{(string.IsNullOrWhiteSpace(LinkedFolderName) ? "BaiTap_LienKet" : LinkedFolderName.Trim())}"
        };

        string destLabel = destinationKey switch
        {
            "Desktop" => "Desktop",
            "Documents" => "Documents",
            "DriveD" => "Ổ đĩa D: (D:\\TouchTechLab_BaiTap)",
            _ => "Thư mục dùng chung"
        };

        var res = await _server.SendFilesToStudentsAsync(
            CurrentSession!, GetTargetDeviceIdsOrAllOnline(), validFiles, destDir,
            createDirectoryIfMissing: true, onProgress: onProgress);
        ApplyResults($"Gửi {validFiles.Count} tệp tới {destLabel}", res);
    }

    public string GetTargetScopeDescription()
    {
        int selected = Machines.Count(m => m.IsSelected && m.Status != MachineStatus.Offline);
        if (selected > 0)
        {
            return $"Phạm vi: {selected} máy học sinh đang được chọn";
        }
        int online = Machines.Count(m => m.Status != MachineStatus.Offline);
        return $"Phạm vi: Tất cả máy đang trực tuyến ({online} máy)";
    }

    public async Task CreateFolderOnStudentsAsync(string folderName, string locationKey)
    {
        if (!EnsureLoggedIn()) return;
        string cleanName = string.IsNullOrWhiteSpace(folderName) ? "BaiTap_Chung" : folderName.Trim();
        string studentFolderPath = locationKey switch
        {
            "Desktop" => $@"%USERPROFILE%\Desktop\{cleanName}",
            "Documents" => $@"%USERPROFILE%\Documents\{cleanName}",
            _ => $@"D:\{cleanName}"
        };

        LastCreatedSharedFolderPath = studentFolderPath;
        LinkedFolderName = cleanName;

        string markerPath = Path.Combine(Path.GetTempPath(), $"ttl_folder_{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(markerPath,
            $"Thư mục '{cleanName}' được tạo bởi TouchTech Lab.\r\nHọc sinh lưu bài tập vào thư mục này để giáo viên thu bài.");
        try
        {
            var res = await _server.SendFilesToStudentsAsync(
                CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
                new[] { (markerPath, "HuongDan.txt") }, studentFolderPath);
            ApplyResults($"Tạo Folder '{studentFolderPath}'", res);
        }
        finally
        {
            try { File.Delete(markerPath); } catch { }
        }
    }

    public async Task CollectWorkCustomAsync(string sourceDirectory, string searchPattern)
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.CollectHomeworkAsync(
            CurrentSession!, GetTargetDeviceIdsOrAllOnline(), sourceDirectory, searchPattern);
        ApplyResults($"Thu bài ({searchPattern}) từ {sourceDirectory}", res);
    }

    [RelayCommand]
    private async Task DistributeStudentUpdateAsync()
    {
        if (!EnsureLoggedIn() || _latestManifest is null || IsUpdating) return;
        IsUpdating = true;
        UpdateProgressPercent = 5;
        UpdateStatusMessage = $"Đang chuẩn bị gói cập nhật Học sinh v{_latestManifest.LatestVersion}...";
        try
        {
            var svc = new UpdateFeedService(_server.Options.UpdatesDirectory);
            var progress = new Progress<int>(p => UpdateProgressPercent = p / 2);
            var (ok, localPath, msg) = await svc.DownloadAndVerifyPackageAsync(
                _latestManifest.StudentPackagePathOrUrl,
                _latestManifest.StudentSha256,
                $"TouchTechLab_Student_{_latestManifest.LatestVersion}{Path.GetExtension(_latestManifest.StudentPackagePathOrUrl)}",
                progress);

            if (!ok || string.IsNullOrEmpty(localPath))
            {
                UpdateStatusMessage = msg;
                StatusBanner = msg;
                return;
            }

            var signedManifest = _server.PublishUpdatePackage(
                CurrentSession!, "StudentAgent", _latestManifest.LatestVersion, localPath, _latestManifest.ReleaseNotes);

            var targets = GetTargetDeviceIdsOrAllOnline();
            UpdateStatusMessage = $"Đang phân phối bản cập nhật v{signedManifest.Version} tới {targets.Count} máy học sinh qua LAN...";
            var results = await _server.DistributeAgentUpdateAsync(CurrentSession!, signedManifest, targets);
            UpdateProgressPercent = 100;
            ApplyResults($"Cập nhật tự động Học sinh v{signedManifest.Version}", results);
            UpdateStatusMessage = StatusBanner;
        }
        finally
        {
            IsUpdating = false;
        }
    }

    [RelayCommand]
    private void SaveTeacherRoomName()
    {
        string normalized = string.IsNullOrWhiteSpace(TeacherRoomName) ? "PHONG-MAY-01" : TeacherRoomName.Trim();
        TeacherRoomName = normalized;
        _server.RoomName = normalized;
        RoomSaveFeedback = $"Đã lưu tên phòng \"{normalized}\" thành công! Máy học sinh chỉ cần nhập đúng tên phòng này để tự động kết nối.";
        StatusBanner = RoomSaveFeedback;
    }

    [RelayCommand]
    private void AddExamProblem()
    {
        int next = ExamProblems.Count + 1;
        var item = new ExamPaperProblemViewModel
        {
            Index = next,
            Title = $"BÀI {next}",
            SubmitFile = $"BAI{next}.*",
            InputFile = $"BAI{next}.INP",
            OutputFile = $"BAI{next}.OUT",
            TimeLimit = "1 giây",
            MemoryLimit = "1024 MB",
            Points = "5",
            Statement = "Nhập đề bài và yêu cầu tại đây..."
        };
        ExamProblems.Add(item);
        SelectedExamProblem = item;
    }

    [RelayCommand]
    private void RemoveExamProblem(ExamPaperProblemViewModel? problem)
    {
        var target = problem ?? SelectedExamProblem;
        if (target is null || ExamProblems.Count <= 1) return;
        ExamProblems.Remove(target);
        for (int i = 0; i < ExamProblems.Count; i++)
            ExamProblems[i].Index = i + 1;
        SelectedExamProblem = ExamProblems.FirstOrDefault();
    }

    public string BuildExamPaperHtml()
    {
        static string Esc(string? s) => System.Net.WebUtility.HtmlEncode(s ?? string.Empty);

        var rows = new System.Text.StringBuilder();
        var bodies = new System.Text.StringBuilder();
        foreach (var p in ExamProblems)
        {
            rows.AppendLine($@"<tr>
              <td class='c b'>{p.Index}</td>
              <td class='b'>{Esc(p.Title)}</td>
              <td class='b'>{Esc(p.SubmitFile)}</td>
              <td class='b'>{Esc(p.InputFile)}</td>
              <td class='b'>{Esc(p.OutputFile)}</td>
              <td class='c b'>{Esc(p.TimeLimit)}</td>
              <td class='c b'>{Esc(p.MemoryLimit)}</td>
              <td class='c b'>{Esc(p.Points)}</td>
            </tr>");

            string stmtHtml = Esc(p.Statement).Replace("\r\n", "\n").Replace("\n", "<br/>");
            bodies.AppendLine($@"<div class='prob'>
              <div class='prob-title'>Bài {p.Index}. {Esc(p.Title)} ({Esc(p.Points)},0 điểm)</div>
              <div class='prob-body'>{stmtHtml}</div>
            </div>");
        }

        var notes = new System.Text.StringBuilder();
        foreach (var line in (ExamGeneralNotes ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            notes.AppendLine($"<li>{Esc(line.Trim())}</li>");
        }

        return $@"<!DOCTYPE html>
<html lang='vi'>
<head>
<meta charset='utf-8'/>
<title>{Esc(ExamTitleLine1)} - {Esc(ExamSubject)}</title>
<style>
  @page {{ size: A4; margin: 18mm 18mm 18mm 20mm; }}
  body {{ font-family: 'Times New Roman', Times, serif; font-size: 13pt; color: #000; background: #fff; margin: 0; padding: 24px; line-height: 1.4; }}
  .page {{ max-width: 794px; margin: 0 auto; }}
  .hdr {{ display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 18px; }}
  .hdr-left {{ width: 42%; text-align: center; }}
  .hdr-right {{ width: 55%; text-align: center; }}
  .bold {{ font-weight: bold; }}
  .rule {{ width: 110px; height: 1px; background: #000; margin: 6px auto 14px auto; }}
  .meta {{ text-align: left; display: inline-block; margin-top: 2px; }}
  .italic {{ font-style: italic; }}
  h2 {{ text-align: center; font-size: 13.5pt; margin: 16px 0 8px 0; text-transform: uppercase; }}
  table {{ width: 100%; border-collapse: collapse; margin-bottom: 10px; font-size: 12pt; }}
  th, td {{ border: 1px solid #000; padding: 5px 6px; }}
  th {{ font-weight: bold; text-align: center; }}
  td.c {{ text-align: center; }}
  td.b {{ font-weight: bold; }}
  ul.notes {{ margin: 6px 0 12px 20px; padding: 0; }}
  ul.notes li {{ margin-bottom: 4px; }}
  .intro {{ font-style: italic; margin: 10px 0 6px 0; }}
  .prob {{ margin-bottom: 14px; }}
  .prob-title {{ font-weight: bold; margin-bottom: 4px; }}
  .prob-body {{ text-indent: 24px; text-align: justify; }}
  .print-bar {{ text-align: right; margin-bottom: 12px; }}
  .print-btn {{ background: #9B3F26; color: #fff; border: none; border-radius: 6px; padding: 8px 16px; font-family: 'Segoe UI', sans-serif; font-size: 14px; cursor: pointer; }}
  @media print {{ .print-bar {{ display: none; }} body {{ padding: 0; }} }}
</style>
</head>
<body>
<div class='page'>
  <div class='print-bar'><button class='print-btn' onclick='window.print()'>In / Lưu thành file PDF</button></div>
  <div class='hdr'>
    <div class='hdr-left'>
      <div class='bold'>{Esc(ExamOrgLine1)}</div>
      <div class='bold'>{Esc(ExamOrgLine2)}</div>
      <div class='rule'></div>
      <div class='bold'>{Esc(ExamPaperType)}</div>
    </div>
    <div class='hdr-right'>
      <div class='bold'>{Esc(ExamTitleLine1)}</div>
      <div class='bold'>{Esc(ExamTitleLine2)}</div>
      <div class='rule'></div>
      <div class='meta'>
        <div>Môn: <span class='bold'>{Esc(ExamSubject)}</span></div>
        <div>Thời gian: <span class='bold'>{Esc(ExamDuration)}</span></div>
        <div>Ngày thi: <span class='bold'>{Esc(ExamDate)}</span></div>
        <div class='italic'>{Esc(ExamPageNote)}</div>
      </div>
    </div>
  </div>
  <h2>TỔNG QUAN NGÀY THI</h2>
  <table>
    <thead>
      <tr><th>Bài</th><th>Tiêu đề</th><th>File nộp</th><th>File dữ liệu</th><th>File kết quả</th><th>Thời gian</th><th>Bộ nhớ</th><th>Điểm</th></tr>
    </thead>
    <tbody>{rows}</tbody>
  </table>
  <ul class='notes'>{notes}</ul>
  <div class='intro'>Hãy lập trình giải các bài toán sau:</div>
  {bodies}
</div>
</body>
</html>";
    }

    public List<string> GetRandomGameParticipants()
    {
        var list = GameAudienceAllOnline
            ? Machines.Where(m => m.Status == MachineStatus.Online || m.Status == MachineStatus.Locked).Select(m => m.MachineName).ToList()
            : Machines.Where(m => m.IsSelected).Select(m => m.MachineName).ToList();

        if (list.Count == 0)
        {
            // Fallback demo lanes when testing locally before student PCs connect
            list = new List<string> { "MAY-01", "MAY-02", "MAY-03", "MAY-04", "MAY-05", "MAY-06", "MAY-07", "MAY-08" };
        }
        return list;
    }

    public async Task StartRandomGameBroadcastAsync()
    {
        if (!BroadcastGameToStudents || CurrentSession is null) return;
        var targets = GameAudienceAllOnline
            ? Machines.Where(m => m.Status != MachineStatus.Offline).Select(m => m.DeviceId).ToList()
            : Machines.Where(m => m.IsSelected && m.Status != MachineStatus.Offline).Select(m => m.DeviceId).ToList();

        if (targets.Count == 0) return;

        BroadcastSourceStudentDeviceId = null;
        IsBroadcasting = true;
        await _server.StartBroadcastAsync(CurrentSession, targets,
            new BroadcastStartDto(Guid.NewGuid().ToString("N"), BroadcastSourceKind.TeacherScreen, "Trình chiếu từ Giáo viên", true, false));
        StatusBanner = $"Đang trình chiếu xuống {targets.Count} máy học sinh.";
    }

    public async Task StopRandomGameBroadcastAsync()
    {
        if (CurrentSession is null) return;
        var targets = GetTargetDeviceIdsOrAllOnline();
        if (targets.Count == 0) return;
        await _server.StopBroadcastAsync(CurrentSession, targets, string.Empty);
        IsBroadcasting = false;
    }

    public async Task AnnounceRandomGameWinnerAsync(string winnerName)
    {
        RandomGameWinner = winnerName;
        if (CurrentSession is null) return;
        var targets = GameAudienceAllOnline
            ? Machines.Where(m => m.Status == MachineStatus.Online || m.Status == MachineStatus.Locked).Select(m => m.DeviceId).ToList()
            : Machines.Where(m => m.IsSelected).Select(m => m.DeviceId).ToList();
        if (targets.Count == 0) return;
        await _server.SendNotificationAsync(CurrentSession, targets, "Kết quả Random học sinh", $"Chúc mừng {winnerName} đã được chọn!");
    }

    // ==================== LESSON COUNTDOWN TIMER (TEACHING ONLY — NEVER AUTO-UNLOCKS) ====================
    [RelayCommand]
    private void ToggleLessonTimer()
    {
        if (LessonTimerSecondsRemaining <= 0) LessonTimerSecondsRemaining = 45 * 60;
        IsLessonTimerRunning = !IsLessonTimerRunning;
    }

    [RelayCommand]
    private void ResetLessonTimer()
    {
        IsLessonTimerRunning = false;
        LessonTimerSecondsRemaining = 45 * 60;
    }

    [RelayCommand]
    private void AdjustLessonTimerMinutes(string? deltaStr)
    {
        if (!int.TryParse(deltaStr, out int deltaMinutes)) return;
        LessonTimerSecondsRemaining = Math.Clamp(LessonTimerSecondsRemaining + deltaMinutes * 60, 60, 180 * 60);
    }

    public void TickLessonTimerOneSecond()
    {
        if (!IsLessonTimerRunning) return;
        if (LessonTimerSecondsRemaining > 0)
        {
            LessonTimerSecondsRemaining--;
            if (LessonTimerSecondsRemaining == 0)
            {
                IsLessonTimerRunning = false;
                StatusBanner = "Đã hết thời gian tiết học (00:00). Các chính sách khóa vẫn giữ nguyên cho đến khi giáo viên mở khóa.";
            }
        }
    }

    // ==================== GATEWAY & TUTOR CONFIG ====================
    [RelayCommand]
    private void SaveGatewayConfig()
    {
        SaveTeacherRoomName();
        if (!string.IsNullOrWhiteSpace(RoomSecurityKey))
            _server.Options.EnrollmentToken = RoomSecurityKey.Trim();
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchTechLab", "Teacher");
            Directory.CreateDirectory(dir);
            var cfg = new
            {
                TutorDisplayName,
                LessonTitle,
                LessonObjectives,
                TeacherRoomName,
                RoomSecurityKey,
                DirectLanPort,
                EnableInternetGateway,
                GatewayHost,
                GatewayPort,
                BroadcastFps
            };
            File.WriteAllText(Path.Combine(dir, "gateway_config.json"),
                System.Text.Json.JsonSerializer.Serialize(cfg, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }

        string gwState = EnableInternetGateway ? $"Gateway {GatewayHost}:{GatewayPort}" : "LAN trực tiếp";
        RoomSaveFeedback = $"Đã lưu cấu hình Phòng \"{TeacherRoomName}\" ({gwState}, {BroadcastFps} FPS) thành công!";
        StatusBanner = RoomSaveFeedback;
    }

    // ==================== STUDENT TOOLBAR TOGGLE ====================
    [RelayCommand]
    private async Task ToggleStudentToolbarAsync()
    {
        if (!EnsureLoggedIn()) return;
        IsStudentToolbarEnabled = !IsStudentToolbarEnabled;
        var targets = GetTargetDeviceIdsOrAllOnline();
        if (targets.Count == 0)
        {
            StatusBanner = IsStudentToolbarEnabled ? "Đã bật Toolbar học sinh (sẽ áp dụng khi có máy kết nối)." : "Đã tắt Toolbar học sinh.";
            return;
        }
        string payload = IsStudentToolbarEnabled
            ? $"SHOW|{LessonTitle}|{LessonTimerDisplay}"
            : "HIDE";
        var res = await _server.SendNotificationAsync(CurrentSession!, targets, "__TTL_TOOLBAR__", payload);
        ApplyResults(IsStudentToolbarEnabled ? "Bật Toolbar học sinh" : "Tắt Toolbar học sinh", res);
    }

    // ==================== FLOOR PLAN DESIGNER ====================
    [RelayCommand]
    private void AutoArrangeFloorPlan()
    {
        const int cols = 6;
        for (int i = 0; i < Machines.Count; i++)
        {
            Machines[i].FloorX = 24 + (i % cols) * 180;
            Machines[i].FloorY = 24 + (i / cols) * 110;
        }
        StatusBanner = "Đã tự động sắp xếp sơ đồ lớp gọn gàng.";
    }

    [RelayCommand]
    private void SaveFloorPlan()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchTechLab", "Teacher");
            Directory.CreateDirectory(dir);
            var coords = Machines.ToDictionary(m => m.DeviceId, m => new { m.FloorX, m.FloorY });
            File.WriteAllText(Path.Combine(dir, "classroom_layout.json"),
                System.Text.Json.JsonSerializer.Serialize(coords, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            StatusBanner = $"Đã lưu sơ đồ lớp ({Machines.Count} máy).";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Không thể lưu sơ đồ lớp: {ex.Message}";
        }
    }

    // ==================== BLOCKED WEBSITES & APPS INTERACTIVE LISTS ====================
    [RelayCommand]
    private void AddBlockedWebsite()
    {
        string domain = (NewBlockedWebsite ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(domain)) return;
        if (!BlockedWebsites.Any(w => w.Equals(domain, StringComparison.OrdinalIgnoreCase)))
            BlockedWebsites.Add(domain);
        NewBlockedWebsite = string.Empty;
        WebsiteListText = string.Join(Environment.NewLine, BlockedWebsites);
    }

    [RelayCommand]
    private void RemoveBlockedWebsite()
    {
        if (SelectedBlockedWebsite is null) return;
        BlockedWebsites.Remove(SelectedBlockedWebsite);
        SelectedBlockedWebsite = null;
        WebsiteListText = string.Join(Environment.NewLine, BlockedWebsites);
    }

    [RelayCommand]
    private async Task ApplyBlockedWebsitesAsync()
    {
        InternetMode = InternetPolicyMode.BlockList;
        WebsiteListText = string.Join(Environment.NewLine, BlockedWebsites);
        await ApplyInternetPolicyAsync();
    }

    [RelayCommand]
    private void AddBlockedApp()
    {
        string app = (NewBlockedApp ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(app)) return;
        if (!BlockedApps.Any(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)))
            BlockedApps.Add(app);
        NewBlockedApp = string.Empty;
        AppListText = string.Join(Environment.NewLine, BlockedApps);
    }

    [RelayCommand]
    private void RemoveBlockedApp()
    {
        if (SelectedBlockedApp is null) return;
        BlockedApps.Remove(SelectedBlockedApp);
        SelectedBlockedApp = null;
        AppListText = string.Join(Environment.NewLine, BlockedApps);
    }

    [RelayCommand]
    private async Task ApplyBlockedAppsAsync()
    {
        AppPolicyMode = ApplicationPolicyMode.BlockList;
        AppListText = string.Join(Environment.NewLine, BlockedApps);
        await ApplyApplicationPolicyAsync();
    }

    [RelayCommand]
    private async Task MuteStudentAudioAsync()
    {
        MuteAudio = true;
        await ApplyDeviceControlAsync();
    }

    [RelayCommand]
    private async Task UnmuteStudentAudioAsync()
    {
        MuteAudio = false;
        await ApplyDeviceControlAsync();
    }

    // ==================== MULTI-TEACHER GOOGLE ACCOUNT & ADMIN REGISTRY ====================
    private static string GoogleSettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TouchTechLab", "google_auth_settings.json");

    private void LoadGoogleAuthSettingsAndProfile()
    {
        try
        {
            if (File.Exists(GoogleSettingsPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(GoogleSettingsPath));
                var r = doc.RootElement;
                if (r.TryGetProperty("GoogleOAuthClientId", out var cid)) GoogleOAuthClientId = cid.GetString() ?? "";
                if (r.TryGetProperty("GoogleOAuthClientSecret", out var cs)) GoogleOAuthClientSecret = cs.GetString() ?? "";
                if (r.TryGetProperty("CloudRegistryUrl", out var cu)) CloudRegistryUrl = cu.GetString() ?? "";
                if (r.TryGetProperty("CurrentTeacherEmail", out var em)) CurrentTeacherEmail = em.GetString() ?? "";
                if (r.TryGetProperty("CurrentSchoolName", out var sc)) CurrentSchoolName = sc.GetString() ?? "";
                if (r.TryGetProperty("CurrentProvince", out var pr)) CurrentProvince = pr.GetString() ?? "";
            }
        }
        catch { }
    }

    [RelayCommand]
    private void SaveGoogleAuthSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(GoogleSettingsPath)!);
            var obj = new
            {
                GoogleOAuthClientId,
                GoogleOAuthClientSecret,
                CloudRegistryUrl,
                CurrentTeacherEmail,
                CurrentSchoolName,
                CurrentProvince
            };
            File.WriteAllText(GoogleSettingsPath, JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
            StatusBanner = "Đã lưu cấu hình Google OAuth & Đồng bộ quản trị.";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi lưu cấu hình Google: {ex.Message}";
        }
    }

    public async Task RegisterOrUpdateGoogleTeacherAsync(
        string googleEmail,
        string googleSub,
        string displayName,
        string roomName,
        string schoolName,
        string province)
    {
        string cleanEmail = googleEmail.Trim();
        string cleanRoom = string.IsNullOrWhiteSpace(roomName) ? "PHONG-MAY-01" : roomName.Trim();
        string cleanName = string.IsNullOrWhiteSpace(displayName) ? cleanEmail : displayName.Trim();

        var existing = _server.Database.FindUserByGoogleEmail(cleanEmail);
        var account = existing is not null
            ? existing with
            {
                DisplayName = cleanName,
                GoogleEmail = cleanEmail,
                GoogleSubjectId = string.IsNullOrWhiteSpace(googleSub) ? existing.GoogleSubjectId : googleSub,
                AssignedRoomName = cleanRoom,
                SchoolName = schoolName.Trim(),
                Province = province.Trim(),
                MaxManagedLabs = 1,
                LastLoginAtUtc = DateTime.UtcNow
            }
            : new UserAccount
            {
                UserId = Guid.NewGuid().ToString("N"),
                Username = cleanEmail,
                DisplayName = cleanName,
                Role = UserRole.Teacher,
                PasswordHash = PasswordHasher.HashPassword(Guid.NewGuid().ToString("N")),
                IsActive = true,
                GoogleEmail = cleanEmail,
                GoogleSubjectId = googleSub,
                AssignedRoomName = cleanRoom,
                SchoolName = schoolName.Trim(),
                Province = province.Trim(),
                MaxManagedLabs = 1,
                CreatedAtUtc = DateTime.UtcNow,
                LastLoginAtUtc = DateTime.UtcNow
            };

        _server.Database.UpsertUser(account);

        CurrentTeacherEmail = account.GoogleEmail;
        CurrentSchoolName = account.SchoolName;
        CurrentProvince = account.Province;
        TeacherRoomName = account.AssignedRoomName;
        SaveTeacherRoomName();

        // Giữ nguyên quyền SuperAdmin nếu đang ở chế độ Admin, ngược lại đăng nhập phiên Giáo viên
        if (CurrentSession is null || CurrentSession.Role != UserRole.SuperAdmin)
        {
            CurrentSession = new AuthenticatedSession(
                Guid.NewGuid().ToString("N"),
                account.UserId,
                account.Username,
                account.DisplayName,
                account.Role,
                RbacPolicy.GetPermissionsForRole(account.Role),
                DateTime.UtcNow);
        }
        else
        {
            CurrentSession = CurrentSession with { DisplayName = account.DisplayName };
        }

        SaveGoogleAuthSettings();
        ReloadRegisteredTeachersFromDb();

        if (!string.IsNullOrWhiteSpace(CloudRegistryUrl))
        {
            var svc = new GoogleAuthService();
            await svc.SyncTeacherToCloudAsync(CloudRegistryUrl, account);
        }

        StatusBanner = $"Đã cập nhật hồ sơ {account.DisplayName} ({account.GoogleEmail}) — Phòng: {account.AssignedRoomName}, Trường: {account.SchoolName} ({account.Province}).";
    }

    private void ReloadRegisteredTeachersFromDb()
    {
        var users = _server.Database.GetUsers();
        RegisteredTeachers.Clear();
        foreach (var u in users)
        {
            RegisteredTeachers.Add(u);
        }
        TotalRegisteredTeachersCount = RegisteredTeachers.Count;
        ActiveTeacherRoomsCount = RegisteredTeachers.Count(u => u.IsActive && !string.IsNullOrWhiteSpace(u.AssignedRoomName));
        DistinctSchoolsCount = RegisteredTeachers
            .Where(u => !string.IsNullOrWhiteSpace(u.SchoolName))
            .Select(u => u.SchoolName.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
    }

    [RelayCommand]
    private async Task RefreshRegisteredTeachersAsync()
    {
        if (!string.IsNullOrWhiteSpace(CloudRegistryUrl))
        {
            var svc = new GoogleAuthService();
            var cloudUsers = await svc.FetchCloudTeachersAsync(CloudRegistryUrl);
            foreach (var cu in cloudUsers)
            {
                if (!string.IsNullOrWhiteSpace(cu.GoogleEmail) && _server.Database.FindUserByGoogleEmail(cu.GoogleEmail) is null)
                {
                    _server.Database.UpsertUser(cu);
                }
            }
        }
        ReloadRegisteredTeachersFromDb();
        StatusBanner = $"Đã cập nhật danh sách quản trị: {TotalRegisteredTeachersCount} tài khoản đã đăng ký.";
    }

    [RelayCommand]
    private void ToggleSelectedTeacherActive()
    {
        if (!EnsureLoggedIn() || SelectedRegisteredTeacher is null) return;
        if (SelectedRegisteredTeacher.Role == UserRole.SuperAdmin)
        {
            StatusBanner = "Không thể khóa tài khoản SuperAdmin mặc định.";
            return;
        }
        bool next = !SelectedRegisteredTeacher.IsActive;
        _server.Database.SetUserActive(SelectedRegisteredTeacher.UserId, next);
        ReloadRegisteredTeachersFromDb();
        StatusBanner = next ? "Đã mở khóa tài khoản giáo viên." : "Đã khóa tài khoản giáo viên.";
    }

    [RelayCommand]
    private void DeleteSelectedTeacher()
    {
        if (!EnsureLoggedIn() || SelectedRegisteredTeacher is null) return;
        if (SelectedRegisteredTeacher.Role == UserRole.SuperAdmin)
        {
            StatusBanner = "Không thể xóa tài khoản SuperAdmin mặc định.";
            return;
        }
        string name = SelectedRegisteredTeacher.DisplayName;
        _server.Database.DeleteUser(SelectedRegisteredTeacher.UserId);
        ReloadRegisteredTeachersFromDb();
        StatusBanner = $"Đã xóa tài khoản '{name}'.";
    }

    private bool EnsureLoggedIn()
    {
        if (CurrentSession is null)
        {
            StatusBanner = "Vui lòng đăng nhập tài khoản trước khi thực hiện lệnh.";
            return false;
        }
        return true;
    }

    private void ApplyResults(string label, List<CommandExecutionResult> results)
    {
        LastCommandResults.Clear();
        foreach (var r in results) LastCommandResults.Add(r);
        int ok = results.Count(r => r.Succeeded);
        StatusBanner = $"{label}: Thành công {ok}/{results.Count} máy.";
        RefreshAuditLogs();
    }
}
