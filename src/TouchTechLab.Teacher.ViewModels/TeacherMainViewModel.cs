using System.Collections.ObjectModel;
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
    [ObservableProperty] private int _floorX;
    [ObservableProperty] private int _floorY;
    [ObservableProperty] private string _deepFreezeLabel = "Không cài";
    [ObservableProperty] private byte[]? _latestThumbnailBytes;

    public string StatusDisplay => Status switch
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
            LoggedInUser = t.LoggedInUser;
            OperatingSystem = t.OperatingSystem;
            CpuUsagePercent = t.CpuUsagePercent;
            RamSummary = $"{t.RamUsedMb / 1024.0:0.0} / {t.RamTotalMb / 1024.0:0.0} GB";
            DriveCSummary = t.DriveC is null ? "-" : $"{t.DriveC.FreeBytes / (1024.0 * 1024 * 1024):0.0} GB trống ({t.DriveC.UsedPercent:0}%)";
            DriveDSummary = t.DriveD is null ? "-" : $"{t.DriveD.FreeBytes / (1024.0 * 1024 * 1024):0.0} GB trống ({t.DriveD.UsedPercent:0}%)";
            ActiveApp = string.IsNullOrWhiteSpace(t.ActiveProcessName) ? "-" : t.ActiveProcessName;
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
/// Light/Dark Mode, Grid/List/FloorPlan views, Quick Actions, and live server integration.
/// </summary>
public sealed partial class TeacherMainViewModel : ObservableObject
{
    private readonly TeacherServer _server;
    private readonly Action<Action> _uiDispatch;

    [ObservableProperty] private AuthenticatedSession? _currentSession;
    [ObservableProperty] private bool _isDarkMode;
    [ObservableProperty] private NavigationSection _activeSection = NavigationSection.Overview;
    [ObservableProperty] private ScreenViewMode _viewMode = ScreenViewMode.Grid;
    [ObservableProperty] private LabRoom? _selectedLab;
    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private string _statusBanner = "Hệ thống TouchTech Lab đã sẵn sàng.";
    [ObservableProperty] private MultiControlSessionState _multiControlState = MultiControlSessionState.Idle;
    [ObservableProperty] private bool _isBroadcasting;
    [ObservableProperty] private int _onlineCount;
    [ObservableProperty] private int _lockedCount;
    [ObservableProperty] private int _offlineCount;
    [ObservableProperty] private int _selectedCount;

    // Policy editor properties (bound directly to real commands)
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

    public ObservableCollection<NavigationItemViewModel> NavigationItems { get; } = new();
    public ObservableCollection<LabRoom> Labs { get; } = new();
    public ObservableCollection<StudentMachineItemViewModel> Machines { get; } = new();
    public ObservableCollection<LabModeProfile> LabModes { get; } = new();
    public ObservableCollection<AuditLogEntry> AuditLogs { get; } = new();
    public ObservableCollection<HelpRequest> HelpRequests { get; } = new();
    public ObservableCollection<ChatMessage> ChatMessages { get; } = new();
    public ObservableCollection<WallpaperLibraryItem> Wallpapers { get; } = new();
    public ObservableCollection<ApprovedSoftwarePackage> ApprovedPackages { get; } = new();
    public ObservableCollection<CommandExecutionResult> LastCommandResults { get; } = new();

    public TeacherServer Server => _server;

    public TeacherMainViewModel(TeacherServer server, Action<Action>? uiDispatch = null)
    {
        _server = server;
        _uiDispatch = uiDispatch ?? (a => a());

        BuildNavigationItems();
        WireServerEvents();
        RefreshAllData();
    }

