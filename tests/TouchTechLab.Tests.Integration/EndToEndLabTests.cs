using System.IO.Compression;
using TouchTechLab.Agent.Core;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Persistence;
using TouchTechLab.Protocol;
using TouchTechLab.Security;
using TouchTechLab.Server;
using Xunit;

namespace TouchTechLab.Tests.Integration;

public sealed class EndToEndLabTests
{
    private static async Task<(string TempDir, LabDatabase Db, TeacherServer Server, AuthenticatedSession Admin)> CreateRunningServerAsync()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ttl_int_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var db = new LabDatabase(Path.Combine(tempDir, "lab.db"));
        db.UpsertUser(new UserAccount
        {
            Username = "admin",
            DisplayName = "Quản trị viên",
            Role = UserRole.SuperAdmin,
            PasswordHash = PasswordHasher.HashPassword("Admin@2026!")
        });
        var admin = db.AuthenticateUser("admin", "Admin@2026!")!;

        var server = new TeacherServer(new ServerOptions
        {
            BindAddress = "127.0.0.1",
            TcpPort = 0,
            EnableDiscoveryBeacon = false,
            DataDirectory = tempDir
        }, db);
        await server.StartAsync();
        return (tempDir, db, server, admin);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 8000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Điều kiện chờ trong bài kiểm thử tích hợp đã hết thời gian.");
            }
            await Task.Delay(40);
        }
    }

    [Fact]
    public async Task PersistentLock_SurvivesDisconnectAndAgentRestart_AndUnlocksViaEmergencyRecoveryOrUnlockAll()
    {
        var (tempDir, db, server, admin) = await CreateRunningServerAsync();
        string agentDir = Path.Combine(tempDir, "agent_01");
        try
        {
            var agentOpts = new AgentOptions
            {
                DeviceId = "DEV-LOCK-01",
                MachineName = "MAY-LOCK-01",
                ServerHost = "127.0.0.1",
                ServerPort = server.BoundPort,
                DataDirectory = agentDir,
                InitialReconnectDelayMs = 150,
                EnableScreenStreaming = false
            };
            var exec1 = new InMemoryPolicyExecutor();
            var agent1 = new StudentAgent(agentOpts, policyExecutor: exec1);
            await agent1.StartAsync();
            await WaitUntilAsync(() => agent1.IsConnected && server.ConnectedCount == 1);

            // 1. Teacher locks machine
            var lockRes = await server.SetLockStateAsync(admin, new[] { "DEV-LOCK-01" }, lockInput: true, blankScreen: true);
            Assert.Single(lockRes);
            Assert.True(lockRes[0].Succeeded);
            Assert.True(exec1.CurrentLockState.IsInputLocked);
            Assert.True(exec1.CurrentLockState.IsScreenBlanked);

            // 2. Disconnect & destroy agent (simulating network outage + machine reboot + closed Teacher Console)
            await agent1.DisposeAsync();

            // 3. Restart a brand new Agent instance pointed at unreachable port (offline reboot!)
            var offlineOpts = new AgentOptions
            {
                DeviceId = "DEV-LOCK-01",
                MachineName = "MAY-LOCK-01",
                ServerHost = "127.0.0.1",
                ServerPort = 1, // unreachable
                DataDirectory = agentDir,
                EnableScreenStreaming = false
            };
            var exec2 = new InMemoryPolicyExecutor();
            await using var agentOffline = new StudentAgent(offlineOpts, policyExecutor: exec2);

            // INVARIANT: Machine MUST STILL BE LOCKED even offline & after reboot!
            Assert.True(agentOffline.CurrentLockState.IsInputLocked);
            Assert.True(agentOffline.CurrentLockState.IsScreenBlanked);
            Assert.True(exec2.CurrentLockState.IsInputLocked);

            // 4. Test Offline Emergency Recovery (wrong code rejected, valid admin HMAC code unlocks!)
            string nonce = EmergencyRecoveryService.GenerateChallengeNonce();
            Assert.False(agentOffline.TryOfflineEmergencyUnlock(nonce, "DEADBEEF"));
            Assert.True(agentOffline.CurrentLockState.IsInputLocked);

            string validCode = server.GenerateEmergencyRecoveryCode(admin, "DEV-LOCK-01", nonce);
            Assert.True(agentOffline.TryOfflineEmergencyUnlock(nonce, validCode));
            Assert.False(agentOffline.CurrentLockState.IsInputLocked);
            Assert.False(agentOffline.CurrentLockState.IsScreenBlanked);

            // 5. Reconnect and verify UnlockAllAsync works cleanly
            var exec3 = new InMemoryPolicyExecutor();
            await using var agent3 = new StudentAgent(agentOpts, policyExecutor: exec3);
            await agent3.StartAsync();
            await WaitUntilAsync(() => agent3.IsConnected);

            await server.SetLockStateAsync(admin, new[] { "DEV-LOCK-01" }, lockInput: true, blankScreen: false);
            Assert.True(exec3.CurrentLockState.IsInputLocked);

            var unlockAll = await server.UnlockAllAsync(admin);
            Assert.True(unlockAll.All(r => r.Succeeded));
            Assert.False(exec3.CurrentLockState.IsInputLocked);
        }
        finally
        {
            await server.DisposeAsync();
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task NetworkOutage_AutoReconnect_And_RogueServerCertPinning_Works()
    {
        var (tempDir, db, server1, admin) = await CreateRunningServerAsync();
        int port = server1.BoundPort;
        string agentDir = Path.Combine(tempDir, "agent_recon");
        try
        {
            await using var agent = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-RECON-01",
                MachineName = "MAY-RECON-01",
                ServerHost = "127.0.0.1",
                ServerPort = port,
                DataDirectory = agentDir,
                InitialReconnectDelayMs = 150,
                EnableScreenStreaming = false
            });
            await agent.StartAsync();
            await WaitUntilAsync(() => agent.IsConnected && server1.ConnectedCount == 1);

            // Simulate server crash / network drop
            await server1.DisposeAsync();
            await WaitUntilAsync(() => !agent.IsConnected);

            // Start a ROGUE server with a different certificate on the SAME port -> agent MUST REJECT it!
            string rogueDir = Path.Combine(tempDir, "rogue");
            using var rogueDb = new LabDatabase(Path.Combine(rogueDir, "rogue.db"));
            await using var rogueServer = new TeacherServer(new ServerOptions
            {
                BindAddress = "127.0.0.1",
                TcpPort = port,
                EnableDiscoveryBeacon = false,
                DataDirectory = rogueDir
            }, rogueDb);
            await rogueServer.StartAsync();
            await Task.Delay(700);
            Assert.False(agent.IsConnected);
            Assert.Equal(0, rogueServer.ConnectedCount);
            await rogueServer.DisposeAsync();

            // Restart the LEGITIMATE server with same certificate -> agent automatically reconnects!
            await using var server2 = new TeacherServer(new ServerOptions
            {
                BindAddress = "127.0.0.1",
                TcpPort = port,
                EnableDiscoveryBeacon = false,
                DataDirectory = tempDir
            }, db);
            await server2.StartAsync();
            await WaitUntilAsync(() => agent.IsConnected && server2.ConnectedCount == 1);
            Assert.True(agent.ReconnectCount >= 1);

            // Revoke device -> immediately disconnected and refused
            await server2.RevokeDeviceAsync(admin, "DEV-RECON-01");
            await WaitUntilAsync(() => server2.ConnectedCount == 0);
        }
        finally
        {
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task MultiControl_DifferentResolutions_PasswordSkip_And_EmergencyStop()
    {
        var (tempDir, db, server, admin) = await CreateRunningServerAsync();
        try
        {
            var inj1 = new RecordingInputInjector { TargetScreenWidth = 1366, TargetScreenHeight = 768 };
            var inj2 = new RecordingInputInjector { TargetScreenWidth = 2560, TargetScreenHeight = 1440, SimulateSensitivePasswordField = true };

            await using var a1 = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-MC-1", MachineName = "MAY-MC-1", ServerHost = "127.0.0.1", ServerPort = server.BoundPort,
                DataDirectory = Path.Combine(tempDir, "mc1"), EnableScreenStreaming = false
            }, inputInjector: inj1, screenCapturer: new HeadlessScreenCapturer(1366, 768));

            await using var a2 = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-MC-2", MachineName = "MAY-MC-2", ServerHost = "127.0.0.1", ServerPort = server.BoundPort,
                DataDirectory = Path.Combine(tempDir, "mc2"), EnableScreenStreaming = false
            }, inputInjector: inj2, screenCapturer: new HeadlessScreenCapturer(2560, 1440));

            await a1.StartAsync();
            await a2.StartAsync();
            await WaitUntilAsync(() => server.ConnectedCount == 2);

            await server.StartMultiControlAsync(admin, new[] { "DEV-MC-1", "DEV-MC-2" });
            await WaitUntilAsync(() => server.MultiControl.GetPreFlightResults().Count == 2);

            // Send mouse click at normalized center (0.5, 0.5) and a keystroke
            var events = new[]
            {
                new RemoteInputEventDto("MouseDown", 0.5, 0.5, 0, "Left", 0, 0, false, true, null),
                new RemoteInputEventDto("KeyDown", 0, 0, 0, null, 0, 0x41, false, true, null)
            };
            int sent = server.BroadcastMultiControlInput(admin, events, isSourcePasswordField: false);
            Assert.Equal(2, sent);

            await WaitUntilAsync(() => server.MultiControl.GetActionReports().Count == 2);

            // Machine 1 (1366x768) receives scaled click (round(0.5*1365)=682, round(0.5*767)=384) AND keystroke
            Assert.Contains(inj1.AppliedEvents, e => e == "BTN:Left:DOWN:682,384");
            Assert.Contains(inj1.AppliedEvents, e => e == "KEY:65:DOWN");

            // Machine 2 (2560x1440, focused on password box) receives scaled click at 1280,720 and SKIPS password keystroke!
            Assert.Contains(inj2.AppliedEvents, e => e.StartsWith("BTN:Left:DOWN:1280,720"));
            Assert.DoesNotContain(inj2.AppliedEvents, e => e.StartsWith("KEY:"));
            var rep2 = server.MultiControl.GetActionReports().First(r => r.DeviceId == "DEV-MC-2");
            Assert.True(rep2.SkippedSensitiveField);

            // Emergency Stop immediately terminates Multi-Control on all student agents
            await server.StopMultiControlAsync(admin, isEmergencyStop: true);
            await WaitUntilAsync(() => a1.MultiControlState == MultiControlSessionState.EmergencyStopped &&
                                       a2.MultiControlState == MultiControlSessionState.EmergencyStopped);
        }
        finally
        {
            await server.DisposeAsync();
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task DriveInstallBlocker_Audit_Enforce_ErrorRollback_And_SoftwareUpdateRollback()
    {
        var (tempDir, db, server, admin) = await CreateRunningServerAsync();
        try
        {
            var exec = new InMemoryPolicyExecutor();
            bool allowUpdateHealthy = true;

            await using var agent = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-POL-01", MachineName = "MAY-POL-01", ServerHost = "127.0.0.1", ServerPort = server.BoundPort,
                DataDirectory = Path.Combine(tempDir, "pol1"), EnableScreenStreaming = false
            }, policyExecutor: exec, updateHealthCheck: _ => allowUpdateHealthy);

            await agent.StartAsync();
            await WaitUntilAsync(() => agent.IsConnected);

            // 1. AuditOnly mode for Drive C & D blocking
            var auditRes = await server.ApplyInstallRestrictionPolicyAsync(admin, new[] { "DEV-POL-01" },
                new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.BlockBothCAndD, EnforcementMode = PolicyEnforcementMode.AuditOnly });
            Assert.True(auditRes[0].Succeeded);
            Assert.Equal(DriveInstallRestrictionMode.BlockBothCAndD, exec.CurrentInstallRestriction.Mode);
            Assert.True(exec.CurrentInstallRestriction.PreserveDocumentWriteAccess);

            // 2. Simulated policy failure triggers automatic rollback
            exec.SimulateInstallPolicyError = true;
            var failRes = await server.ApplyInstallRestrictionPolicyAsync(admin, new[] { "DEV-POL-01" },
                new InstallRestrictionPolicy { Mode = DriveInstallRestrictionMode.BlockDriveD, EnforcementMode = PolicyEnforcementMode.Enforce });
            Assert.False(failRes[0].Succeeded);
            Assert.Equal(DriveInstallRestrictionMode.BlockBothCAndD, exec.CurrentInstallRestriction.Mode);

            // 3. Explicit rollback restores previous mode
            exec.SimulateInstallPolicyError = false;
            var rbRes = await server.RollbackInstallRestrictionPolicyAsync(admin, new[] { "DEV-POL-01" });
            Assert.True(rbRes[0].Succeeded);

            // 4. Auto-Update success + Auto-Update Rollback on unhealthy release
            string v11Zip = Path.Combine(tempDir, "agent_1.1.0.zip");
            using (var z = ZipFile.Open(v11Zip, ZipArchiveMode.Create))
            {
                using var sw = new StreamWriter(z.CreateEntry("payload.txt").Open());
                sw.Write("TouchTechLab v1.1.0 binary");
            }
            var m11 = server.PublishUpdatePackage(admin, "StudentAgent", "1.1.0", v11Zip, "Cải thiện hiệu năng");
            var updOk = await server.DistributeAgentUpdateAsync(admin, m11, new[] { "DEV-POL-01" });
            Assert.True(updOk[0].Succeeded);
            Assert.Equal("1.1.0", agent.UpdateManager.CurrentVersion);

            // Now simulate unhealthy v1.2.0 -> MUST rollback automatically to 1.1.0!
            allowUpdateHealthy = false;
            var m12 = server.PublishUpdatePackage(admin, "StudentAgent", "1.2.0", v11Zip, "Bản thử lỗi");
            var updFail = await server.DistributeAgentUpdateAsync(admin, m12, new[] { "DEV-POL-01" });
            Assert.False(updFail[0].Succeeded);
            Assert.Equal("1.1.0", agent.UpdateManager.CurrentVersion);
        }
        finally
        {
            await server.DisposeAsync();
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task FileDistribution_HomeworkCollection_And_QuizAutoGrading_EndToEnd()
    {
        var (tempDir, db, server, admin) = await CreateRunningServerAsync();
        try
        {
            QuizDefinition? receivedQuiz = null;
            await using var agent = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-EDU-01", MachineName = "MAY-EDU-01", ServerHost = "127.0.0.1", ServerPort = server.BoundPort,
                DataDirectory = Path.Combine(tempDir, "edu1"), EnableScreenStreaming = false
            });
            agent.QuizReceived += q => receivedQuiz = q;
            await agent.StartAsync();
            await WaitUntilAsync(() => agent.IsConnected);

            // 1. Teacher sends assignment file to student
            string srcFile = Path.Combine(tempDir, "DeBai.txt");
            string studentDestDir = Path.Combine(tempDir, "student_docs");
            await File.WriteAllTextAsync(srcFile, "Bài tập thực hành Tin học — TouchTech Lab");

            var sendRes = await server.SendFilesToStudentsAsync(admin, new[] { "DEV-EDU-01" },
                new[] { (srcFile, "BaiTap/DeBai.txt") }, studentDestDir);
            Assert.True(sendRes[0].Succeeded);
            Assert.Equal("Bài tập thực hành Tin học — TouchTech Lab",
                await File.ReadAllTextAsync(Path.Combine(studentDestDir, "BaiTap", "DeBai.txt")));

            // 2. Student submits homework -> Teacher organizes by MachineName_StudentName with SHA-256 verification
            string homeworkFile = Path.Combine(studentDestDir, "BaiLam.txt");
            await File.WriteAllTextAsync(homeworkFile, "Kết quả bài làm của học sinh Minh");
            await agent.SubmitHomeworkFileAsync(homeworkFile, "TranMinh");
            await WaitUntilAsync(() => db.GetFileTransfers().Any(f => f.Direction == "StudentSubmit" && f.Succeeded));

            // 3. Quiz dispatch strips answers, student submits, server auto-grades & exports Excel
            var quiz = new QuizDefinition("quiz-01", "lab-01", "Kiểm tra 15 phút", "Mạng máy tính",
                new List<QuizQuestion>
                {
                    new("q1", "Giao thức mã hóa tầng truyền tải?", new() { "HTTP", "TLS", "Telnet" }, 1, 5.0),
                    new("q2", "SQLite lưu dữ liệu tại đâu?", new() { "Tệp cục bộ", "Chỉ RAM" }, 0, 5.0)
                }, DateTime.UtcNow);
            await server.DispatchQuizAsync(admin, new[] { "DEV-EDU-01" }, quiz);
            await WaitUntilAsync(() => receivedQuiz is not null);
            Assert.All(receivedQuiz!.Questions, q => Assert.Equal(-1, q.CorrectChoiceIndex));

            agent.SubmitQuiz("quiz-01", "Trần Minh", new Dictionary<string, int> { ["q1"] = 1, ["q2"] = 0 });
            await WaitUntilAsync(() => db.GetQuizSubmissions("quiz-01").Count == 1);
            var graded = db.GetQuizSubmissions("quiz-01")[0];
            Assert.Equal(10.0, graded.Score);

            string xlsxPath = Path.Combine(tempDir, "BangDiem.xlsx");
            server.ExportQuizReportToExcel(admin, "quiz-01", xlsxPath);
            Assert.True(File.Exists(xlsxPath));
        }
        finally
        {
            await server.DisposeAsync();
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task DriveFreeze_And_TamperProtection_PersistAcrossRestart_AndVerifyAdminExitPassword()
    {
        var (tempDir, db, server, admin) = await CreateRunningServerAsync();
        try
        {
            string agentDataDir = Path.Combine(tempDir, "agent_freeze");
            var exec = new InMemoryPolicyExecutor();

            await using (var agent = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-FRZ-01",
                MachineName = "MAY-FRZ-01",
                ServerHost = "127.0.0.1",
                ServerPort = server.BoundPort,
                DataDirectory = agentDataDir,
                EnableScreenStreaming = false
            }, policyExecutor: exec))
            {
                await agent.StartAsync();
                await WaitUntilAsync(() => agent.IsConnected && server.ConnectedCount == 1);

                // 1. Apply Drive Freeze C: & D:
                var freezeRes = await server.ApplyDriveFreezePolicyAsync(admin, new[] { "DEV-FRZ-01" }, new DriveFreezePolicy
                {
                    Mode = DriveFreezeMode.FreezeBothCAndD,
                    Backend = DriveFreezeBackend.UnifiedWriteFilter,
                    ExclusionPaths = new List<string> { @"D:\BaiTap" }
                });
                Assert.True(freezeRes[0].Succeeded);
                Assert.Equal(DriveFreezeMode.FreezeBothCAndD, exec.CurrentDriveFreezePolicy.Mode);
                Assert.Contains(DriveFreezePolicy.RequiredAgentExclusionPath, exec.CurrentDriveFreezePolicy.ExclusionPaths);

                // 2. Verify Deep Freeze coexistence: refuses to freeze if Deep Freeze is already Frozen
                var dfConflict = exec.ApplyDriveFreezePolicy(new DriveFreezePolicy { Mode = DriveFreezeMode.FreezeC }, DeepFreezeState.Frozen);
                Assert.False(dfConflict.Succeeded);

                // 3. Apply Tamper Protection with Admin Exit Password (hashed PBKDF2, never plaintext)
                var tpRes = await server.ApplyTamperProtectionPolicyAsync(
                    admin,
                    new[] { "DEV-FRZ-01" },
                    enabled: true,
                    blockTaskManager: true,
                    protectServiceStop: true,
                    autoRelaunchTray: true,
                    adminExitPlaintextPassword: "LabAdmin#Exit2026!");
                Assert.True(tpRes[0].Succeeded);
                Assert.True(exec.CurrentTamperProtectionPolicy.Enabled);
                Assert.True(exec.CurrentTamperProtectionPolicy.BlockTaskManager);
                Assert.DoesNotContain("LabAdmin#Exit2026!", exec.CurrentTamperProtectionPolicy.AdminExitPasswordHash ?? string.Empty);

                // Wrong password fails; correct password succeeds
                Assert.False(agent.TryVerifyAdminExitPassword("WrongPassword"));
                Assert.True(agent.TryVerifyAdminExitPassword("LabAdmin#Exit2026!"));
            }

            // 4. Simulate offline restart (no server connection needed): policies persist & exit password still verifies locally
            var execAfterReboot = new InMemoryPolicyExecutor();
            await using var offlineAgent = new StudentAgent(new AgentOptions
            {
                DeviceId = "DEV-FRZ-01",
                MachineName = "MAY-FRZ-01",
                ServerHost = "127.0.0.1",
                ServerPort = 1, // unreachable
                DataDirectory = agentDataDir,
                EnableScreenStreaming = false
            }, policyExecutor: execAfterReboot);

            Assert.Equal(DriveFreezeMode.FreezeBothCAndD, offlineAgent.ActivePolicy.DriveFreeze.Mode);
            Assert.True(offlineAgent.ActivePolicy.TamperProtection.Enabled);
            Assert.True(execAfterReboot.CurrentTamperProtectionPolicy.Enabled);
            Assert.False(offlineAgent.TryVerifyAdminExitPassword("123456"));
            Assert.True(offlineAgent.TryVerifyAdminExitPassword("LabAdmin#Exit2026!"));
        }
        finally
        {
            await server.DisposeAsync();
            db.Dispose();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}
