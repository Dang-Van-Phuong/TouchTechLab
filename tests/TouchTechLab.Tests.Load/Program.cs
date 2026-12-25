using System.Diagnostics;
using TouchTechLab.Agent.Core;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Persistence;
using TouchTechLab.Protocol;
using TouchTechLab.Security;
using TouchTechLab.Server;

namespace TouchTechLab.Tests.Load;

/// <summary>
/// Real concurrent TCP/TLS Load & Stress Benchmark for TouchTech Lab.
/// Tests 1 -> 5 -> 10 -> 50 -> 100 real StudentAgent instances against a real TeacherServer.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        int[] tiers = { 1, 5, 10, 50, 100 };
        Console.WriteLine("==========================================================================");
        Console.WriteLine("  TOUCHTECH LAB — KIỂM THỬ HIỆU NĂNG & CHỊU TẢI THỰC TẾ (1 -> 100 MÁY)  ");
        Console.WriteLine("==========================================================================");

        bool allPassed = true;
        foreach (int count in tiers)
        {
            bool ok = await RunTierAsync(count).ConfigureAwait(false);
            if (!ok) allPassed = false;
        }

        Console.WriteLine("==========================================================================");
        Console.WriteLine(allPassed ? "KẾT QUẢ TỔNG THỂ: ĐẠT TẤT CẢ CÁC MỐC (1, 5, 10, 50, 100 MÁY)" : "KẾT QUẢ TỔNG THỂ: CÓ MỐC CHƯA ĐẠT");
        return allPassed ? 0 : 1;
    }

    private static async Task<bool> RunTierAsync(int agentCount)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ttl_load_{agentCount}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        var agents = new List<StudentAgent>(agentCount);
        int framesReceived = 0;

        using var db = new LabDatabase(Path.Combine(tempDir, "load.db"));
        db.UpsertUser(new UserAccount
        {
            Username = "admin",
            DisplayName = "Admin",
            Role = UserRole.SuperAdmin,
            PasswordHash = PasswordHasher.HashPassword("LoadTest@2026")
        });
        var admin = db.AuthenticateUser("admin", "LoadTest@2026")!;

        var server = new TeacherServer(new ServerOptions
        {
            BindAddress = "127.0.0.1",
            TcpPort = 0,
            EnableDiscoveryBeacon = false,
            DataDirectory = tempDir,
            HeartbeatIntervalSeconds = 15,
            ClientTimeoutSeconds = 45
        }, db);
        server.ScreenFrameReceived += _ => Interlocked.Increment(ref framesReceived);

        try
        {
            await server.StartAsync().ConfigureAwait(false);
            int port = server.BoundPort;

            var swConnect = Stopwatch.StartNew();
            for (int i = 1; i <= agentCount; i++)
            {
                string id = $"DEV-{agentCount}-{i:D3}";
                var agent = new StudentAgent(new AgentOptions
                {
                    DeviceId = id,
                    LabId = "lab-01",
                    MachineName = $"MAY-{i:D3}",
                    MacAddress = $"AA:BB:CC:DD:{(i / 256):X2}:{(i % 256):X2}",
                    ServerHost = "127.0.0.1",
                    ServerPort = port,
                    DataDirectory = Path.Combine(tempDir, "agents", id),
                    TelemetryIntervalMs = 2000,
                    InitialReconnectDelayMs = 150,
                    MaxReconnectDelayMs = 2000,
                    EnableScreenStreaming = true
                });
                agents.Add(agent);
            }

            await Task.WhenAll(agents.Select(a => a.StartAsync())).ConfigureAwait(false);
            bool connectedAll = await WaitForAsync(() => server.ConnectedCount == agentCount, 20_000).ConfigureAwait(false);
            swConnect.Stop();

            // Wait briefly for thumbnail frames
            await Task.Delay(1200).ConfigureAwait(false);

            var allIds = agents.Select(a => a.DeviceId).ToList();

            // Bulk Lock + UnlockAll benchmark
            var swLock = Stopwatch.StartNew();
            var lockRes = await server.SetLockStateAsync(admin, allIds, lockInput: true, blankScreen: false).ConfigureAwait(false);
            swLock.Stop();
            int lockOk = lockRes.Count(r => r.Succeeded);

            var swUnlock = Stopwatch.StartNew();
            var unlockRes = await server.UnlockAllAsync(admin).ConfigureAwait(false);
            swUnlock.Stop();
            int unlockOk = unlockRes.Count(r => r.Succeeded);

            // Multi-Control + Broadcast Fan-out benchmark
            await server.StartMultiControlAsync(admin, allIds).ConfigureAwait(false);
            var swMc = Stopwatch.StartNew();
            int mcSent = server.BroadcastMultiControlInput(admin, new[]
            {
                new RemoteInputEventDto("MouseMove", 0.5, 0.5, 0, null, 0, 0, false, true, null)
            }, isSourcePasswordField: false);
            swMc.Stop();
            await server.StopMultiControlAsync(admin, isEmergencyStop: true).ConfigureAwait(false);

            var swBcast = Stopwatch.StartNew();
            int bcastSent = server.FanOutBroadcastFrame(admin, allIds, new BroadcastFrameDto("b1", 1, 1280, 720, "jpeg", Convert.ToBase64String(new byte[4096])));
            swBcast.Stop();

            // Mass Disconnect & Auto-Reconnect benchmark (restart server on same port)
            await server.DisposeAsync().ConfigureAwait(false);
            await WaitForAsync(() => agents.All(a => !a.IsConnected), 10_000).ConfigureAwait(false);

            var swRecon = Stopwatch.StartNew();
            server = new TeacherServer(new ServerOptions
            {
                BindAddress = "127.0.0.1",
                TcpPort = port,
                EnableDiscoveryBeacon = false,
                DataDirectory = tempDir
            }, db);
            await server.StartAsync().ConfigureAwait(false);
            bool reconnectedAll = await WaitForAsync(() => server.ConnectedCount == agentCount, 25_000).ConfigureAwait(false);
            swRecon.Stop();

            long memMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);
            bool tierOk = connectedAll && lockOk == agentCount && unlockOk == agentCount &&
                          mcSent == agentCount && bcastSent == agentCount && reconnectedAll;

            Console.WriteLine(
                $"[Mốc {agentCount,3} máy] Kết nối TLS: {server.ConnectedCount}/{agentCount} ({swConnect.ElapsedMilliseconds}ms) | " +
                $"Frames: {framesReceived} | Lock: {lockOk}/{agentCount} ({swLock.ElapsedMilliseconds}ms) | " +
                $"UnlockAll: {unlockOk}/{agentCount} ({swUnlock.ElapsedMilliseconds}ms) | " +
                $"MultiCtrl: {mcSent}/{agentCount} ({swMc.ElapsedMilliseconds}ms) | " +
                $"Broadcast: {bcastSent}/{agentCount} ({swBcast.ElapsedMilliseconds}ms) | " +
                $"Reconnect: {(reconnectedAll ? "OK" : "FAIL")} ({swRecon.ElapsedMilliseconds}ms) | RAM: {memMb}MB -> {(tierOk ? "PASS" : "FAIL")}");

            return tierOk;
        }
        finally
        {
            await Task.WhenAll(agents.Select(a => a.DisposeAsync().AsTask())).ConfigureAwait(false);
            await server.DisposeAsync().ConfigureAwait(false);
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    private static async Task<bool> WaitForAsync(Func<bool> predicate, int timeoutMs)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!predicate())
        {
            if (DateTime.UtcNow > deadline) return false;
            await Task.Delay(50).ConfigureAwait(false);
        }
        return true;
    }
}
