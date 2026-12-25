using TouchTechLab.Core.Enums;

namespace TouchTechLab.Core.Models;

public sealed record InternetPolicy
{
    public InternetPolicyMode Mode { get; init; } = InternetPolicyMode.AllowAll;
    public List<string> AllowedDomains { get; init; } = new();
    public List<string> BlockedDomains { get; init; } = new();
    public List<string> PreservedLanSubnets { get; init; } = new()
    {
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16",
        "127.0.0.0/8"
    };
    public bool PreserveTeacherLanConnection { get; init; } = true;
}

public sealed record ApplicationPolicy
{
    public ApplicationPolicyMode Mode { get; init; } = ApplicationPolicyMode.AllowAll;
    public List<string> BlockedProcesses { get; init; } = new();
    public List<string> AllowedProcesses { get; init; } = new();
    public bool BlockPortableApps { get; init; }
}

public sealed record InstallExceptionRule(
    string Name,
    string MatchType, // "Path", "Sha256", "Publisher"
    string Value);

public sealed record InstallRestrictionPolicy
{
    public DriveInstallRestrictionMode Mode { get; init; } = DriveInstallRestrictionMode.AllowAll;
    public PolicyEnforcementMode EnforcementMode { get; init; } = PolicyEnforcementMode.Enforce;
    public bool BlockExeInstallers { get; init; } = true;
    public bool BlockMsiInstallers { get; init; } = true;
    public bool BlockMsixAppx { get; init; } = true;
    public bool BlockPortableExecutables { get; init; } = true;
    public bool PreserveDocumentWriteAccess { get; init; } = true;
    public List<InstallExceptionRule> Exceptions { get; init; } = new();
}

public sealed record WallpaperPolicy
{
    public string? ImageId { get; init; }
    public string? FileName { get; init; }
    public string? Sha256 { get; init; }
    public WallpaperFitStyle FitStyle { get; init; } = WallpaperFitStyle.Fill;
    public bool LockWallpaperChanges { get; init; }
    public bool RestorePrevious { get; init; }
}

public sealed record WallpaperLibraryItem(
    string ImageId,
    string Name,
    string FileName,
    string FilePath,
    string Sha256,
    long SizeBytes,
    WallpaperFitStyle DefaultFitStyle,
    DateTime AddedAtUtc);

public sealed record BrowserPolicy
{
    public string? HomepageUrl { get; init; }
    public List<string> StartupUrls { get; init; } = new();
    public bool AutoOpenOnWindowsLogon { get; init; }
    public bool ApplyToChrome { get; init; } = true;
    public bool ApplyToEdge { get; init; } = true;
    public bool LockBrowserSettings { get; init; }
    public bool RestorePrevious { get; init; }
}

public sealed record DeviceControlPolicy
{
    public bool BlockUsbStorage { get; init; }
    /// <summary>
    /// Security & usability invariant: USB keyboards and mice (HID class) are NEVER blocked.
    /// </summary>
    public bool AlwaysAllowHidKeyboardAndMouse => true;
    public bool BlockUsbDataCopy { get; init; }
    public bool BlockPrinters { get; init; }
    public bool BlockWebcam { get; init; }
    public bool MuteAudio { get; init; }
    public List<string> BlockedPeripheralClassIds { get; init; } = new();
}

public sealed record LabModeProfile
{
    public string ProfileId { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public LabModeKind Kind { get; init; } = LabModeKind.Custom;
    public string Description { get; init; } = string.Empty;
    public InternetPolicy Internet { get; init; } = new();
    public ApplicationPolicy Applications { get; init; } = new();
    public InstallRestrictionPolicy InstallRestriction { get; init; } = new();
    public DeviceControlPolicy Devices { get; init; } = new();
}

public sealed record DriveFreezePolicy
{
    public const string RequiredAgentExclusionPath = @"C:\ProgramData\TouchTechLab\Agent";
    public const string DefaultHomeworkExclusionPath = @"D:\BaiTap";

    public DriveFreezeMode Mode { get; init; } = DriveFreezeMode.None;
    public DriveFreezeBackend Backend { get; init; } = DriveFreezeBackend.UnifiedWriteFilter;
    public List<string> ExclusionPaths { get; init; } = new()
    {
        RequiredAgentExclusionPath,
        DefaultHomeworkExclusionPath
    };
    public bool PreserveAgentState => true;
    public bool ThawForMaintenance { get; init; }
    public bool PendingRebootRequired { get; init; }
    public int OverlayMaxSizeMb { get; init; } = 2048;
    public string BaselineSnapshotRoot { get; init; } = @"C:\ProgramData\TouchTechLab\Baselines";
}

public sealed record TamperProtectionPolicy
{
    public bool Enabled { get; init; }
    public bool BlockTaskManager { get; init; }
    public bool ProtectServiceStop { get; init; } = true;
    public bool AutoRelaunchTray { get; init; } = true;
    /// <summary>
    /// PBKDF2-SHA512 salted hash of the administrator exit password. Never plaintext.
    /// </summary>
    public string? AdminExitPasswordHash { get; init; }
    public DateTime? UpdatedAtUtc { get; init; }
}

public sealed record PolicySnapshot
{
    public long PolicyEpoch { get; init; }
    public PersistentLockState LockState { get; init; } = new();
    public InternetPolicy Internet { get; init; } = new();
    public ApplicationPolicy Applications { get; init; } = new();
    public InstallRestrictionPolicy InstallRestriction { get; init; } = new();
    public WallpaperPolicy Wallpaper { get; init; } = new();
    public BrowserPolicy Browser { get; init; } = new();
    public DeviceControlPolicy Devices { get; init; } = new();
    public DriveFreezePolicy DriveFreeze { get; init; } = new();
    public TamperProtectionPolicy TamperProtection { get; init; } = new();
    public DateTime UpdatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed record ApprovedSoftwarePackage
{
    public string PackageId { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Version { get; init; } = "1.0.0";
    public string InstallerFileName { get; init; } = string.Empty;
    public string InstallerType { get; init; } = "MSI"; // MSI, EXE, MSIX
    public string SilentInstallArgs { get; init; } = "/qn /norestart";
    public string SilentUninstallArgs { get; init; } = "/x";
    public string Sha256 { get; init; } = string.Empty;
    public string SignatureBase64 { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string StoragePath { get; init; } = string.Empty;
    public string ApprovedBy { get; init; } = string.Empty;
    public DateTime ApprovedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed record SoftwareDeploymentJob
{
    public string JobId { get; init; } = Guid.NewGuid().ToString("N");
    public string PackageId { get; init; } = string.Empty;
    public string PackageName { get; init; } = string.Empty;
    public string Operation { get; init; } = "Install"; // Install, Upgrade, Uninstall
    public int BatchSize { get; init; } = 10;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public Dictionary<string, SoftwareDeploymentDeviceStatus> DeviceStatuses { get; init; } = new();
}

public sealed record SoftwareDeploymentDeviceStatus(
    string DeviceId,
    string MachineName,
    string State, // Pending, Downloading, Installing, Succeeded, Failed
    int ProgressPercent,
    string Message,
    DateTime UpdatedAtUtc);

public sealed record UpdatePackageManifest
{
    public string Component { get; init; } = "StudentAgent"; // TeacherConsole | StudentAgent
    public string Version { get; init; } = "1.0.0";
    public string PackageFileName { get; init; } = string.Empty;
    public string Sha256 { get; init; } = string.Empty;
    public string SignatureBase64 { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public string ReleaseNotes { get; init; } = string.Empty;
    public DateTime PublishedAtUtc { get; init; } = DateTime.UtcNow;
}
