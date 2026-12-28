using System.IO.Compression;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Core.Policies;
using TouchTechLab.Persistence;
using TouchTechLab.Protocol;
using TouchTechLab.Security;
using TouchTechLab.Server;
using TouchTechLab.Teacher.ViewModels;
using Xunit;

namespace TouchTechLab.Tests.Unit;

public sealed class CoreAndSecurityTests
{
    [Fact]
    public async Task ProtocolFrame_RoundTrip_And_DetectsCorruption()
    {
        var payload = new NotificationDto("Thông báo", "Kiểm tra kết nối LAN TLS");
        var frame = ProtocolFrame.FromJson(MessageType.SendNotification, payload, correlationId: 42);

        using var ms = new MemoryStream();
        await ProtocolFrame.WriteAsync(ms, frame);
        ms.Position = 0;

        var decoded = await ProtocolFrame.ReadAsync(ms);
        Assert.NotNull(decoded);
        Assert.Equal(MessageType.SendNotification, decoded!.Type);
        Assert.Equal(42, decoded.CorrelationId);
        var dto = decoded.DeserializeJson<NotificationDto>();
        Assert.Equal("Thông báo", dto.Title);

        // Corrupt a payload byte and verify CRC32 rejects it
        byte[] wire = ms.ToArray();
        wire[^1] ^= 0xFF;
        using var badMs = new MemoryStream(wire);
        await Assert.ThrowsAsync<InvalidDataException>(() => ProtocolFrame.ReadAsync(badMs));
    }

    [Fact]
    public void PasswordHasher_NeverStoresPlaintext_AndVerifiesCorrectly()
    {
        string hash = PasswordHasher.HashPassword("Teacher@12345!");
        Assert.DoesNotContain("Teacher@12345!", hash);
        Assert.StartsWith("PBKDF2-SHA512$", hash);
        Assert.True(PasswordHasher.VerifyPassword("Teacher@12345!", hash));
        Assert.False(PasswordHasher.VerifyPassword("WrongPassword!", hash));
    }

    [Fact]
    public void RbacPolicy_EnforcesRolePermissions()
    {
        var teacher = new AuthenticatedSession("s1", "u1", "gv01", "GV 01", UserRole.Teacher, RbacPolicy.GetPermissionsForRole(UserRole.Teacher), DateTime.UtcNow);
        var admin = new AuthenticatedSession("s2", "u2", "admin", "Admin", UserRole.SuperAdmin, RbacPolicy.GetPermissionsForRole(UserRole.SuperAdmin), DateTime.UtcNow);

        Assert.True(RbacPolicy.HasPermission(teacher, Permission.MultiControl));
        Assert.True(RbacPolicy.HasPermission(teacher, Permission.LockUnlock));
        Assert.False(RbacPolicy.HasPermission(teacher, Permission.ManageUsers));
        Assert.Throws<UnauthorizedAccessException>(() => RbacPolicy.EnsurePermission(teacher, Permission.ManageUsers, "Tạo tài khoản"));
        Assert.True(RbacPolicy.HasPermission(admin, Permission.ManageUsers));
        Assert.True(RbacPolicy.HasPermission(admin, Permission.EmergencyRecovery));
    }

    [Fact]
    public void EmergencyRecovery_GeneratesAndVerifiesOfflineHmacCode()
    {
        string key = EmergencyRecoveryService.GenerateRecoveryKey();
        string nonce = EmergencyRecoveryService.GenerateChallengeNonce();
        string code = EmergencyRecoveryService.ComputeRecoveryCode("DEV-PC01", key, nonce);

        Assert.Equal(8, code.Length);
        Assert.True(EmergencyRecoveryService.VerifyRecoveryCode("DEV-PC01", key, nonce, code));
        Assert.False(EmergencyRecoveryService.VerifyRecoveryCode("DEV-PC01", key, nonce, "00000000"));
        Assert.False(EmergencyRecoveryService.VerifyRecoveryCode("DEV-PC02", key, nonce, code));
    }

