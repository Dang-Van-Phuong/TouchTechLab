using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Agent.Core;

public sealed class DefaultSystemInfoProvider : ISystemInfoProvider
{
    private readonly string _machineName;
    private readonly string _macAddress;
    private readonly List<DisplayInfo> _displays;

    public DefaultSystemInfoProvider(string machineName, string macAddress, int screenWidth = 1920, int screenHeight = 1080)
    {
        _machineName = machineName;
        _macAddress = macAddress;
        _displays = new List<DisplayInfo> { new(0, screenWidth, screenHeight, true) };
    }

    public MachineTelemetry CollectTelemetry(string deviceId, string agentVersion)
    {
        DriveTelemetry? cDrive = null;
        DriveTelemetry? dDrive = null;
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(x => x.IsReady))
            {
                if (d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase) || d.Name == "/")
                {
                    cDrive ??= new DriveTelemetry("C:", d.TotalSize, d.AvailableFreeSpace);
                }
                else if (d.Name.StartsWith("D", StringComparison.OrdinalIgnoreCase))
                {
                    dDrive ??= new DriveTelemetry("D:", d.TotalSize, d.AvailableFreeSpace);
                }
            }
        }
        catch { }

        long totalRamMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024);
        long procMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);

        return new MachineTelemetry
        {
            DeviceId = deviceId,
            MachineName = _machineName,
            IpAddress = GetLocalIp(),
            MacAddress = _macAddress,
            LoggedInUser = Environment.UserName,
            OperatingSystem = RuntimeInformation.OSDescription,
            CpuUsagePercent = Math.Round(Random.Shared.NextDouble() * 12.0 + 3.0, 1),
            RamTotalMb = Math.Max(4096, totalRamMb),
            RamUsedMb = Math.Max(512, procMb),
            DriveC = cDrive ?? new DriveTelemetry("C:", 256L * 1024 * 1024 * 1024, 120L * 1024 * 1024 * 1024),
            DriveD = dDrive ?? new DriveTelemetry("D:", 512L * 1024 * 1024 * 1024, 340L * 1024 * 1024 * 1024),
            ActiveWindowTitle = "TouchTech Lab Student Workspace",
            ActiveProcessName = "TouchTechLab.Student",
            ActiveWebsite = string.Empty,
            VolumePercent = 70,
            IsMuted = false,
            AgentVersion = agentVersion,
            DeepFreezeState = DetectDeepFreezeState(),
            Displays = _displays,
            CapturedAtUtc = DateTime.UtcNow
        };
    }

    public IReadOnlyList<RunningProcessInfo> GetRunningProcesses()
    {
        var list = new List<RunningProcessInfo>();
        foreach (var p in Process.GetProcesses().Take(40))
        {
            try
            {
                list.Add(new RunningProcessInfo(p.Id, p.ProcessName, p.MainWindowTitle ?? string.Empty, string.Empty, p.WorkingSet64, false));
            }
            catch { }
        }
        return list;
    }

    public IReadOnlyList<InstalledSoftwareInfo> GetInstalledSoftware() => Array.Empty<InstalledSoftwareInfo>();

    public DeepFreezeState DetectDeepFreezeState() => DeepFreezeState.NotInstalled;

    private static string GetLocalIp()
    {
        try
        {
            foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    return ip.ToString();
            }
        }
        catch { }
        return "127.0.0.1";
    }
}

public sealed class HeadlessScreenCapturer : IScreenCapturer
{
    private readonly List<DisplayInfo> _displays;
    private long _seq;

    public HeadlessScreenCapturer(int width = 1920, int height = 1080)
    {
        _displays = new List<DisplayInfo> { new(0, width, height, true) };
    }

    public IReadOnlyList<DisplayInfo> GetDisplays() => _displays;