    private void BuildNavigationItems()
    {
        NavigationItems.Clear();
        (NavigationSection Section, string Title, string Glyph, string Category)[] items =
        {
            (NavigationSection.Overview, "Tổng quan", "🏠", "Chính"),
            (NavigationSection.Labs, "Phòng máy", "🖥️", "Chính"),
            (NavigationSection.Monitoring, "Giám sát", "👁️", "Điều hành"),
            (NavigationSection.RemoteControl, "Điều khiển từ xa", "🖱️", "Điều hành"),
            (NavigationSection.MultiControl, "Đồng bộ thao tác", "⚡", "Điều hành"),
            (NavigationSection.Broadcast, "Trình chiếu", "📽️", "Điều hành"),
            (NavigationSection.Internet, "Internet", "🌐", "Chính sách"),
            (NavigationSection.Applications, "Ứng dụng", "📦", "Chính sách"),
            (NavigationSection.SoftwareDeployment, "Cài đặt phần mềm", "💿", "Chính sách"),
            (NavigationSection.Wallpaper, "Hình nền", "🖼️", "Cấu hình"),
            (NavigationSection.Browser, "Trình duyệt", "🧭", "Cấu hình"),
            (NavigationSection.Devices, "Thiết bị", "🔌", "Cấu hình"),
            (NavigationSection.Files, "Gửi và thu bài", "📂", "Giảng dạy"),
            (NavigationSection.Communication, "Giao tiếp", "💬", "Giảng dạy"),
            (NavigationSection.Exams, "Kiểm tra", "📝", "Giảng dạy"),
            (NavigationSection.AuditLogs, "Nhật ký", "📜", "Hệ thống"),
            (NavigationSection.Administration, "Quản trị", "🛡️", "Hệ thống"),
            (NavigationSection.Updates, "Cập nhật", "🔄", "Hệ thống"),
            (NavigationSection.Settings, "Cài đặt", "⚙️", "Hệ thống")
        };

        foreach (var item in items)
        {
            NavigationItems.Add(new NavigationItemViewModel
            {
                Section = item.Section,
                Title = item.Title,
                IconGlyph = item.Glyph,
                Category = item.Category
            });
        }
    }

