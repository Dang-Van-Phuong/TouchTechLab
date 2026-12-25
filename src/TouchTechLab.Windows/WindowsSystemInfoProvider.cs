using System.Diagnostics;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsSystemInfoProvider : ISystemInfoProvider
{
    private readonly IScreenCapturer _screenCapturer;

    public WindowsSystemInfoProvider(IScreenCapturer screenCapturer)
    {
        _screenCapturer = screenCapturer;
    }

    public MachineTelemetry CollectTelemetry(string deviceId, string agentVersion)
    {
        var (ramTotalMb, ramUsedMb, cpuPercent, osCaption) = QueryWmiMetrics();
        var (winTitle, procName) = GetActiveForegroundWindow();

        DriveTelemetry? driveC = ReadDrive("C:\\");
        DriveTelemetry? driveD = ReadDrive("D:\\");

        return new MachineTelemetry
        {
            DeviceId = deviceId,
            MachineName = Environment.MachineName,
            IpAddress = GetLanIpAddress(),
            MacAddress = GetPrimaryMacAddress(),
            LoggedInUser = Environment.UserName,
            OperatingSystem = osCaption,
            CpuUsagePercent = cpuPercent,
            RamTotalMb = ramTotalMb,
            RamUsedMb = ramUsedMb,
            DriveC = driveC,
            DriveD = driveD,
            ActiveWindowTitle = winTitle,
            ActiveProcessName = procName,
            ActiveWebsite = ExtractBrowserTitleHint(procName, winTitle),
            AgentVersion = agentVersion,
            DeepFreezeState = DetectDeepFreezeState(),
            Displays = _screenCapturer.GetDisplays().ToList(),
            CapturedAtUtc = DateTime.UtcNow
        };
    }

    public IReadOnlyList<RunningProcessInfo> GetRunningProcesses()
    {
        var list = new List<RunningProcessInfo>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                string exePath = string.Empty;
                try { exePath = proc.MainModule?.FileName ?? string.Empty; } catch { }
                bool isPortable = !string.IsNullOrEmpty(exePath) &&
                    !exePath.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase) &&
                    !exePath.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase);

                list.Add(new RunningProcessInfo(
                    proc.Id,
                    proc.ProcessName,
                    proc.MainWindowTitle ?? string.Empty,
                    exePath,
                    proc.WorkingSet64,
                    isPortable));
            }
            catch { }
        }
        return list.OrderBy(p => p.ProcessName).ToList();
    }

    public IReadOnlyList<InstalledSoftwareInfo> GetInstalledSoftware()
    {
        var list = new List<InstalledSoftwareInfo>();
        string[] paths =
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
        };

        foreach (string regPath in paths)
        {
            try
            {
                using var root = Registry.LocalMachine.OpenSubKey(regPath);
                if (root is null) continue;
                foreach (string sub in root.GetSubKeyNames())
                {
                    using var key = root.OpenSubKey(sub);
                    string? name = key?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    list.Add(new InstalledSoftwareInfo(
                        name,
                        key?.GetValue("DisplayVersion") as string ?? string.Empty,
                        key?.GetValue("Publisher") as string ?? string.Empty,
                        key?.GetValue("InstallLocation") as string ?? string.Empty,
                        key?.GetValue("UninstallString") as string ?? string.Empty));
                }
            }
            catch { }
        }

        return list.DistinctBy(x => x.DisplayName).OrderBy(x => x.DisplayName).ToList();
    }

    /// <summary>
    /// Read-only detection of Faronics Deep Freeze presence/status. NEVER alters or disables Deep Freeze.
    /// </summary>
    public DeepFreezeState DetectDeepFreezeState()
    {
        try
        {
            using var dfKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\DFServ");
            if (dfKey is null) return DeepFreezeState.NotInstalled;

            using var statusKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Faronics\Deep Freeze 6")
                ?? Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Faronics\Deep Freeze 6");
            object? thawed = statusKey?.GetValue("Thawed");
            if (thawed is int iv)
            {
                return iv == 1 ? DeepFreezeState.Thawed : DeepFreezeState.Frozen;
            }
            return DeepFreezeState.Frozen;
        }
        catch
        {
            return DeepFreezeState.Unknown;
        }
    }

    private static DriveTelemetry? ReadDrive(string driveName)
    {
        try
        {
            var di = new DriveInfo(driveName);
            return di.IsReady ? new DriveTelemetry(di.Name.TrimEnd('\\'), di.TotalSize, di.AvailableFreeSpace) : null;
        }
        catch { return null; }
    }

    private static (long RamTotalMb, long RamUsedMb, double CpuPercent, string OsCaption) QueryWmiMetrics()
    {
        long totalMb = 0, usedMb = 0;
        double cpu = 0;
        string os = RuntimeInformation.OSDescription;

        try
        {
            using var osSearcher = new ManagementObjectSearcher("SELECT Caption, Version, TotalVisibleMemorySize, FreePhysicalMemory FROM Win32_OperatingSystem");
            foreach (ManagementObject obj in osSearcher.Get())
            {
                os = $"{obj["Caption"]} ({obj["Version"]})";
                long totalKb = Convert.ToInt64(obj["TotalVisibleMemorySize"] ?? 0);
                long freeKb = Convert.ToInt64(obj["FreePhysicalMemory"] ?? 0);
                totalMb = totalKb / 1024;
                usedMb = Math.Max(0, (totalKb - freeKb) / 1024);
                break;
            }
        }
        catch { }

        try
        {
            using var cpuSearcher = new ManagementObjectSearcher("SELECT LoadPercentage FROM Win32_Processor");
            var loads = new List<double>();
            foreach (ManagementObject obj in cpuSearcher.Get())
            {
                if (obj["LoadPercentage"] is not null)
                    loads.Add(Convert.ToDouble(obj["LoadPercentage"]));
            }
            if (loads.Count > 0) cpu = Math.Round(loads.Average(), 1);
        }
        catch { }

        return (totalMb, usedMb, cpu, os);
    }

    private static string ExtractBrowserTitleHint(string procName, string winTitle)
    {
        if (procName.Equals("chrome", StringComparison.OrdinalIgnoreCase) ||
            procName.Equals("msedge", StringComparison.OrdinalIgnoreCase) ||
            procName.Equals("firefox", StringComparison.OrdinalIgnoreCase))
        {
            return winTitle;
        }
        return string.Empty;
    }

    private static string GetLanIpAddress()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private static string GetPrimaryMacAddress()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                {
                    var bytes = ni.GetPhysicalAddress().GetAddressBytes();
                    if (bytes.Length == 6)
                        return string.Join(":", bytes.Select(b => b.ToString("X2")));
                }
            }
        }
        catch { }
        return "00:00:00:00:00:00";
    }

    private static (string Title, string ProcessName) GetActiveForegroundWindow()
    {
        try
        {
            IntPtr hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return (string.Empty, string.Empty);

            var sb = new StringBuilder(512);
            _ = GetWindowText(hwnd, sb, sb.Capacity);
            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            string procName = string.Empty;
            if (pid > 0)
            {
                try { procName = Process.GetProcessById((int)pid).ProcessName; } catch { }
            }
            return (sb.ToString(), procName);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