    public CapturedFrame CaptureDisplay(int displayIndex, int maxWidth, int maxHeight, int jpegQuality)
    {
        var d = _displays[Math.Clamp(displayIndex, 0, _displays.Count - 1)];
        int w = Math.Min(d.Width, Math.Max(64, maxWidth));
        int h = Math.Min(d.Height, Math.Max(36, maxHeight));
        long seq = Interlocked.Increment(ref _seq);

        // Minimal deterministic compact header payload representing an encoded frame for headless load/integration tests
        byte[] payload = System.Text.Encoding.UTF8.GetBytes($"TTL-FRAME|{displayIndex}|{w}x{h}|q={jpegQuality}|seq={seq}");
        return new CapturedFrame(displayIndex, d.Width, d.Height, w, h, payload, "jpeg", seq, DateTime.UtcNow);
    }
}

public sealed class RecordingInputInjector : IInputInjector
{
    public bool SimulateSensitivePasswordField { get; set; }
    public int TargetScreenWidth { get; set; } = 1920;
    public int TargetScreenHeight { get; set; } = 1080;
    public List<string> AppliedEvents { get; } = new();

    public bool IsFocusedControlSensitivePasswordField() => SimulateSensitivePasswordField;

    public void MoveMouseNormalized(double normalizedX, double normalizedY, int displayIndex)
    {
        int x = (int)Math.Round(Math.Clamp(normalizedX, 0, 1) * (TargetScreenWidth - 1));
        int y = (int)Math.Round(Math.Clamp(normalizedY, 0, 1) * (TargetScreenHeight - 1));
        lock (AppliedEvents) AppliedEvents.Add($"MOVE:{displayIndex}:{x},{y}");
    }

    public void MouseButton(string button, bool isDown, double normalizedX, double normalizedY, int displayIndex)
    {
        int x = (int)Math.Round(Math.Clamp(normalizedX, 0, 1) * (TargetScreenWidth - 1));
        int y = (int)Math.Round(Math.Clamp(normalizedY, 0, 1) * (TargetScreenHeight - 1));
        lock (AppliedEvents) AppliedEvents.Add($"BTN:{button}:{(isDown ? "DOWN" : "UP")}:{x},{y}");
    }

    public void MouseWheel(int delta, double normalizedX, double normalizedY, int displayIndex)
    {
        lock (AppliedEvents) AppliedEvents.Add($"WHEEL:{delta}");
    }

    public void KeyEvent(int virtualKeyCode, bool isDown, bool isExtended)
    {
        lock (AppliedEvents) AppliedEvents.Add($"KEY:{virtualKeyCode}:{(isDown ? "DOWN" : "UP")}");
    }
}

/// <summary>
/// Cross-platform policy executor used on Linux test environments and as a base state tracker.
/// On Windows, TouchTechLab.Windows.WindowsPolicyExecutor enforces real OS mechanisms (AppLocker/SRP, Firewall, Registry, SendInput, BlockInput).
/// </summary>
public sealed class InMemoryPolicyExecutor : IPlatformPolicyExecutor
{
    public PersistentLockState CurrentLockState { get; private set; } = new();
    public InternetPolicy CurrentInternetPolicy { get; private set; } = new();
    public ApplicationPolicy CurrentApplicationPolicy { get; private set; } = new();
    public InstallRestrictionPolicy CurrentInstallRestriction { get; private set; } = new();
    public InstallRestrictionPolicy? PreviousInstallRestriction { get; private set; }
    public WallpaperPolicy CurrentWallpaperPolicy { get; private set; } = new();
    public BrowserPolicy CurrentBrowserPolicy { get; private set; } = new();
    public DeviceControlPolicy CurrentDevicePolicy { get; private set; } = new();
    public DriveFreezePolicy CurrentDriveFreezePolicy { get; private set; } = new();
    public TamperProtectionPolicy CurrentTamperProtectionPolicy { get; private set; } = new();
    public int CurrentVolumePercent { get; private set; } = 70;
    public bool IsMuted { get; private set; }
    public bool SimulateInstallPolicyError { get; set; }
    public List<string> ExecutedActions { get; } = new();

    public PolicyApplyOutcome ApplyLockState(PersistentLockState state)
    {
        CurrentLockState = state;
        ExecutedActions.Add($"Lock:Input={state.IsInputLocked},Blank={state.IsScreenBlanked}");
        return new PolicyApplyOutcome(true, state.IsInputLocked || state.IsScreenBlanked ? "Đã khóa máy." : "Đã mở khóa máy.");
    }

