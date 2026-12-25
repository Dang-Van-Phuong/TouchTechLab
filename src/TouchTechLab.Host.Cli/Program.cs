using TouchTechLab.Agent.Core;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Persistence;
using TouchTechLab.Security;
using TouchTechLab.Server;

namespace TouchTechLab.Host.Cli;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string mode = args.FirstOrDefault()?.ToLowerInvariant() ?? "help";
        switch (mode)
        {
            case "server":
                return await RunTeacherServerAsync(args).ConfigureAwait(false);
            case "agent":
                return await RunStudentAgentAsync(args).ConfigureAwait(false);
            default:
                Console.WriteLine("TouchTech Lab Host CLI v1.0.0");
                Console.WriteLine("Cách dùng:");
                Console.WriteLine("  TouchTechLab.Host.Cli server [port=48700] [dataDir=./teacher_data]");
                Console.WriteLine("  TouchTechLab.Host.Cli agent [serverHost=127.0.0.1] [port=48700] [machineName=MAY-01]");
                return 0;
        }
    }

    private static async Task<int> RunTeacherServerAsync(string[] args)
    {
        int port = args.Length > 1 && int.TryParse(args[1], out int p) ? p : 48700;
        string dataDir = args.Length > 2 ? args[2] : Path.Combine(Environment.CurrentDirectory, "teacher_data");
        Directory.CreateDirectory(dataDir);

        using var db = new LabDatabase(Path.Combine(dataDir, "touchtechlab.db"));
        if (db.FindUserByUsername("admin") is null)
        {
            db.UpsertUser(new UserAccount
            {
                Username = "admin",
                DisplayName = "Quản trị viên Hệ thống",
                Role = UserRole.SuperAdmin,
                PasswordHash = PasswordHasher.HashPassword("TouchTech@2026")
            });
        }

        await using var server = new TeacherServer(new ServerOptions { TcpPort = port, DataDirectory = dataDir }, db);
        server.DeviceUpdated += d => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Máy {d.MachineName} ({d.IpAddress}) -> {d.Status}");
        await server.StartAsync().ConfigureAwait(false);
        Console.WriteLine($"TouchTech Lab Teacher Server đang lắng nghe TLS trên cổng {server.BoundPort}");
        Console.WriteLine($"Vân tay chứng chỉ SHA-256: {server.ServerCertThumbprint}");
        Console.WriteLine("Nhấn Ctrl+C để dừng...");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        try { await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
        return 0;
    }

    private static async Task<int> RunStudentAgentAsync(string[] args)
    {
        string host = args.Length > 1 ? args[1] : "127.0.0.1";
        int port = args.Length > 2 && int.TryParse(args[2], out int p) ? p : 48700;
        string name = args.Length > 3 ? args[3] : $"MAY-{Random.Shared.Next(1, 99):D2}";
        string dataDir = Path.Combine(Environment.CurrentDirectory, "agent_data", name);

        await using var agent = new StudentAgent(new AgentOptions
        {
            DeviceId = $"DEV-{name}",
            MachineName = name,
            ServerHost = host,
            ServerPort = port,
            DataDirectory = dataDir
        });
        agent.ConnectionStateChanged += c => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {name} kết nối máy chủ: {(c ? "THÀNH CÔNG" : "MẤT KẾT NỐI")}");
        await agent.StartAsync().ConfigureAwait(false);

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
        try { await Task.Delay(Timeout.Infinite, cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { }
        return 0;
    }
}