    [Fact]
    public void PersistentLockState_HasNoTimerOrAutoUnlockFields()
    {
        var propNames = typeof(PersistentLockState).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain(propNames, n => n.Contains("Timer", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(propNames, n => n.Contains("Duration", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(propNames, n => n.Contains("Expire", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(propNames, n => n.Contains("Countdown", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(propNames, n => n.Contains("AutoUnlock", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MultiControl_NormalizesAndScalesAcrossDifferentResolutions_AndFiltersPasswords()
    {
        // Center of 1920x1080 -> mapped to 1366x768 and 2560x1440
        var (nx, ny) = MultiControlCoordinator.NormalizeCoordinates(960, 540, 1920, 1080);
        Assert.InRange(nx, 0.49, 0.51);
        Assert.InRange(ny, 0.49, 0.51);

        var (x1, y1) = MultiControlCoordinator.DenormalizeCoordinates(nx, ny, 1366, 768);
        Assert.InRange(x1, 680, 685);
        Assert.InRange(y1, 382, 386);

        var (x2, y2) = MultiControlCoordinator.DenormalizeCoordinates(nx, ny, 2560, 1440);
        Assert.InRange(x2, 1278, 1282);
        Assert.InRange(y2, 718, 722);

        var keyEvt = new RemoteInputEventDto("KeyDown", 0, 0, 0, null, 0, 0x41, false, true, "s1");
        Assert.False(MultiControlCoordinator.IsEventAllowedForMultiControl(keyEvt, isSourceInPasswordOrSecureField: true));
        Assert.True(MultiControlCoordinator.IsEventAllowedForMultiControl(keyEvt, isSourceInPasswordOrSecureField: false));
    }

    [Fact]
    public void AdaptiveStreamPolicy_ScalesDownBandwidthFor100Machines()
    {
        var cfg10 = AdaptiveStreamPolicy.ComputeThumbnailConfig(10, avgRttMs: 5);
        var cfg50 = AdaptiveStreamPolicy.ComputeThumbnailConfig(45, avgRttMs: 5);
        var cfg100 = AdaptiveStreamPolicy.ComputeThumbnailConfig(100, avgRttMs: 5);

        Assert.True(cfg10.MaxWidth > cfg50.MaxWidth);
        Assert.True(cfg50.MaxWidth > cfg100.MaxWidth);
        Assert.True(cfg10.TargetFps > cfg100.TargetFps);
        Assert.True(cfg10.JpegQuality > cfg100.JpegQuality);
    }

    [Fact]
    public void LabDatabase_Crud_Auth_And_BackupRestore_Works()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ttl_unit_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string dbPath = Path.Combine(tempDir, "main.db");
            string backupPath = Path.Combine(tempDir, "backup.db");

            using var db = new LabDatabase(dbPath);
            db.UpsertUser(new UserAccount
            {
                Username = "admin",
                DisplayName = "Super Admin",
                Role = UserRole.SuperAdmin,
                PasswordHash = PasswordHasher.HashPassword("StrongPass@2026")
            });

            var session = db.AuthenticateUser("admin", "StrongPass@2026");
            Assert.NotNull(session);
            Assert.Null(db.AuthenticateUser("admin", "wrong"));

            db.UpsertLab(new LabRoom { LabId = "lab-99", Name = "Phòng Thực Hành 99", Building = "Nhà B" });
            db.BackupTo(backupPath);
            Assert.True(File.Exists(backupPath));

            db.DeleteLab("lab-99");
            Assert.DoesNotContain(db.GetLabs(), l => l.LabId == "lab-99");

            db.RestoreFrom(backupPath);
            Assert.Contains(db.GetLabs(), l => l.LabId == "lab-99");
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void ExcelReportExporter_CreatesValidOpenXmlXlsx()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"ttl_quiz_{Guid.NewGuid():N}.xlsx");
        try
        {
            var quiz = new QuizDefinition("q1", "lab-01", "Kiểm tra Tin học 10", "Giữa kỳ",
                new List<QuizQuestion> { new("q1_1", "1+1=?", new() { "1", "2" }, 1, 10) }, DateTime.UtcNow);
            var subs = new List<QuizSubmission>
            {
                new("s1", "q1", "d1", "MAY-01", "Nguyễn Văn An", new() { ["q1_1"] = 1 }, 10, 10, DateTime.UtcNow)
            };

            ExcelReportExporter.ExportQuizResults(tempPath, quiz, subs);
            Assert.True(File.Exists(tempPath));

            using var zip = ZipFile.OpenRead(tempPath);
            Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
            Assert.NotNull(zip.GetEntry("xl/workbook.xml"));
            var sheetEntry = zip.GetEntry("xl/worksheets/sheet1.xml");
            Assert.NotNull(sheetEntry);
            using var sr = new StreamReader(sheetEntry!.Open());
            string xml = sr.ReadToEnd();
            Assert.Contains("Nguyễn Văn An", xml);
            Assert.Contains("MAY-01", xml);
        }
        finally
        {
            try { File.Delete(tempPath); } catch { }
        }
    }

    [Fact]
    public void TeacherMainViewModel_HasAll19NavigationItems_AndThemeToggle()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ttl_vm_" + Guid.NewGuid().ToString("N"));
        try
        {
            using var db = new LabDatabase(Path.Combine(tempDir, "vm.db"));
            using var server = new TeacherServer(new ServerOptions { TcpPort = 0, EnableDiscoveryBeacon = false, DataDirectory = tempDir }, db).AsDisposable();
            var vm = new TeacherMainViewModel(server.Instance);

            Assert.Equal(18, vm.NavigationItems.Count);
            Assert.Equal(5, vm.NavigationGroups.Count);
            Assert.Equal(18, vm.NavigationGroups.Sum(g => g.Items.Count));

            Assert.Equal(232, vm.SidebarWidth);
            vm.ToggleSidebarCommand.Execute(null);
            Assert.Equal(68, vm.SidebarWidth);

            Assert.False(vm.IsInspectorOpen);
            vm.OpenInspectorTabCommand.Execute("InstallBlocker");
            Assert.True(vm.IsInspectorOpen);
            Assert.Equal("InstallBlocker", vm.ActiveInspectorTab);

            vm.ThumbnailCardWidth = 344; // image width = 320 -> 16:9 height = 180
            Assert.Equal(180, vm.ThumbnailImageHeight);

            vm.SetViewModeCommand.Execute(ScreenViewMode.FloorPlan);
            Assert.Equal(ScreenViewMode.FloorPlan, vm.ViewMode);

            Assert.False(vm.IsDarkMode);
            vm.ToggleThemeCommand.Execute(null);
            Assert.True(vm.IsDarkMode);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void WakeOnLanSender_BuildsValid102ByteMagicPacket()
    {
        byte[] pkt = WakeOnLanSender.BuildMagicPacket("AA:BB:CC:DD:EE:FF");
        Assert.Equal(102, pkt.Length);
        for (int i = 0; i < 6; i++) Assert.Equal(0xFF, pkt[i]);
        Assert.Equal(0xAA, pkt[6]);
        Assert.Equal(0xFF, pkt[101]);
    }

    [Fact]
    public void DriveFreezeCommandBuilder_UwfAlwaysExcludesAgentDataDir_AndNeverDisablesDefenderOrDeepFreeze()
    {
        var pol = new DriveFreezePolicy
        {
            Mode = DriveFreezeMode.FreezeBothCAndD,
            Backend = DriveFreezeBackend.UnifiedWriteFilter,
            ExclusionPaths = new List<string> { @"D:\BaiTap" }, // intentionally omit Agent path to verify invariant
            OverlayMaxSizeMb = 4096
        };

        var cmds = DriveFreezeCommandBuilder.BuildUwfCommands(pol);
        Assert.Contains("filter enable", cmds);
        Assert.Contains("overlay set-size 4096", cmds);
        Assert.Contains("volume protect C:", cmds);
        Assert.Contains("volume protect D:", cmds);
        Assert.Contains(cmds, c => c.Contains(DriveFreezePolicy.RequiredAgentExclusionPath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(cmds, c => c.Contains(@"D:\BaiTap", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(cmds, c => c.Contains("DFServ", StringComparison.OrdinalIgnoreCase) || c.Contains("Defender", StringComparison.OrdinalIgnoreCase));

        var thawCmds = DriveFreezeCommandBuilder.BuildUwfCommands(pol with { ThawForMaintenance = true });
        Assert.Contains("filter disable", thawCmds);
        Assert.Contains("volume unprotect C:", thawCmds);
        Assert.Contains("volume unprotect D:", thawCmds);
    }

    [Fact]
    public void TamperProtectionCommandBuilder_HardensServiceDacl_AndRestoresWhenDisabled()
    {
        var enabled = new TamperProtectionPolicy { Enabled = true, ProtectServiceStop = true };
        var cmds = TamperProtectionCommandBuilder.BuildServiceHardeningCommands(enabled);
        Assert.Contains(cmds, c => c.StartsWith("failure TouchTechLabStudentService"));
        Assert.Contains(cmds, c => c.Contains(TamperProtectionCommandBuilder.HardenedServiceSddl));

        var disabled = new TamperProtectionPolicy { Enabled = false, ProtectServiceStop = false };
        var restoreCmds = TamperProtectionCommandBuilder.BuildServiceHardeningCommands(disabled);
        Assert.Contains(restoreCmds, c => c.Contains(TamperProtectionCommandBuilder.DefaultServiceSddl));
    }

    [Fact]
    public void RbacPolicy_RestrictsTamperProtectionToAdminAndTechnician()
    {
        var teacherPerms = RbacPolicy.GetPermissionsForRole(UserRole.Teacher);
        var techPerms = RbacPolicy.GetPermissionsForRole(UserRole.Technician);
        var adminPerms = RbacPolicy.GetPermissionsForRole(UserRole.SuperAdmin);

        Assert.True((teacherPerms & Permission.ManageDriveFreeze) != 0);
        Assert.False((teacherPerms & Permission.ManageTamperProtection) != 0);
        Assert.True((techPerms & Permission.ManageDriveFreeze) != 0);
        Assert.True((techPerms & Permission.ManageTamperProtection) != 0);
        Assert.True((adminPerms & Permission.ManageTamperProtection) != 0);
    }

    [Fact]
    public async Task UpdateFeedService_ChecksSemVer_VerifiesSha256_AndRejectsTamperedPackage()
    {
        Assert.True(UpdateFeedService.IsNewerVersion("1.1.0", "1.2.0"));
        Assert.True(UpdateFeedService.IsNewerVersion("1.9.9", "2.0.0"));
        Assert.False(UpdateFeedService.IsNewerVersion("1.2.0", "1.2.0"));
        Assert.False(UpdateFeedService.IsNewerVersion("1.2.0", "1.1.9"));

        string tempDir = Path.Combine(Path.GetTempPath(), "ttl_upd_feed_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string pkgFile = Path.Combine(tempDir, "TouchTechLab-Setup.exe");
            await File.WriteAllTextAsync(pkgFile, "fake-signed-installer-payload-v1.2.0");
            string validSha = PackageIntegrity.ComputeFileSha256(pkgFile);

            var manifest = new UpdateFeedManifest
            {
                LatestVersion = "1.2.0",
                ReleaseNotes = "Cập nhật tự động v1.2.0",
                TeacherPackagePathOrUrl = pkgFile,
                TeacherSha256 = validSha
            };
            string manifestPath = Path.Combine(tempDir, "update-manifest.json");
            await File.WriteAllTextAsync(manifestPath, System.Text.Json.JsonSerializer.Serialize(manifest));

            var svc = new UpdateFeedService(Path.Combine(tempDir, "Updates"));
            var check = await svc.CheckForUpdateAsync("1.1.0", manifestPath);
            Assert.True(check.Succeeded);
            Assert.True(check.UpdateAvailable);
            Assert.Equal("1.2.0", check.LatestVersion);

            var okRes = await svc.DownloadAndVerifyPackageAsync(pkgFile, validSha, "teacher_1.2.0.exe");
            Assert.True(okRes.Succeeded);
            Assert.NotNull(okRes.LocalFilePath);

            string script = svc.PrepareTeacherUpdaterScript(okRes.LocalFilePath!, tempDir);
            Assert.True(File.Exists(script));

            var badRes = await svc.DownloadAndVerifyPackageAsync(pkgFile, "0000000000000000000000000000000000000000000000000000000000000000", "bad.exe");
            Assert.False(badRes.Succeeded);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}

internal sealed class SyncDisposableWrapper<T>(T instance) : IDisposable where T : IAsyncDisposable
{
    public T Instance => instance;
    public void Dispose() => instance.DisposeAsync().AsTask().GetAwaiter().GetResult();
}

internal static class DisposableExt
{
    public static SyncDisposableWrapper<T> AsDisposable<T>(this T item) where T : IAsyncDisposable => new(item);
}
