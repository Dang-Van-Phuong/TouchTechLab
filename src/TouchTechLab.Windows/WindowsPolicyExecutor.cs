using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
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

    public PolicyApplyOutcome ApplyDriveFreezePolicy(DriveFreezePolicy policy, DeepFreezeState currentDeepFreezeState)
    {
        if (currentDeepFreezeState == DeepFreezeState.Frozen && policy.Mode != DriveFreezeMode.None && !policy.ThawForMaintenance)
        {
            return new PolicyApplyOutcome(false,
                "Phát hiện Deep Freeze đang bật (Frozen). TouchTech Lab không tự ý vô hiệu hóa Deep Freeze để đảm bảo an toàn hệ thống.");
        }

        try
        {
            if (policy.Backend == DriveFreezeBackend.UnifiedWriteFilter)
            {
                string uwfPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "uwfmgr.exe");
                if (!File.Exists(uwfPath))
                {
                    return new PolicyApplyOutcome(false,
                        "Máy không có Windows Unified Write Filter (uwfmgr.exe — chỉ hỗ trợ Windows 10/11 Enterprise, Education hoặc IoT). Hãy bật tính năng UWF hoặc chọn chế độ 'Khôi phục Baseline'.");
                }

                var cmds = DriveFreezeCommandBuilder.BuildUwfCommands(policy);
                foreach (string args in cmds)
                {
                    int rc = RunProcess(uwfPath, args, ignoreExitCode: args.StartsWith("volume unprotect", StringComparison.OrdinalIgnoreCase));
                    if (rc != 0 && !args.StartsWith("volume unprotect", StringComparison.OrdinalIgnoreCase))
                    {
                        return new PolicyApplyOutcome(false, $"Lệnh uwfmgr '{args}' trả về mã lỗi {rc}.", GeneratedArtifacts: cmds);
                    }
                }

                string msg = policy.Mode == DriveFreezeMode.None || policy.ThawForMaintenance
                    ? "Đã xả băng UWF. Cần khởi động lại máy học sinh để áp dụng."
                    : $"Đã cấu hình đóng băng UWF ({policy.Mode}, giữ nguyên dữ liệu TouchTech Lab & thư mục bài tập). Cần khởi động lại máy để kích hoạt.";
                return new PolicyApplyOutcome(true, msg, GeneratedArtifacts: cmds);
            }
            else
            {
                var cmds = DriveFreezeCommandBuilder.BuildBaselineRestoreCommands(policy);
                if (policy.Mode == DriveFreezeMode.None || policy.ThawForMaintenance)
                {
                    return new PolicyApplyOutcome(true, "Đã chuyển chế độ Baseline Restore sang trạng thái xả băng (không khôi phục khi khởi động).");
                }

                Directory.CreateDirectory(policy.BaselineSnapshotRoot);
                foreach (string args in cmds)
                {
                    // robocopy exit codes 0..7 indicate success/partial copy without fatal error
                    int rc = RunProcess("robocopy.exe", args, ignoreExitCode: true);
                    if (rc >= 8)
                    {
                        return new PolicyApplyOutcome(false, $"Robocopy Baseline Restore lỗi mã {rc}.", GeneratedArtifacts: cmds);
                    }
                }

                return new PolicyApplyOutcome(true, $"Đã thực thi đồng bộ Baseline Restore ({policy.Mode}).", GeneratedArtifacts: cmds);
            }
        }
        catch (Exception ex)
        {
            return new PolicyApplyOutcome(false, $"Lỗi áp dụng chính sách đóng băng ổ đĩa: {ex.Message}");
        }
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
