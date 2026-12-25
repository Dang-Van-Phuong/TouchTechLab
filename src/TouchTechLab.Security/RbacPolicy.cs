using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Security;

public static class RbacPolicy
{
    public static Permission GetPermissionsForRole(UserRole role) => role switch
    {
        UserRole.SuperAdmin => (Permission)~0L,
        UserRole.Teacher =>
            Permission.ManageLabs |
            Permission.ManageDevices |
            Permission.MonitorScreens |
            Permission.RemoteControl |
            Permission.LockUnlock |
            Permission.MultiControl |
            Permission.Broadcast |
            Permission.ManageInternet |
            Permission.ManageApplications |
            Permission.ManageInstallRestrictions |
            Permission.ManageWallpaper |
            Permission.ManageBrowser |
            Permission.ManageDevicesHardware |
            Permission.DistributeCollectFiles |
            Permission.TeachingTools |
            Permission.ManageLabModes |
            Permission.ViewAuditLogs |
            Permission.PowerControl |
            Permission.ManageDriveFreeze,
        UserRole.Technician =>
            Permission.ManageLabs |
            Permission.ManageDevices |
            Permission.MonitorScreens |
            Permission.RemoteControl |
            Permission.LockUnlock |
            Permission.ManageInternet |
            Permission.ManageApplications |
            Permission.ManageInstallRestrictions |
            Permission.ManageWallpaper |
            Permission.ManageBrowser |
            Permission.ManageDevicesHardware |
            Permission.DeploySoftware |
            Permission.ManageLabModes |
            Permission.ViewAuditLogs |
            Permission.BackupRestore |
            Permission.ManageUpdates |
            Permission.ResetWindowsPassword |
            Permission.EmergencyRecovery |
            Permission.PowerControl |
            Permission.ManageDriveFreeze |
            Permission.ManageTamperProtection,
        UserRole.Student => Permission.None,
        _ => Permission.None
    };

    public static bool HasPermission(AuthenticatedSession? session, Permission required)
    {
        if (session is null)
        {
            return false;
        }
        return (session.Permissions & required) == required;
    }

    public static void EnsurePermission(AuthenticatedSession? session, Permission required, string operationName)
    {
        if (!HasPermission(session, required))
        {
            throw new UnauthorizedAccessException(
                $"Tài khoản '{session?.Username ?? "anonymous"}' không có quyền thực hiện '{operationName}' (yêu cầu quyền: {required}).");
        }
    }
}
