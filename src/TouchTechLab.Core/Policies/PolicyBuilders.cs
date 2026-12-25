using System.Security;
using System.Text;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Core.Policies;

/// <summary>
/// Generates valid Windows AppLocker XML policies to block unauthorized software installations
/// (EXE, MSI, MSIX/APPX, portable apps) on Drive C, Drive D, or both, while strictly preserving
/// student write access for homework/documents on C: and D: and supporting AuditOnly, Exceptions, and Rollback.
/// </summary>
public static class DriveInstallBlockerPolicyGenerator
{
    private const string EveryoneSid = "S-1-1-0";
    private const string AdministratorsSid = "S-1-5-32-544";

    public static string GenerateAppLockerXml(InstallRestrictionPolicy policy)
    {
        string modeAttr = policy.Mode == DriveInstallRestrictionMode.AllowAll
            ? "NotConfigured"
            : policy.EnforcementMode == PolicyEnforcementMode.AuditOnly
                ? "AuditOnly"
                : "Enabled";

        var sb = new StringBuilder();
        sb.AppendLine(@"<AppLockerPolicy Version=""1"">");

        string exeMode = policy.BlockExeInstallers || policy.BlockPortableExecutables ? modeAttr : "NotConfigured";
        sb.AppendLine($@"  <RuleCollection Type=""Exe"" EnforcementMode=""{exeMode}"">");
        AppendPathRule(sb, "Allow", AdministratorsSid, "Cho phép Quản trị viên (Administrators)", "*");
        AppendPathRule(sb, "Allow", EveryoneSid, "Cho phép hệ điều hành Windows", @"%WINDIR%\*");
        AppendPathRule(sb, "Allow", EveryoneSid, "Cho phép phần mềm đã cài sẵn trong Program Files", @"%PROGRAMFILES%\*");

        foreach (var ex in policy.Exceptions)
        {
            if (ex.MatchType.Equals("Path", StringComparison.OrdinalIgnoreCase))
                AppendPathRule(sb, "Allow", EveryoneSid, $"Ngoại lệ: {ex.Name}", ex.Value);
            else if (ex.MatchType.Equals("Sha256", StringComparison.OrdinalIgnoreCase))
                AppendHashRule(sb, "Allow", EveryoneSid, $"Ngoại lệ SHA256: {ex.Name}", ex.Value);
            else if (ex.MatchType.Equals("Publisher", StringComparison.OrdinalIgnoreCase))
                AppendPublisherRule(sb, "Allow", EveryoneSid, $"Ngoại lệ Nhà phát hành: {ex.Name}", ex.Value);
        }

        if (policy.Mode is DriveInstallRestrictionMode.BlockDriveC or DriveInstallRestrictionMode.BlockBothCAndD)
        {
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn cài đặt/portable EXE từ thư mục người dùng ổ C:", @"C:\Users\*");
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn cài đặt/portable EXE từ thư mục tạm ổ C:", @"C:\Temp\*");
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn cài đặt/portable EXE từ ProgramData trái phép ổ C:", @"C:\ProgramData\*\*.exe");
        }

        if (policy.Mode is DriveInstallRestrictionMode.BlockDriveD or DriveInstallRestrictionMode.BlockBothCAndD)
        {
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn cài đặt/portable EXE trên ổ D:", @"D:\*");
        }
        sb.AppendLine("  </RuleCollection>");

        string msiMode = policy.BlockMsiInstallers ? modeAttr : "NotConfigured";
        sb.AppendLine($@"  <RuleCollection Type=""Msi"" EnforcementMode=""{msiMode}"">");
        AppendPathRule(sb, "Allow", AdministratorsSid, "Cho phép quản trị viên cài MSI", "*");
        if (policy.Mode is DriveInstallRestrictionMode.BlockDriveC or DriveInstallRestrictionMode.BlockBothCAndD)
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn bộ cài MSI trên ổ C:", @"C:\*");
        if (policy.Mode is DriveInstallRestrictionMode.BlockDriveD or DriveInstallRestrictionMode.BlockBothCAndD)
            AppendPathRule(sb, "Deny", EveryoneSid, "Chặn bộ cài MSI trên ổ D:", @"D:\*");
        sb.AppendLine("  </RuleCollection>");

        string appxMode = policy.BlockMsixAppx ? modeAttr : "NotConfigured";
        sb.AppendLine($@"  <RuleCollection Type=""Appx"" EnforcementMode=""{appxMode}"">");
        AppendPublisherRule(sb, "Allow", AdministratorsSid, "Cho phép quản trị viên cài MSIX/APPX", "*");
        if (policy.Mode == DriveInstallRestrictionMode.AllowAll)
            AppendPublisherRule(sb, "Allow", EveryoneSid, "Cho phép ứng dụng đóng gói mặc định", "*");
        sb.AppendLine("  </RuleCollection>");

        sb.AppendLine("</AppLockerPolicy>");
        return sb.ToString();
    }