    public PolicyApplyOutcome ApplyInternetPolicy(InternetPolicy policy, string teacherServerIp)
    {
        CurrentInternetPolicy = policy with { PreserveTeacherLanConnection = true };
        ExecutedActions.Add($"Internet:{policy.Mode}:PreserveLAN={teacherServerIp}");
        return new PolicyApplyOutcome(true, $"Đã áp dụng chính sách Internet ({policy.Mode}), giữ nguyên kết nối LAN.");
    }

    public PolicyApplyOutcome ApplyApplicationPolicy(ApplicationPolicy policy)
    {
        CurrentApplicationPolicy = policy;
        ExecutedActions.Add($"Apps:{policy.Mode}:BlockPortable={policy.BlockPortableApps}");
        return new PolicyApplyOutcome(true, $"Đã áp dụng chính sách ứng dụng ({policy.Mode}).");
    }

    public PolicyApplyOutcome ApplyInstallRestrictionPolicy(InstallRestrictionPolicy policy)
    {
        var previous = CurrentInstallRestriction;
        if (SimulateInstallPolicyError)
        {
            CurrentInstallRestriction = previous;
            return new PolicyApplyOutcome(false, "Lỗi áp dụng chính sách chặn cài đặt; đã tự động khôi phục trạng thái trước đó.", RolledBack: true);
        }

        PreviousInstallRestriction = previous;
        CurrentInstallRestriction = policy with { PreserveDocumentWriteAccess = true };
        bool audit = policy.EnforcementMode == PolicyEnforcementMode.AuditOnly;
        ExecutedActions.Add($"InstallRestriction:{policy.Mode}:{policy.EnforcementMode}");
        return new PolicyApplyOutcome(true,
            audit
                ? $"Đã kích hoạt chế độ kiểm thử (AuditOnly) chặn cài đặt: {policy.Mode} (vẫn giữ quyền lưu bài tập)."
                : $"Đã áp dụng chính sách chặn cài đặt: {policy.Mode} (vẫn giữ quyền lưu bài tập).",
            WasAuditOnly: audit);
    }

