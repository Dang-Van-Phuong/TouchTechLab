using TouchTechLab.Core.Enums;

namespace TouchTechLab.Core.Models;

public sealed record LabRoom
{
    public string LabId { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; init; } = string.Empty;
    public string Building { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int GridColumns { get; init; } = 6;
    public int GridRows { get; init; } = 5;
    public LabModeKind ActiveMode { get; init; } = LabModeKind.Study;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed record MachineGroup
{
    public string GroupId { get; init; } = Guid.NewGuid().ToString("N");
    public string LabId { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string? LeaderDeviceId { get; init; }
    public List<string> DeviceIds { get; init; } = new();
}

public sealed record DriveTelemetry(
    string Name,
    long TotalBytes,
    long FreeBytes)
{
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Round(UsedBytes * 100.0 / TotalBytes, 1) : 0;
}

public sealed record DisplayInfo(
    int Index,
    int Width,
    int Height,
    bool IsPrimary);

public sealed record MachineTelemetry
{
    public string DeviceId { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string IpAddress { get; init; } = string.Empty;
    public string MacAddress { get; init; } = string.Empty;
    public string LoggedInUser { get; init; } = string.Empty;
    public string OperatingSystem { get; init; } = string.Empty;
    public double CpuUsagePercent { get; init; }
    public long RamTotalMb { get; init; }
    public long RamUsedMb { get; init; }
    public DriveTelemetry? DriveC { get; init; }
    public DriveTelemetry? DriveD { get; init; }
    public string ActiveWindowTitle { get; init; } = string.Empty;
    public string ActiveProcessName { get; init; } = string.Empty;
    public string ActiveWebsite { get; init; } = string.Empty;
    public int VolumePercent { get; init; }
    public bool IsMuted { get; init; }
    public string AgentVersion { get; init; } = "1.0.0";
    public DeepFreezeState DeepFreezeState { get; init; } = DeepFreezeState.NotInstalled;
    public List<DisplayInfo> Displays { get; init; } = new();
    public DateTime CapturedAtUtc { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Persistent lock state. By strict design, NEVER includes duration, expiry, countdown, or auto-unlock fields.
/// </summary>
public sealed record PersistentLockState
{
    public bool IsInputLocked { get; init; }
    public bool IsScreenBlanked { get; init; }
    public string LockMessage { get; init; } = "Màn hình đã được giáo viên khóa.";
    public string LockedByUsername { get; init; } = string.Empty;
    public DateTime? LockedAtUtc { get; init; }
    public long PolicyEpoch { get; init; }
}

public sealed record StudentDevice
{
    public string DeviceId { get; init; } = string.Empty;
    public string LabId { get; init; } = string.Empty;
    public string MachineName { get; init; } = string.Empty;
    public string IpAddress { get; init; } = string.Empty;
    public string MacAddress { get; init; } = string.Empty;
    public string CertThumbprint { get; init; } = string.Empty;
    public string DeviceSecretHash { get; init; } = string.Empty;
    public string RecoveryKeyEncrypted { get; init; } = string.Empty;
    public bool IsRevoked { get; init; }
    public int FloorX { get; init; }
    public int FloorY { get; init; }
    public MachineStatus Status { get; init; } = MachineStatus.Offline;
    public PersistentLockState LockState { get; init; } = new();
    public MachineTelemetry? LatestTelemetry { get; init; }
    public DateTime RegisteredAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? LastSeenAtUtc { get; init; }
}

public sealed record UserAccount
{
    public string UserId { get; init; } = Guid.NewGuid().ToString("N");
    public string Username { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public UserRole Role { get; init; } = UserRole.Teacher;
    public string PasswordHash { get; init; } = string.Empty;
    public bool IsActive { get; init; } = true;
    public List<string> AssignedLabIds { get; init; } = new();
    public string GoogleEmail { get; init; } = string.Empty;
    public string GoogleSubjectId { get; init; } = string.Empty;
    public string AssignedRoomName { get; init; } = "PHONG-MAY-01";
    public string SchoolName { get; init; } = string.Empty;
    public string Province { get; init; } = string.Empty;
    public int MaxManagedLabs { get; init; } = 1;
    public DateTime CreatedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime? LastLoginAtUtc { get; init; }
}

public sealed record AuthenticatedSession(
    string SessionId,
    string UserId,
    string Username,
    string DisplayName,
    UserRole Role,
    Permission Permissions,
    DateTime IssuedAtUtc);

public sealed record AuditLogEntry
{
    public long Id { get; init; }
    public DateTime TimestampUtc { get; init; } = DateTime.UtcNow;
    public string ActorUsername { get; init; } = string.Empty;
    public UserRole ActorRole { get; init; }
    public string Action { get; init; } = string.Empty;
    public string TargetSummary { get; init; } = string.Empty;
    public bool Succeeded { get; init; } = true;
    public string Details { get; init; } = string.Empty;
}

public sealed record RunningProcessInfo(
    int ProcessId,
    string ProcessName,
    string WindowTitle,
    string ExecutablePath,
    long WorkingSetBytes,
    bool IsPortable);

public sealed record InstalledSoftwareInfo(
    string DisplayName,
    string Version,
    string Publisher,
    string InstallLocation,
    string UninstallCommand);

public sealed record UsageHistoryRecord(
    string DeviceId,
    string Category,
    string ItemName,
    DateTime StartedAtUtc,
    int DurationSeconds);

public sealed record CommandExecutionResult(
    string DeviceId,
    string MachineName,
    bool Succeeded,
    string Message,
    DateTime CompletedAtUtc);