    private static void AppendPathRule(StringBuilder sb, string action, string sid, string name, string path)
    {
        sb.AppendLine($@"    <FilePathRule Id=""{Guid.NewGuid()}"" Name=""{Escape(name)}"" Description=""TouchTech Lab Policy"" UserOrGroupSid=""{sid}"" Action=""{action}"">");
        sb.AppendLine($@"      <Conditions><FilePathCondition Path=""{Escape(path)}"" /></Conditions>");
        sb.AppendLine(@"    </FilePathRule>");
    }

    private static void AppendHashRule(StringBuilder sb, string action, string sid, string name, string sha256)
    {
        sb.AppendLine($@"    <FileHashRule Id=""{Guid.NewGuid()}"" Name=""{Escape(name)}"" Description=""TouchTech Lab Exception"" UserOrGroupSid=""{sid}"" Action=""{action}"">");
        sb.AppendLine($@"      <Conditions><FileHashCondition><FileHash Type=""SHA256"" Data=""0x{Escape(sha256)}"" SourceFileName=""approved.exe"" SourceFileLength=""0"" /></FileHashCondition></Conditions>");
        sb.AppendLine(@"    </FileHashRule>");
    }

    private static void AppendPublisherRule(StringBuilder sb, string action, string sid, string name, string publisher)
    {
        sb.AppendLine($@"    <FilePublisherRule Id=""{Guid.NewGuid()}"" Name=""{Escape(name)}"" Description=""TouchTech Lab Policy"" UserOrGroupSid=""{sid}"" Action=""{action}"">");
        sb.AppendLine($@"      <Conditions><FilePublisherCondition PublisherName=""{Escape(publisher)}"" ProductName=""*"" BinaryName=""*""><BinaryVersionRange LowSection=""*"" HighSection=""*"" /></FilePublisherCondition></Conditions>");
        sb.AppendLine(@"    </FilePublisherRule>");
    }

    private static string Escape(string s) => SecurityElement.Escape(s) ?? string.Empty;
}

/// <summary>
/// Builds Windows Firewall (netsh advfirewall) command sets for Internet policies that ALWAYS preserve LAN connectivity.
/// NEVER disables Windows Firewall or Windows Defender.
/// </summary>
public static class WindowsFirewallPolicyBuilder
{
    public const string RulePrefix = "TouchTechLab_Net_";

    public static IReadOnlyList<string> BuildNetshCommands(InternetPolicy policy, string teacherServerIp)
    {
        var cmds = new List<string>
        {
            $@"advfirewall firewall delete rule name=""{RulePrefix}BlockAllOut""",
            $@"advfirewall firewall delete rule name=""{RulePrefix}AllowLanSubnets""",
            $@"advfirewall firewall delete rule name=""{RulePrefix}AllowTeacherServer"""
        };

        if (policy.Mode == InternetPolicyMode.AllowAll) return cmds;

        string lanRanges = string.Join(",", policy.PreservedLanSubnets.Count > 0
            ? policy.PreservedLanSubnets
            : new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8" });

        cmds.Add($@"advfirewall firewall add rule name=""{RulePrefix}AllowLanSubnets"" dir=out action=allow remoteip={lanRanges} enable=yes");

        if (!string.IsNullOrWhiteSpace(teacherServerIp))
        {
            cmds.Add($@"advfirewall firewall add rule name=""{RulePrefix}AllowTeacherServer"" dir=out action=allow remoteip={teacherServerIp} enable=yes");
        }

        if (policy.Mode == InternetPolicyMode.BlockAll)
        {
            cmds.Add($@"advfirewall firewall add rule name=""{RulePrefix}BlockAllOut"" dir=out action=block remoteip=1.0.0.0-9.255.255.255,11.0.0.0-126.255.255.255,128.0.0.0-172.15.255.255,172.32.0.0-192.167.255.255,192.169.0.0-223.255.255.255 enable=yes");
        }

        return cmds;
    }
}
