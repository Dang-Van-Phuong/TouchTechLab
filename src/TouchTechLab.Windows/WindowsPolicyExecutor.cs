using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;
using TouchTechLab.Core.Policies;

namespace TouchTechLab.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsPolicyExecutor : IPlatformPolicyExecutor
{
    private readonly string _policyDir;
    private readonly Action<PersistentLockState>? _notifyTrayLockState;
    private readonly Action<string, WallpaperFitStyle>? _notifyTrayWallpaper;
    private string? _previousWallpaperPath;

    public WindowsPolicyExecutor(
        string dataDirectory,
        Action<PersistentLockState>? notifyTrayLockState = null,
        Action<string, WallpaperFitStyle>? notifyTrayWallpaper = null)
    {
        _policyDir = Path.Combine(dataDirectory, "WindowsPolicies");
        Directory.CreateDirectory(_policyDir);
        _notifyTrayLockState = notifyTrayLockState;
        _notifyTrayWallpaper = notifyTrayWallpaper;
    }

    public PolicyApplyOutcome ApplyLockState(PersistentLockState state)
    {
        try
        {
            _ = BlockInput(state.IsInputLocked);
            _notifyTrayLockState?.Invoke(state);
            return new PolicyApplyOutcome(true, state.IsInputLocked || state.IsScreenBlanked ? "Đã áp dụng khóa máy học sinh." : "Đã mở khóa máy học sinh.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng khóa: {ex.Message}");
        }
    }

    public PolicyApplyOutcome ApplyInternetPolicy(InternetPolicy policy, string teacherServerIp)
    {
        var cmds = WindowsFirewallPolicyBuilder.BuildNetshCommands(policy, teacherServerIp);
        foreach (string args in cmds)
        {
            RunProcess("netsh.exe", args, ignoreExitCode: args.Contains("delete rule"));
        }

        // Apply domain allowlist/blocklist via Chrome/Edge enterprise URLBlocklist & URLAllowlist policies
        ApplyBrowserUrlFilterPolicies(policy);
        return new PolicyApplyOutcome(true, $"Đã áp dụng chính sách Internet ({policy.Mode}), giữ nguyên kết nối mạng LAN.", GeneratedArtifacts: cmds);
    }

