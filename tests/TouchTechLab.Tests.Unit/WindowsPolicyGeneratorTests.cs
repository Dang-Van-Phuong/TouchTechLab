using System.Xml.Linq;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Core.Policies;
using Xunit;

namespace TouchTechLab.Tests.Unit;

public sealed class WindowsPolicyGeneratorTests
{
    [Fact]
    public void DriveInstallBlocker_GeneratesValidXml_ForDriveC_DriveD_Both_AndAuditMode()
    {
        var polBoth = new InstallRestrictionPolicy
        {
            Mode = DriveInstallRestrictionMode.BlockBothCAndD,
            EnforcementMode = PolicyEnforcementMode.Enforce,
            Exceptions = new() { new InstallExceptionRule("DevCpp", "Path", @"C:\Tools\DevCpp\*") }
        };

        string xml = DriveInstallBlockerPolicyGenerator.GenerateAppLockerXml(polBoth);
        var doc = XDocument.Parse(xml); // Must be 100% valid XML!
        Assert.Contains(@"C:\Users\*", xml);
        Assert.Contains(@"D:\*", xml);
        Assert.Contains(@"C:\Tools\DevCpp\*", xml);
        Assert.Contains(@"EnforcementMode=""Enabled""", xml);
        Assert.True(polBoth.PreserveDocumentWriteAccess);

        var polAudit = polBoth with { EnforcementMode = PolicyEnforcementMode.AuditOnly, Mode = DriveInstallRestrictionMode.BlockDriveD };
        string auditXml = DriveInstallBlockerPolicyGenerator.GenerateAppLockerXml(polAudit);
        _ = XDocument.Parse(auditXml);
        Assert.Contains(@"EnforcementMode=""AuditOnly""", auditXml);
        Assert.Contains(@"D:\*", auditXml);
        Assert.DoesNotContain(@"C:\Users\*", auditXml);
    }

    [Fact]
    public void WindowsFirewallPolicyBuilder_AlwaysPreservesLan_AndNeverDisablesFirewall()
    {
        var blockAll = new InternetPolicy { Mode = InternetPolicyMode.BlockAll };
        var cmds = WindowsFirewallPolicyBuilder.BuildNetshCommands(blockAll, "192.168.10.5");

        Assert.Contains(cmds, c => c.Contains("AllowLanSubnets") && c.Contains("192.168.0.0/16") && c.Contains("action=allow"));
        Assert.Contains(cmds, c => c.Contains("AllowTeacherServer") && c.Contains("192.168.10.5") && c.Contains("action=allow"));
        Assert.Contains(cmds, c => c.Contains("BlockAllOut") && c.Contains("action=block"));
        // NEVER disables Windows Firewall
        Assert.DoesNotContain(cmds, c => c.Contains("state off", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DeviceControlPolicy_AlwaysKeepsUsbKeyboardAndMouseAllowed()
    {
        var pol = new DeviceControlPolicy { BlockUsbStorage = true, BlockUsbDataCopy = true, BlockPrinters = true, BlockWebcam = true };
        Assert.True(pol.AlwaysAllowHidKeyboardAndMouse);
    }
}