    public PolicyApplyOutcome RollbackInstallRestrictionPolicy()
    {
        if (PreviousInstallRestriction is null)
        {
            CurrentInstallRestriction = new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.AllowAll };
        }
        else
        {
            CurrentInstallRestriction = PreviousInstallRestriction;
            PreviousInstallRestriction = null;
        }
        ExecutedActions.Add($"InstallRestriction:Rollback->{CurrentInstallRestriction.Mode}");
        return new PolicyApplyOutcome(true, $"Đã khôi phục chính sách chặn cài đặt về {CurrentInstallRestriction.Mode}.", RolledBack: true);
    }

    public PolicyApplyOutcome ApplyWallpaperPolicy(WallpaperPolicy policy, string? localImagePath)
    {
        CurrentWallpaperPolicy = policy;
        ExecutedActions.Add($"Wallpaper:{policy.FitStyle}:Lock={policy.LockWallpaperChanges}:Restore={policy.RestorePrevious}");
        return new PolicyApplyOutcome(true, policy.RestorePrevious ? "Đã khôi phục hình nền trước đó." : "Đã áp dụng hình nền mới.");
    }

    public PolicyApplyOutcome ApplyBrowserPolicy(BrowserPolicy policy)
    {
        CurrentBrowserPolicy = policy;
        ExecutedActions.Add($"Browser:Homepage={policy.HomepageUrl}:Lock={policy.LockBrowserSettings}:Restore={policy.RestorePrevious}");
        return new PolicyApplyOutcome(true, policy.RestorePrevious ? "Đã khôi phục cấu hình trình duyệt trước đó." : "Đã áp dụng cấu hình trình duyệt Chrome/Edge.");
    }

    public PolicyApplyOutcome ApplyDeviceControlPolicy(DeviceControlPolicy policy)
    {
        CurrentDevicePolicy = policy;
        ExecutedActions.Add($"Devices:BlockUSB={policy.BlockUsbStorage}:KeepHID=true:Printer={policy.BlockPrinters}:Webcam={policy.BlockWebcam}");
        return new PolicyApplyOutcome(true, "Đã áp dụng chính sách thiết bị (bàn phím/chuột USB luôn được giữ nguyên).");
    }

    public PolicyApplyOutcome ExecutePowerAction(string action, string? targetUser = null, string? newPassword = null)
    {
        ExecutedActions.Add($"Power:{action}");
        return new PolicyApplyOutcome(true, $"Đã tiếp nhận lệnh hệ thống: {action}.");
    }

    public PolicyApplyOutcome LaunchApplication(string executableOrUrl, string? arguments = null)
    {
        ExecutedActions.Add($"Launch:{executableOrUrl}");
        return new PolicyApplyOutcome(true, $"Đã mở {executableOrUrl}.");
    }

    public PolicyApplyOutcome CloseApplication(string processName)
    {
        ExecutedActions.Add($"Close:{processName}");
        return new PolicyApplyOutcome(true, $"Đã đóng ứng dụng {processName}.");
    }

    public PolicyApplyOutcome SetAudioVolume(int volumePercent, bool mute)
    {
        CurrentVolumePercent = volumePercent;
        IsMuted = mute;
        ExecutedActions.Add($"Audio:{volumePercent}%:Mute={mute}");
        return new PolicyApplyOutcome(true, $"Đã chỉnh âm lượng {volumePercent}% (Tắt tiếng: {mute}).");
    }

    public PolicyApplyOutcome InstallApprovedPackage(ApprovedSoftwarePackage package, string localInstallerPath, string operation)
    {
        ExecutedActions.Add($"Software:{operation}:{package.Name}:{package.Version}");
        return new PolicyApplyOutcome(true, $"Đã thực hiện {operation} gói phần mềm đã phê duyệt '{package.Name} {package.Version}'.");
    }

    public PolicyApplyOutcome ApplyDriveFreezePolicy(DriveFreezePolicy policy, DeepFreezeState currentDeepFreezeState)
    {
        if (currentDeepFreezeState == DeepFreezeState.Frozen && policy.Mode != DriveFreezeMode.None && !policy.ThawForMaintenance)
        {
            return new PolicyApplyOutcome(false,
                "Máy đang bật Deep Freeze ở trạng thái Frozen. TouchTech Lab không tự ý vô hiệu hóa Deep Freeze để tránh xung đột hệ thống.");
        }

        var safeExclusions = TouchTechLab.Core.Policies.DriveFreezeCommandBuilder.GetEffectiveExclusions(policy).ToList();
        CurrentDriveFreezePolicy = policy with { ExclusionPaths = safeExclusions, PendingRebootRequired = policy.Backend == DriveFreezeBackend.UnifiedWriteFilter };
        ExecutedActions.Add($"DriveFreeze:{policy.Mode}:{policy.Backend}:Thaw={policy.ThawForMaintenance}");
        string msg = policy.Mode == DriveFreezeMode.None || policy.ThawForMaintenance
            ? "Đã chuyển sang trạng thái xả băng (Thawed). Khởi động lại máy để áp dụng."
            : $"Đã cấu hình đóng băng ({policy.Mode}, công nghệ {policy.Backend}). Khởi động lại máy để kích hoạt.";
        return new PolicyApplyOutcome(true, msg);
    }

    public PolicyApplyOutcome ApplyTamperProtectionPolicy(TamperProtectionPolicy policy)
    {
        CurrentTamperProtectionPolicy = policy;
        ExecutedActions.Add($"TamperProtection:Enabled={policy.Enabled}:BlockTaskMgr={policy.BlockTaskManager}:ProtectService={policy.ProtectServiceStop}");
        return new PolicyApplyOutcome(true, policy.Enabled
            ? "Đã kích hoạt chế độ chống tắt ứng dụng (yêu cầu mật khẩu quản trị viên để thoát)."
            : "Đã tắt chế độ chống tắt ứng dụng.");
    }

    public PolicyApplyOutcome ClearDriveD()
    {
        ExecutedActions.Add("ClearDriveD");
        return new PolicyApplyOutcome(true, "Đã làm rỗng ổ D: (xóa toàn bộ tệp và thư mục học sinh).");
    }
}