    private void WireServerEvents()
    {
        _server.DeviceUpdated += dev => _uiDispatch(() => UpsertMachineVm(dev));
        _server.ScreenFrameReceived += frame => _uiDispatch(() =>
        {
            var vm = Machines.FirstOrDefault(m => m.DeviceId == frame.DeviceId);
            if (vm is not null && !string.IsNullOrEmpty(frame.ImageBase64))
            {
                try { vm.LatestThumbnailBytes = Convert.FromBase64String(frame.ImageBase64); } catch { }
            }
        });
        _server.ChatMessageReceived += msg => _uiDispatch(() => ChatMessages.Add(msg));
        _server.HelpRequestReceived += req => _uiDispatch(() =>
        {
            HelpRequests.Insert(0, req);
            StatusBanner = $"Yêu cầu trợ giúp mới từ {req.MachineName} ({req.StudentName}): {req.Message}";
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
    }

    [RelayCommand]
    public void RefreshMachines()
    {
        var devices = _server.GetDevices(SelectedLab?.LabId, SearchQuery);
        Machines.Clear();
        foreach (var d in devices)
        {
            var vm = new StudentMachineItemViewModel { DeviceId = d.DeviceId };
            vm.UpdateFrom(d);
            Machines.Add(vm);
        }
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
        if (SelectedLab is not null && !string.Equals(device.LabId, SelectedLab.LabId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var existing = Machines.FirstOrDefault(m => m.DeviceId == device.DeviceId);
        if (existing is null)
        {
            var vm = new StudentMachineItemViewModel { DeviceId = device.DeviceId };
            vm.UpdateFrom(device);
            Machines.Add(vm);
        }
        else
        {
            existing.UpdateFrom(device);
        }
        RecalculateCounters();
    }

    private void RecalculateCounters()
    {
        OnlineCount = Machines.Count(m => m.Status == MachineStatus.Online);
        LockedCount = Machines.Count(m => m.Status == MachineStatus.Locked);
        OfflineCount = Machines.Count(m => m.Status == MachineStatus.Offline);
        SelectedCount = Machines.Count(m => m.IsSelected);
    }

    public List<string> GetTargetDeviceIdsOrAllOnline()
    {
        var selected = Machines.Where(m => m.IsSelected).Select(m => m.DeviceId).ToList();
        return selected.Count > 0 ? selected : Machines.Select(m => m.DeviceId).ToList();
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
        if (section == NavigationSection.AuditLogs) RefreshAuditLogs();
    }

    // --- Quick Actions & Core Commands (All wired to real TeacherServer!) ---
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
        var results = await _server.UnlockAllAsync(CurrentSession!, SelectedLab?.LabId);
        ApplyResults("Mở khóa tất cả máy", results);
    }

    [RelayCommand]
    private async Task StartMultiControlAsync()
    {
        if (!EnsureLoggedIn()) return;
        string sid = await _server.StartMultiControlAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(),
            string.IsNullOrWhiteSpace(MultiControlRequiredApp) ? null : MultiControlRequiredApp);
        StatusBanner = $"Đã bắt đầu phiên Multi-Control ({sid[..8]}). Nhấn nút Dừng khẩn cấp để ngắt ngay.";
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
        StatusBanner = "ĐÃ DỪNG KHẨN CẤP MULTI-CONTROL trên toàn bộ máy đã chọn.";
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
            ApplyResults("Bắt đầu trình chiếu màn hình giáo viên", res);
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
        ApplyResults($"Áp dụng chính sách Internet ({InternetMode})", res);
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
        ApplyResults($"Áp dụng chính sách ứng dụng ({AppPolicyMode})", res);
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
        ApplyResults($"Chính sách chặn cài đặt ({DriveBlockMode} / {DriveEnforcementMode})", res);
    }

    [RelayCommand]
    private async Task RollbackInstallRestrictionAsync()
    {
        if (!EnsureLoggedIn()) return;
        var res = await _server.RollbackInstallRestrictionPolicyAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline());
        ApplyResults("Khôi phục chính sách chặn cài đặt ổ C/D", res);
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
        ApplyResults("Cài đặt hình nền hàng loạt", res);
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
        ApplyResults("Cấu hình trình duyệt Chrome & Edge", res);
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
        ApplyResults("Áp dụng chính sách thiết bị (giữ nguyên phím/chuột USB)", res);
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
        var res = await _server.SendNotificationAsync(CurrentSession!, GetTargetDeviceIdsOrAllOnline(), "Thông báo từ Giáo viên", AnnouncementText);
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
        ApplyResults("Gửi yêu cầu điểm danh", res);
    }

    [RelayCommand]
    private void PickRandomStudent()
    {
        if (!EnsureLoggedIn() || SelectedLab is null) return;
        var picked = _server.PickRandomOnlineStudent(CurrentSession!, SelectedLab.LabId);
        StatusBanner = picked is null
            ? "Không có máy học sinh trực tuyến để chọn ngẫu nhiên."
            : $"Học sinh được chọn ngẫu nhiên: {picked.MachineName} ({picked.LatestTelemetry?.LoggedInUser ?? picked.IpAddress})";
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
        StatusBanner = $"Đã tạo phòng máy mới: {lab.Name}.";
    }

    [RelayCommand]
    private void GenerateEmergencyRecoveryCode()
    {
        if (!EnsureLoggedIn() || string.IsNullOrWhiteSpace(RecoveryDeviceId) || string.IsNullOrWhiteSpace(RecoveryChallengeNonce))
        {
            StatusBanner = "Vui lòng nhập Mã thiết bị và Chuỗi thử thách (Challenge).";
            return;
        }
        try
        {
            GeneratedRecoveryCode = _server.GenerateEmergencyRecoveryCode(CurrentSession!, RecoveryDeviceId.Trim(), RecoveryChallengeNonce.Trim());
            StatusBanner = $"Đã sinh mã phục hồi khẩn cấp cho {RecoveryDeviceId}: {GeneratedRecoveryCode}";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Lỗi sinh mã phục hồi: {ex.Message}";
        }
    }

    private bool EnsureLoggedIn()
    {
        if (CurrentSession is null)
        {
            StatusBanner = "Vui lòng đăng nhập tài khoản quản trị hoặc giáo viên trước khi thực hiện lệnh.";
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