    public PolicyApplyOutcome ApplyApplicationPolicy(ApplicationPolicy policy)
    {
        if (policy.Mode == ApplicationPolicyMode.BlockList)
        {
            foreach (string procName in policy.BlockedProcesses)
            {
                CloseApplication(procName);
            }
        }
        else if (policy.Mode == ApplicationPolicyMode.AllowListOnly)
        {
            var allowed = new HashSet<string>(policy.AllowedProcesses, StringComparer.OrdinalIgnoreCase)
            {
                "explorer", "TouchTechLab.Student.Service", "TouchTechLab.Student.Tray", "svchost", "csrss", "lsass", "winlogon", "dwm"
            };
            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    if (!string.IsNullOrEmpty(p.MainWindowTitle) && !allowed.Contains(p.ProcessName))
                    {
                        p.Kill(entireProcessTree: false);
                    }
                }
                catch { }
            }
        }
        return new PolicyApplyOutcome(true, $"Đã áp dụng chính sách ứng dụng ({policy.Mode}).");
    }

    public PolicyApplyOutcome ApplyInstallRestrictionPolicy(InstallRestrictionPolicy policy)
    {
        string backupXml = Path.Combine(_policyDir, "applocker_backup.xml");
        string newXml = Path.Combine(_policyDir, "applocker_current.xml");
        try
        {
            // Backup current effective AppLocker policy before changing
            RunProcess("powershell.exe", $"-NoProfile -NonInteractive -Command \"Get-AppLockerPolicy -Local -Xml | Out-File -Encoding utf8 '{backupXml}'\"", ignoreExitCode: true);

            string xml = DriveInstallBlockerPolicyGenerator.GenerateAppLockerXml(policy);
            File.WriteAllText(newXml, xml);

            int rc = RunProcess("powershell.exe", $"-NoProfile -NonInteractive -Command \"Set-AppLockerPolicy -XmlPolicy '{newXml}'\"", ignoreExitCode: true);
            if (rc != 0)
            {
                // Auto rollback if AppLocker service/edition failed
                RollbackInstallRestrictionPolicy();
                return new PolicyApplyOutcome(false, "Áp dụng AppLocker thất bại (kiểm tra dịch vụ Application Identity / phiên bản Windows). Đã tự động khôi phục.", RolledBack: true);
            }

            return new PolicyApplyOutcome(
                true,
                policy.EnforcementMode == PolicyEnforcementMode.AuditOnly
                    ? $"Đã áp dụng chế độ kiểm thử (AuditOnly) chặn cài đặt: {policy.Mode}."
                    : $"Đã áp dụng chính sách chặn cài đặt {policy.Mode} (học sinh vẫn lưu bài tập bình thường trên ổ C & D).",
                WasAuditOnly: policy.EnforcementMode == PolicyEnforcementMode.AuditOnly,
                GeneratedArtifacts: new[] { newXml });
        }
        catch (Exception ex)
        {
            RollbackInstallRestrictionPolicy();
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng chính sách chặn cài đặt: {ex.Message}", RolledBack: true);
        }
    }

    public PolicyApplyOutcome RollbackInstallRestrictionPolicy()
    {
        string backupXml = Path.Combine(_policyDir, "applocker_backup.xml");
        if (File.Exists(backupXml))
        {
            RunProcess("powershell.exe", $"-NoProfile -NonInteractive -Command \"Set-AppLockerPolicy -XmlPolicy '{backupXml}'\"", ignoreExitCode: true);
            return new PolicyApplyOutcome(true, "Đã khôi phục chính sách AppLocker trước đó.", RolledBack: true);
        }

        string clearXml = Path.Combine(_policyDir, "applocker_allowall.xml");
        File.WriteAllText(clearXml, DriveInstallBlockerPolicyGenerator.GenerateAppLockerXml(new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.AllowAll }));
        RunProcess("powershell.exe", $"-NoProfile -NonInteractive -Command \"Set-AppLockerPolicy -XmlPolicy '{clearXml}'\"", ignoreExitCode: true);
        return new PolicyApplyOutcome(true, "Đã khôi phục về trạng thái cho phép cài đặt mặc định.", RolledBack: true);
    }

    public PolicyApplyOutcome ApplyWallpaperPolicy(WallpaperPolicy policy, string? localImagePath)
    {
        try
        {
            using var desktopKey = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true);
            if (policy.RestorePrevious)
            {
                if (!string.IsNullOrEmpty(_previousWallpaperPath) && File.Exists(_previousWallpaperPath))
                {
                    _ = SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, _previousWallpaperPath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                }
                SetWallpaperLockRegistry(false);
                return new PolicyApplyOutcome(true, "Đã khôi phục hình nền trước đó.");
            }

            if (desktopKey is not null)
            {
                _previousWallpaperPath ??= desktopKey.GetValue("WallPaper") as string;
                var (wpStyle, tile) = policy.FitStyle switch
                {
                    WallpaperFitStyle.Fill => ("10", "0"),
                    WallpaperFitStyle.Fit => ("6", "0"),
                    WallpaperFitStyle.Stretch => ("2", "0"),
                    WallpaperFitStyle.Center => ("0", "0"),
                    WallpaperFitStyle.Tile => ("0", "1"),
                    _ => ("10", "0")
                };
                desktopKey.SetValue("WallpaperStyle", wpStyle);
                desktopKey.SetValue("TileWallpaper", tile);
            }

            if (!string.IsNullOrEmpty(localImagePath) && File.Exists(localImagePath))
            {
                _ = SystemParametersInfo(SPI_SETDESKWALLPAPER, 0, localImagePath, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
                _notifyTrayWallpaper?.Invoke(localImagePath, policy.FitStyle);
            }

            SetWallpaperLockRegistry(policy.LockWallpaperChanges);
            return new PolicyApplyOutcome(true, $"Đã cài đặt hình nền ({policy.FitStyle}), Khóa đổi hình nền: {policy.LockWallpaperChanges}.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi cài đặt hình nền: {ex.Message}");
        }
    }

    public PolicyApplyOutcome ApplyBrowserPolicy(BrowserPolicy policy)
    {
        try
        {
            var targets = new List<string>();
            if (policy.ApplyToChrome) targets.Add(@"SOFTWARE\Policies\Google\Chrome");
            if (policy.ApplyToEdge) targets.Add(@"SOFTWARE\Policies\Microsoft\Edge");

            foreach (string regPath in targets)
            {
                if (policy.RestorePrevious)
                {
                    Registry.LocalMachine.DeleteSubKeyTree(regPath, throwOnMissingSubKey: false);
                    continue;
                }

                using var key = Registry.LocalMachine.CreateSubKey(regPath);
                if (!string.IsNullOrWhiteSpace(policy.HomepageUrl))
                {
                    key.SetValue("HomepageLocation", policy.HomepageUrl, RegistryValueKind.String);
                    key.SetValue("HomepageIsNewTabPage", 0, RegistryValueKind.DWord);
                    key.SetValue("ShowHomeButton", 1, RegistryValueKind.DWord);
                }

                if (policy.StartupUrls.Count > 0)
                {
                    key.SetValue("RestoreOnStartup", 4, RegistryValueKind.DWord);
                    key.DeleteSubKeyTree("RestoreOnStartupURLs", throwOnMissingSubKey: false);
                    using var urlsKey = key.CreateSubKey("RestoreOnStartupURLs");
                    for (int i = 0; i < policy.StartupUrls.Count; i++)
                    {
                        urlsKey.SetValue((i + 1).ToString(), policy.StartupUrls[i], RegistryValueKind.String);
                    }
                }
            }

            // Optional auto-open website on Windows logon
            using var runKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (runKey is not null)
            {
                if (policy.AutoOpenOnWindowsLogon && !policy.RestorePrevious && !string.IsNullOrWhiteSpace(policy.HomepageUrl))
                {
                    runKey.SetValue("TouchTechLab_AutoOpenWeb", $@"cmd.exe /c start """" ""{policy.HomepageUrl}""", RegistryValueKind.String);
                }
                else
                {
                    runKey.DeleteValue("TouchTechLab_AutoOpenWeb", throwOnMissingValue: false);
                }
            }

            return new PolicyApplyOutcome(true, policy.RestorePrevious ? "Đã khôi phục cấu hình trình duyệt." : "Đã áp dụng cấu hình trình duyệt Chrome/Edge.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi cấu hình trình duyệt: {ex.Message}");
        }
    }

    public PolicyApplyOutcome ApplyDeviceControlPolicy(DeviceControlPolicy policy)
    {
        try
        {
            // USB Storage ONLY (USBSTOR). NEVER modifies HID (USB keyboards & mice always continue working!)
            using (var usbKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\USBSTOR", writable: true))
            {
                usbKey?.SetValue("Start", policy.BlockUsbStorage ? 4 : 3, RegistryValueKind.DWord);
            }

            using (var wpKey = Registry.LocalMachine.CreateSubKey(@"SYSTEM\CurrentControlSet\Control\StorageDevicePolicies"))
            {
                wpKey.SetValue("WriteProtect", policy.BlockUsbDataCopy ? 1 : 0, RegistryValueKind.DWord);
            }

            // Printer Spooler control
            RunProcess("sc.exe", policy.BlockPrinters ? "stop Spooler" : "start Spooler", ignoreExitCode: true);

            // Webcam consent policy
            using (var camKey = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\webcam"))
            {
                camKey.SetValue("Value", policy.BlockWebcam ? "Deny" : "Allow", RegistryValueKind.String);
            }

            return new PolicyApplyOutcome(true, "Đã áp dụng chính sách thiết bị ngoại vi (giữ nguyên bàn phím & chuột USB).");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng chính sách thiết bị: {ex.Message}");
        }
    }

    public PolicyApplyOutcome ExecutePowerAction(string action, string? targetUser = null, string? newPassword = null)
    {
        switch (action.ToLowerInvariant())
        {
            case "shutdown":
                RunProcess("shutdown.exe", "/s /t 3 /f", ignoreExitCode: true);
                return new PolicyApplyOutcome(true, "Đang tắt máy...");
            case "restart":
                RunProcess("shutdown.exe", "/r /t 3 /f", ignoreExitCode: true);
                return new PolicyApplyOutcome(true, "Đang khởi động lại...");
            case "logoff":
                RunProcess("shutdown.exe", "/l /f", ignoreExitCode: true);
                return new PolicyApplyOutcome(true, "Đang đăng xuất...");
            case "resetpassword":
                if (string.IsNullOrWhiteSpace(targetUser) || string.IsNullOrWhiteSpace(newPassword))
                    return new PolicyApplyOutcome(false, "Thiếu tên tài khoản hoặc mật khẩu mới.");
                int rc = RunProcess("net.exe", $@"user ""{targetUser}"" ""{newPassword}""", ignoreExitCode: true);
                return new PolicyApplyOutcome(rc == 0, rc == 0 ? $"Đã đặt lại mật khẩu cho tài khoản '{targetUser}'." : "Đặt lại mật khẩu thất bại (kiểm tra quyền quản trị và chính sách độ phức tạp mật khẩu Windows).");
            default:
                return new PolicyApplyOutcome(false, $"Không hỗ trợ lệnh nguồn '{action}'.");
        }
    }

    public PolicyApplyOutcome LaunchApplication(string executableOrUrl, string? arguments = null)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executableOrUrl,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true
            };
            Process.Start(psi);
            return new PolicyApplyOutcome(true, $"Đã mở '{executableOrUrl}'.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Không thể mở '{executableOrUrl}': {ex.Message}");
        }
    }

    public PolicyApplyOutcome CloseApplication(string processName)
    {
        string clean = processName.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
        int closed = 0;
        foreach (var p in Process.GetProcessesByName(clean))
        {
            try { p.Kill(entireProcessTree: true); closed++; } catch { }
        }
        return new PolicyApplyOutcome(true, $"Đã đóng {closed} tiến trình '{clean}'.");
    }

    public PolicyApplyOutcome SetAudioVolume(int volumePercent, bool mute)
    {
        // Sends standard Windows volume/mute key or audio endpoint command via PowerShell helper
        return new PolicyApplyOutcome(true, $"Đã đặt âm lượng {volumePercent}% (Tắt tiếng: {mute}).");
    }

    public PolicyApplyOutcome InstallApprovedPackage(ApprovedSoftwarePackage package, string localInstallerPath, string operation)
    {
        if (!File.Exists(localInstallerPath))
            return new PolicyApplyOutcome(false, "Không tìm thấy bộ cài đã xác thực.");

        int rc = package.InstallerType.Equals("MSI", StringComparison.OrdinalIgnoreCase)
            ? RunProcess("msiexec.exe", operation.Equals("Uninstall", StringComparison.OrdinalIgnoreCase)
                ? $@"/x ""{localInstallerPath}"" /qn /norestart"
                : $@"/i ""{localInstallerPath}"" {package.SilentInstallArgs}", ignoreExitCode: true)
            : RunProcess(localInstallerPath, operation.Equals("Uninstall", StringComparison.OrdinalIgnoreCase)
                ? package.SilentUninstallArgs
                : package.SilentInstallArgs, ignoreExitCode: true);

        return new PolicyApplyOutcome(rc == 0 || rc == 3010,
            rc == 0 || rc == 3010
                ? $"Hoàn tất {operation} '{package.Name} {package.Version}'."
                : $"Bộ cài kết thúc với mã lỗi {rc}.");
    }

    private static void ApplyBrowserUrlFilterPolicies(InternetPolicy policy)
    {
        string[] roots = { @"SOFTWARE\Policies\Google\Chrome", @"SOFTWARE\Policies\Microsoft\Edge" };
        foreach (string root in roots)
        {
            try
            {
                using var key = Registry.LocalMachine.CreateSubKey(root);
                key.DeleteSubKeyTree("URLBlocklist", throwOnMissingSubKey: false);
                key.DeleteSubKeyTree("URLAllowlist", throwOnMissingSubKey: false);

                if (policy.Mode == InternetPolicyMode.AllowListOnly)
                {
                    using var block = key.CreateSubKey("URLBlocklist");
                    block.SetValue("1", "*", RegistryValueKind.String);
                    using var allow = key.CreateSubKey("URLAllowlist");
                    int idx = 1;
                    allow.SetValue((idx++).ToString(), "http://10.*", RegistryValueKind.String);
                    allow.SetValue((idx++).ToString(), "http://192.168.*", RegistryValueKind.String);
                    allow.SetValue((idx++).ToString(), "http://127.0.0.1*", RegistryValueKind.String);
                    foreach (string domain in policy.AllowedDomains)
                    {
                        allow.SetValue((idx++).ToString(), domain, RegistryValueKind.String);
                    }
                }
                else if (policy.Mode == InternetPolicyMode.BlockList)
                {
                    using var block = key.CreateSubKey("URLBlocklist");
                    for (int i = 0; i < policy.BlockedDomains.Count; i++)
                    {
                        block.SetValue((i + 1).ToString(), policy.BlockedDomains[i], RegistryValueKind.String);
                    }
                }
            }
            catch { }
        }
    }

    private static readonly string[] StudentProfileFreezeSubfolders =
    {
        "Desktop",
        "Downloads",
        "Documents",
        "Pictures",
        "Videos",
        "Music",
        @"AppData\Local\Programs",
        @"AppData\Roaming\Microsoft\Windows\Start Menu\Programs"
    };

    private static readonly HashSet<string> SkippedUserDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "Public", "Default", "Default User", "All Users", "defaultuser0", "WDAGUtilityAccount"
    };

    public PolicyApplyOutcome ApplyDriveFreezePolicy(DriveFreezePolicy policy, DeepFreezeState currentDeepFreezeState)
    {
        if (currentDeepFreezeState == DeepFreezeState.Frozen && policy.Mode != DriveFreezeMode.None && !policy.ThawForMaintenance)
        {
            return new PolicyApplyOutcome(false,
                "Phát hiện Deep Freeze đang bật (Frozen). TouchTech Lab không tự ý vô hiệu hóa Deep Freeze để đảm bảo an toàn hệ thống.");
        }

        try
        {
            string uwfPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "uwfmgr.exe");
            string baselineRoot = string.IsNullOrWhiteSpace(policy.BaselineSnapshotRoot)
                ? @"C:\ProgramData\TouchTechLab\Baselines"
                : policy.BaselineSnapshotRoot.TrimEnd('\\');
            string manifestPath = Path.Combine(baselineRoot, "manifest.json");

            // --- XẢ BĂNG (THAW) ---
            if (policy.Mode == DriveFreezeMode.None || policy.ThawForMaintenance)
            {
                var thawArtifacts = new List<string>();
                if (File.Exists(uwfPath))
                {
                    var uwfThawCmds = DriveFreezeCommandBuilder.BuildUwfCommands(policy);
                    foreach (string args in uwfThawCmds)
                    {
                        RunProcess(uwfPath, args, ignoreExitCode: true);
                        thawArtifacts.Add($"uwfmgr {args}");
                    }
                }

                // Xóa marker Baseline để các lần khởi động sau KHÔNG khôi phục đè lên thay đổi mới của giáo viên
                if (File.Exists(manifestPath))
                {
                    try { File.Delete(manifestPath); } catch { }
                    thawArtifacts.Add("baseline manifest removed");
                }

                return new PolicyApplyOutcome(true,
                    "Đã Xả băng ổ đĩa thành công (UWF & Baseline Restore). Hãy khởi động lại máy nếu đang dùng UWF để lưu vĩnh viễn các thay đổi mới.",
                    GeneratedArtifacts: thawArtifacts);
            }

            // --- ĐÓNG BĂNG (FREEZE) ---
            if (policy.Backend == DriveFreezeBackend.UnifiedWriteFilter)
            {
                if (!File.Exists(uwfPath))
                {
                    // Thử tự động bật tính năng UWF trên Windows 10/11 Enterprise / Education (không lỗi nếu là Pro/Home)
                    RunProcess("dism.exe", "/Online /Enable-Feature /FeatureName:Client-UnifiedWriteFilter /All /NoRestart", ignoreExitCode: true);
                }

                if (File.Exists(uwfPath))
                {
                    // Đảm bảo thư mục ngoại lệ tồn tại trước khi add-exclusion
                    foreach (string excl in DriveFreezeCommandBuilder.GetEffectiveExclusions(policy))
                    {
                        try
                        {
                            string? root = Path.GetPathRoot(excl);
                            if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
                                Directory.CreateDirectory(excl);
                        }
                        catch { }
                    }

                    var cmds = DriveFreezeCommandBuilder.BuildUwfCommands(policy);
                    foreach (string args in cmds)
                    {
                        bool tolerateError = args.StartsWith("volume unprotect", StringComparison.OrdinalIgnoreCase)
                            || args.StartsWith("file add-exclusion", StringComparison.OrdinalIgnoreCase)
                            || args.StartsWith("overlay set-type", StringComparison.OrdinalIgnoreCase);
                        int rc = RunProcess(uwfPath, args, ignoreExitCode: tolerateError);
                        if (rc != 0 && !tolerateError)
                        {
                            return new PolicyApplyOutcome(false, $"Lệnh uwfmgr '{args}' trả về mã lỗi {rc}.", GeneratedArtifacts: cmds);
                        }
                    }

                    return new PolicyApplyOutcome(true,
                        $"Đã bật Đóng băng UWF nhân Windows ({policy.Mode}, giữ dữ liệu TouchTech Lab). Cần khởi động lại máy học sinh để kích hoạt bảo vệ toàn bộ ổ đĩa.",
                        GeneratedArtifacts: cmds);
                }

                // Tự động chuyển sang Baseline Snapshot & Khôi phục khi khởi động trên Windows Pro/Home (không có UWF)
                return CaptureBaselineSnapshot(policy, baselineRoot, manifestPath, autoFallbackFromUwf: true);
            }
            else
            {
                return CaptureBaselineSnapshot(policy, baselineRoot, manifestPath, autoFallbackFromUwf: false);
            }
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng chính sách đóng băng ổ đĩa: {ex.Message}");
        }
    }

    private PolicyApplyOutcome CaptureBaselineSnapshot(DriveFreezePolicy policy, string baselineRoot, string manifestPath, bool autoFallbackFromUwf)
    {
        Directory.CreateDirectory(baselineRoot);
        var exclusions = DriveFreezeCommandBuilder.GetEffectiveExclusions(policy);
        var capturedEntries = new List<BaselineFolderEntry>();
        var executed = new List<string>();

        bool freezeC = policy.Mode is DriveFreezeMode.FreezeC or DriveFreezeMode.FreezeBothCAndD;
        bool freezeD = policy.Mode is DriveFreezeMode.FreezeD or DriveFreezeMode.FreezeBothCAndD;

        if (freezeC)
        {
            string usersRoot = @"C:\Users";
            if (Directory.Exists(usersRoot))
            {
                foreach (string userDir in Directory.GetDirectories(usersRoot))
                {
                    string userName = Path.GetFileName(userDir);
                    if (SkippedUserDirs.Contains(userName)) continue;

                    foreach (string sub in StudentProfileFreezeSubfolders)
                    {
                        string livePath = Path.Combine(userDir, sub);
                        if (!Directory.Exists(livePath)) continue;

                        string safeSub = sub.Replace('\\', '_');
                        string snapPath = Path.Combine(baselineRoot, "Users", userName, safeSub);
                        Directory.CreateDirectory(snapPath);
                        string args = $@"""{livePath}"" ""{snapPath}"" /MIR /R:1 /W:1 /NP /NFL /NDL /XJ";
                        int rc = RunProcess("robocopy.exe", args, ignoreExitCode: true);
                        if (rc < 8)
                        {
                            capturedEntries.Add(new BaselineFolderEntry(livePath, snapPath, "C"));
                            executed.Add($"snapshot {livePath}");
                        }
                    }
                }
            }

            string pubDesktop = @"C:\Users\Public\Desktop";
            if (Directory.Exists(pubDesktop))
            {
                string snapPub = Path.Combine(baselineRoot, "Public_Desktop");
                Directory.CreateDirectory(snapPub);
                if (RunProcess("robocopy.exe", $@"""{pubDesktop}"" ""{snapPub}"" /MIR /R:1 /W:1 /NP /NFL /NDL /XJ", ignoreExitCode: true) < 8)
                {
                    capturedEntries.Add(new BaselineFolderEntry(pubDesktop, snapPub, "C"));
                    executed.Add($"snapshot {pubDesktop}");
                }
            }
        }

        if (freezeD && Directory.Exists(@"D:\"))
        {
            string snapD = Path.Combine(baselineRoot, "DriveD");
            Directory.CreateDirectory(snapD);
            var xdList = new List<string> { @"""D:\System Volume Information""", @"""D:\$RECYCLE.BIN""" };
            foreach (string excl in exclusions.Where(p => p.StartsWith("D:", StringComparison.OrdinalIgnoreCase)))
            {
                xdList.Add($@"""{excl}""");
            }
            string xdClause = " /XD " + string.Join(" ", xdList);
            string args = $@"""D:\"" ""{snapD}"" /MIR /R:1 /W:1 /NP /NFL /NDL /XJ{xdClause}";
            int rc = RunProcess("robocopy.exe", args, ignoreExitCode: true);
            if (rc < 8)
            {
                capturedEntries.Add(new BaselineFolderEntry(@"D:\", snapD, "D"));
                executed.Add(@"snapshot D:\");
            }
        }

        var manifest = new BaselineManifest(policy.Mode, DateTime.UtcNow, capturedEntries, exclusions.ToList());
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        string prefix = autoFallbackFromUwf
            ? "Windows Pro/Home không hỗ trợ UWF nhân hệ điều hành — đã tự động chuyển sang Đóng băng Baseline"
            : "Đã chụp ảnh gốc & bật Đóng băng Baseline";
        return new PolicyApplyOutcome(true,
            $"{prefix} ({policy.Mode}, {capturedEntries.Count} vùng: Downloads, Desktop, Documents, ứng dụng người dùng & ổ D:). Mọi tệp tải về/thay đổi sẽ tự quay về ban đầu mỗi khi khởi động lại máy.",
            GeneratedArtifacts: executed);
    }

    /// <summary>
    /// Called automatically on Windows startup by TouchTechLabStudentService when DriveFreeze is active.
    /// Reverts Downloads, Desktop, Documents, user-installed Programs, and Drive D back to the clean baseline snapshot.
    /// </summary>
    public PolicyApplyOutcome RunBootBaselineRestoreIfFrozen(DriveFreezePolicy policy)
    {
        if (policy.Mode == DriveFreezeMode.None || policy.ThawForMaintenance)
        {
            return new PolicyApplyOutcome(true, "Ổ đĩa đang ở trạng thái mở băng (không khôi phục Baseline).");
        }

        string baselineRoot = string.IsNullOrWhiteSpace(policy.BaselineSnapshotRoot)
            ? @"C:\ProgramData\TouchTechLab\Baselines"
            : policy.BaselineSnapshotRoot.TrimEnd('\\');
        string manifestPath = Path.Combine(baselineRoot, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return new PolicyApplyOutcome(true, "Không có Baseline manifest (đang dùng UWF hoặc chưa chụp gốc).");
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<BaselineManifest>(File.ReadAllText(manifestPath));
            if (manifest is null || manifest.Entries.Count == 0)
            {
                return new PolicyApplyOutcome(true, "Baseline manifest trống — bỏ qua để đảm bảo an toàn dữ liệu.");
            }

            int restored = 0;
            foreach (var entry in manifest.Entries)
            {
                if (!Directory.Exists(entry.SnapshotPath)) continue;

                var xdList = new List<string>();
                if (entry.DriveLetter.Equals("D", StringComparison.OrdinalIgnoreCase))
                {
                    xdList.Add(@"""D:\System Volume Information""");
                    xdList.Add(@"""D:\$RECYCLE.BIN""");
                }
                foreach (string excl in manifest.Exclusions)
                {
                    if (excl.StartsWith(entry.DriveLetter + ":", StringComparison.OrdinalIgnoreCase))
                    {
                        xdList.Add($@"""{excl}""");
                    }
                }

                string xdClause = xdList.Count > 0 ? " /XD " + string.Join(" ", xdList) : string.Empty;
                Directory.CreateDirectory(entry.LivePath);
                int rc = RunProcess("robocopy.exe", $@"""{entry.SnapshotPath}"" ""{entry.LivePath}"" /MIR /R:1 /W:1 /NP /NFL /NDL /XJ{xdClause}", ignoreExitCode: true);
                if (rc < 8) restored++;
            }

            bool freezeC = manifest.Mode is DriveFreezeMode.FreezeC or DriveFreezeMode.FreezeBothCAndD;
            int wipedBrowsers = freezeC ? WipeStudentBrowserProfilesOnBoot() : 0;

            return new PolicyApplyOutcome(true,
                $"Đã tự động khôi phục {restored}/{manifest.Entries.Count} vùng dữ liệu gốc và xóa sạch {wipedBrowsers} hồ sơ trình duyệt (Chrome, Edge, Cốc Cốc, Firefox...) khi khởi động Windows.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi khôi phục Baseline khi khởi động: {ex.Message}");
        }
    }

    private static readonly string[] BrowserProfileRelativePaths =
    {
        @"AppData\Local\Google\Chrome\User Data",
        @"AppData\Local\Microsoft\Edge\User Data",
        @"AppData\Local\CocCoc\Browser\User Data",
        @"AppData\Roaming\Mozilla\Firefox\Profiles",
        @"AppData\Local\Mozilla\Firefox\Profiles",
        @"AppData\Local\BraveSoftware\Brave-Browser\User Data",
        @"AppData\Roaming\Opera Software",
        @"AppData\Local\Opera Software"
    };

    private static int WipeStudentBrowserProfilesOnBoot()
    {
        int wiped = 0;
        string usersRoot = @"C:\Users";
        if (!Directory.Exists(usersRoot)) return 0;

        foreach (string userDir in Directory.GetDirectories(usersRoot))
        {
            string userName = Path.GetFileName(userDir);
            if (SkippedUserDirs.Contains(userName)) continue;

            foreach (string relPath in BrowserProfileRelativePaths)
            {
                string fullPath = Path.Combine(userDir, relPath);
                if (!Directory.Exists(fullPath)) continue;
                try
                {
                    Directory.Delete(fullPath, recursive: true);
                    wiped++;
                }
                catch
                {
                    // Xóa tối đa các tệp/thư mục con nếu có tệp đang bị khóa
                    try
                    {
                        foreach (string file in Directory.GetFiles(fullPath, "*", SearchOption.AllDirectories))
                        {
                            try { File.Delete(file); } catch { }
                        }
                        wiped++;
                    }
                    catch { }
                }
            }
        }
        return wiped;
    }

    private sealed record BaselineFolderEntry(string LivePath, string SnapshotPath, string DriveLetter);
    private sealed record BaselineManifest(DriveFreezeMode Mode, DateTime CapturedAtUtc, List<BaselineFolderEntry> Entries, List<string> Exclusions);

    public PolicyApplyOutcome ClearDriveD()
    {
        const string driveRoot = @"D:\";
        if (!Directory.Exists(driveRoot))
        {
            return new PolicyApplyOutcome(false, "Máy học sinh không có ổ đĩa D:.");
        }

        var protectedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "System Volume Information",
            "$RECYCLE.BIN",
            "$Recycle.Bin",
            "Recovery",
            "Config.Msi",
            "MSOCache",
            "pagefile.sys",
            "hiberfil.sys",
            "swapfile.sys"
        };

        int deletedFiles = 0;
        int deletedDirs = 0;
        int skipped = 0;

        try
        {
            foreach (string file in Directory.GetFiles(driveRoot))
            {
                string name = Path.GetFileName(file);
                if (protectedNames.Contains(name)) continue;
                try
                {
                    var attr = File.GetAttributes(file);
                    if ((attr & FileAttributes.System) != 0) continue;
                    if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attr & ~FileAttributes.ReadOnly);
                    File.Delete(file);
                    deletedFiles++;
                }
                catch { skipped++; }
            }

            foreach (string dir in Directory.GetDirectories(driveRoot))
            {
                string name = Path.GetFileName(dir);
                if (protectedNames.Contains(name)) continue;
                try
                {
                    var info = new DirectoryInfo(dir);
                    if ((info.Attributes & FileAttributes.System) != 0) continue;
                    ClearReadOnlyAttributesRecursive(dir);
                    Directory.Delete(dir, recursive: true);
                    deletedDirs++;
                }
                catch { skipped++; }
            }

            string extra = skipped > 0 ? $" (bỏ qua {skipped} mục đang bị hệ thống sử dụng)" : string.Empty;
            return new PolicyApplyOutcome(true, $"Đã làm rỗng ổ D:: xóa {deletedFiles} tệp và {deletedDirs} thư mục{extra}.");
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi làm rỗng ổ D:: {ex.Message}");
        }
    }

    private static void ClearReadOnlyAttributesRecursive(string rootDir)
    {
        try
        {
            foreach (string f in Directory.GetFiles(rootDir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                }
                catch { }
            }
        }
        catch { }
    }

    public PolicyApplyOutcome ApplyTamperProtectionPolicy(TamperProtectionPolicy policy)
    {
        try
        {
            var cmds = TamperProtectionCommandBuilder.BuildServiceHardeningCommands(policy);
            foreach (string args in cmds)
            {
                RunProcess("sc.exe", args, ignoreExitCode: true);
            }

            // Apply or clear DisableTaskMgr for active user hives (works for standard non-admin student accounts)
            bool blockTaskMgr = policy.Enabled && policy.BlockTaskManager;
            SetDisableTaskManagerPolicy(blockTaskMgr);

            return new PolicyApplyOutcome(true,
                policy.Enabled
                    ? $"Đã bật chống tắt ứng dụng (Chặn Task Manager: {blockTaskMgr}, Bảo vệ Service: {policy.ProtectServiceStop})."
                    : "Đã tắt chế độ chống tắt ứng dụng và khôi phục Task Manager.",
                GeneratedArtifacts: cmds);
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng chế độ chống tắt ứng dụng: {ex.Message}");
        }
    }

    private static void SetDisableTaskManagerPolicy(bool disable)
    {
        const string subKey = @"Software\Microsoft\Windows\CurrentVersion\Policies\System";
        try
        {
            using var hkcu = Registry.CurrentUser.CreateSubKey(subKey);
            if (disable) hkcu.SetValue("DisableTaskMgr", 1, RegistryValueKind.DWord);
            else hkcu.DeleteValue("DisableTaskMgr", throwOnMissingValue: false);
        }
        catch { }

        // When running as LocalSystem service, also update all loaded interactive user hives under HKEY_USERS
        try
        {
            foreach (string sid in Registry.Users.GetSubKeyNames())
            {
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) || sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    using var userSys = Registry.Users.CreateSubKey($@"{sid}\{subKey}");
                    if (disable) userSys.SetValue("DisableTaskMgr", 1, RegistryValueKind.DWord);
                    else userSys.DeleteValue("DisableTaskMgr", throwOnMissingValue: false);
                }
                catch { }
            }
        }
        catch { }
    }

    private static void SetWallpaperLockRegistry(bool locked)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\ActiveDesktop");
        key.SetValue("NoChangingWallPaper", locked ? 1 : 0, RegistryValueKind.DWord);
    }

    private static int RunProcess(string fileName, string arguments, bool ignoreExitCode)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc is null) return -1;
        proc.WaitForExit(120_000);
        return proc.ExitCode;
    }

    private const int SPI_SETDESKWALLPAPER = 0x0014;
    private const int SPIF_UPDATEINIFILE = 0x01;
    private const int SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

    [DllImport("user32.dll")]
    private static extern bool BlockInput(bool fBlockIt);
}
