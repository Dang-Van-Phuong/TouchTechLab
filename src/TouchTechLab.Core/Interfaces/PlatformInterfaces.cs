using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Core.Interfaces;

public interface ISystemInfoProvider
{
    MachineTelemetry CollectTelemetry(string deviceId, string agentVersion);
    IReadOnlyList<RunningProcessInfo> GetRunningProcesses();
    IReadOnlyList<InstalledSoftwareInfo> GetInstalledSoftware();
    DeepFreezeState DetectDeepFreezeState();
}

public interface IScreenCapturer
{
    IReadOnlyList<DisplayInfo> GetDisplays();
    CapturedFrame CaptureDisplay(int displayIndex, int maxWidth, int maxHeight, int jpegQuality);
}

public sealed record CapturedFrame(
    int DisplayIndex,
    int SourceWidth,
    int SourceHeight,
    int EncodedWidth,
    int EncodedHeight,
    byte[] ImageBytes,
    string Format, // "jpeg" | "png" | "raw"
    long SequenceNumber,
    DateTime CapturedAtUtc);

public interface IInputInjector
{
    bool IsFocusedControlSensitivePasswordField();
    void MoveMouseNormalized(double normalizedX, double normalizedY, int displayIndex);
    void MouseButton(string button, bool isDown, double normalizedX, double normalizedY, int displayIndex);
    void MouseWheel(int delta, double normalizedX, double normalizedY, int displayIndex);
    void KeyEvent(int virtualKeyCode, bool isDown, bool isExtended);
}

public interface IPlatformPolicyExecutor
{
    PolicyApplyOutcome ApplyLockState(PersistentLockState state);
    PolicyApplyOutcome ApplyInternetPolicy(InternetPolicy policy, string teacherServerIp);
    PolicyApplyOutcome ApplyApplicationPolicy(ApplicationPolicy policy);
    PolicyApplyOutcome ApplyInstallRestrictionPolicy(InstallRestrictionPolicy policy);
    PolicyApplyOutcome RollbackInstallRestrictionPolicy();
    PolicyApplyOutcome ApplyWallpaperPolicy(WallpaperPolicy policy, string? localImagePath);
    PolicyApplyOutcome ApplyBrowserPolicy(BrowserPolicy policy);
    PolicyApplyOutcome ApplyDeviceControlPolicy(DeviceControlPolicy policy);
    PolicyApplyOutcome ExecutePowerAction(string action, string? targetUser = null, string? newPassword = null);
    PolicyApplyOutcome LaunchApplication(string executableOrUrl, string? arguments = null);
    PolicyApplyOutcome CloseApplication(string processName);
    PolicyApplyOutcome SetAudioVolume(int volumePercent, bool mute);
    PolicyApplyOutcome InstallApprovedPackage(ApprovedSoftwarePackage package, string localInstallerPath, string operation);
    PolicyApplyOutcome ApplyDriveFreezePolicy(DriveFreezePolicy policy, DeepFreezeState currentDeepFreezeState);
    PolicyApplyOutcome ApplyTamperProtectionPolicy(TamperProtectionPolicy policy);
    PolicyApplyOutcome ClearDriveD();
}

public sealed record PolicyApplyOutcome(
    bool Succeeded,
    string Message,
    bool WasAuditOnly = false,
    bool RolledBack = false,
    IReadOnlyList<string>? GeneratedArtifacts = null);

public interface ILocalPolicyStateStore
{
    PolicySnapshot Load();
    void Save(PolicySnapshot snapshot);
}
