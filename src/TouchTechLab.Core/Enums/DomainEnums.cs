namespace TouchTechLab.Core.Enums;

public enum MachineStatus
{
    Offline = 0,
    Online = 1,
    Locked = 2,
    Updating = 3,
    Revoked = 4
}

public enum UserRole
{
    Student = 0,
    Technician = 1,
    Teacher = 2,
    SuperAdmin = 3
}

[Flags]
public enum Permission : long
{
    None = 0,
    ManageLabs = 1L << 0,
    ManageDevices = 1L << 1,
    MonitorScreens = 1L << 2,
    RemoteControl = 1L << 3,
    LockUnlock = 1L << 4,
    MultiControl = 1L << 5,
    Broadcast = 1L << 6,
    ManageInternet = 1L << 7,
    ManageApplications = 1L << 8,
    ManageInstallRestrictions = 1L << 9,
    ManageWallpaper = 1L << 10,
    ManageBrowser = 1L << 11,
    ManageDevicesHardware = 1L << 12,
    DeploySoftware = 1L << 13,
    DistributeCollectFiles = 1L << 14,
    TeachingTools = 1L << 15,
    ManageLabModes = 1L << 16,
    ManageUsers = 1L << 17,
    ViewAuditLogs = 1L << 18,
    BackupRestore = 1L << 19,
    ManageUpdates = 1L << 20,
    ResetWindowsPassword = 1L << 21,
    EmergencyRecovery = 1L << 22,
    PowerControl = 1L << 23,
    ManageDriveFreeze = 1L << 24,
    ManageTamperProtection = 1L << 25
}

public enum DriveFreezeMode
{
    None = 0,
    FreezeC = 1,
    FreezeD = 2,
    FreezeBothCAndD = 3
}

public enum DriveFreezeBackend
{
    UnifiedWriteFilter = 0,
    BaselineRestore = 1
}

public enum InternetPolicyMode
{
    AllowAll = 0,
    BlockAll = 1,
    AllowListOnly = 2,
    BlockList = 3
}

public enum ApplicationPolicyMode
{
    AllowAll = 0,
    BlockList = 1,
    AllowListOnly = 2
}

public enum DriveInstallRestrictionMode
{
    AllowAll = 0,
    BlockDriveC = 1,
    BlockDriveD = 2,
    BlockBothCAndD = 3
}

public enum PolicyEnforcementMode
{
    AuditOnly = 0,
    Enforce = 1
}

public enum WallpaperFitStyle
{
    Fill = 0,
    Fit = 1,
    Stretch = 2,
    Center = 3,
    Tile = 4
}

public enum LabModeKind
{
    Study = 0,
    Practice = 1,
    Exam = 2,
    Maintenance = 3,
    Free = 4,
    Custom = 5
}

public enum BroadcastSourceKind
{
    TeacherScreen = 0,
    StudentScreen = 1,
    ApplicationWindow = 2,
    VideoAudio = 3,
    Whiteboard = 4
}

public enum ScreenViewMode
{
    Grid = 0,
    List = 1,
    FloorPlan = 2
}

public enum MultiControlSessionState
{
    Idle = 0,
    Running = 1,
    Paused = 2,
    EmergencyStopped = 3
}

public enum DeepFreezeState
{
    NotInstalled = 0,
    Frozen = 1,
    Thawed = 2,
    Unknown = 3
}

public enum NavigationSection
{
    Overview = 0,
    Labs = 1,
    Monitoring = 2,
    RemoteControl = 3,
    MultiControl = 4,
    Broadcast = 5,
    Internet = 6,
    Applications = 7,
    SoftwareDeployment = 8,
    Wallpaper = 9,
    Browser = 10,
    Devices = 11,
    Files = 12,
    Communication = 13,
    Exams = 14,
    AuditLogs = 15,
    Administration = 16,
    Updates = 17,
    Settings = 18,
    UserGuide = 19,
    RandomPicker = 20,
    Whiteboard = 21
}
