using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TouchTechLab.Agent.Core;
using TouchTechLab.Windows;

namespace TouchTechLab.Student.Service;

[SupportedOSPlatform("windows")]
public sealed class StudentAgentWorker : BackgroundService
{
    private readonly ILogger<StudentAgentWorker> _logger;
    private readonly StudentSessionIpcServer _ipcServer = new();
    private TrayBridgedScreenCapturer? _screenCapturer;
    private StudentAgent? _agent;
    private volatile bool _allowTrayExit;

    public StudentAgentWorker(ILogger<StudentAgentWorker> logger)
    {
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "TouchTechLab", "Agent");
        Directory.CreateDirectory(dataDir);

        var options = LoadOrCreateAgentOptions(dataDir);
        _ipcServer.Start();

        var screenCapturer = new TrayBridgedScreenCapturer();
        _screenCapturer = screenCapturer;
        var sysInfo = new WindowsSystemInfoProvider(screenCapturer);
        var inputInjector = new TrayBridgedInputInjector(_ipcServer);
        var policyExecutor = new WindowsPolicyExecutor(
            dataDir,
            lockState => { _ = _ipcServer.SendToTrayAsync("LockState", lockState); },
            (imgPath, fit) => { _ = _ipcServer.SendToTrayAsync("ApplyWallpaper", new { Path = imgPath, FitStyle = (int)fit }); });

        _agent = new StudentAgent(options, sysInfo, screenCapturer, inputInjector, policyExecutor);

        _agent.ConnectionStateChanged += connected =>
        {
            _logger.LogInformation("TouchTech Lab Student Agent connection state: {Connected}", connected);
            _ = _ipcServer.SendToTrayAsync("ConnectionState", new { Connected = connected, Server = options.RoomName, Detail = _agent.LastConnectionDetail });
        };
        _agent.ConnectionDetailChanged += detail =>
        {
            _ = _ipcServer.SendToTrayAsync("ConnectionState", new { Connected = _agent.IsConnected, Server = options.RoomName, Detail = detail });
        };
        _agent.LockStateChanged += lockState => _ = _ipcServer.SendToTrayAsync("LockState", lockState);
        _agent.DriveFreezeChanged += df => _ = _ipcServer.SendToTrayAsync("DriveFreezeState", df);
        _agent.TamperProtectionChanged += tp =>
        {
            if (tp.Enabled) _allowTrayExit = false;
            _ = _ipcServer.SendToTrayAsync("TamperProtectionState", new { tp.Enabled, tp.BlockTaskManager, tp.ProtectServiceStop });
        };
        _agent.NotificationReceived += note => _ = _ipcServer.SendToTrayAsync("Notification", note);
        _agent.StreamConfigChanged += cfg => _ = _ipcServer.SendToTrayAsync("StreamConfig", cfg);
        _agent.BroadcastStarted += b => _ = _ipcServer.SendToTrayAsync("BroadcastStart", b);
        _agent.BroadcastFrameReceived += f => _ = _ipcServer.SendToTrayAsync("BroadcastFrame", f);
        _agent.WhiteboardStrokeReceived += s => _ = _ipcServer.SendToTrayAsync("WhiteboardStroke", s);
        _agent.BroadcastStopped += id => _ = _ipcServer.SendToTrayAsync("BroadcastStop", new { BroadcastId = id });
        _agent.ChatMessageReceived += m => _ = _ipcServer.SendToTrayAsync("ChatMessage", m);
        _agent.QuizReceived += q => _ = _ipcServer.SendToTrayAsync("QuizDispatch", q);
        _agent.AttendanceRequested += a => _ = _ipcServer.SendToTrayAsync("AttendanceRequest", a);

        _ipcServer.MessageFromTrayReceived += msg => HandleTrayMessage(msg);

        _logger.LogInformation("Khởi chạy TouchTechLabStudentService (DeviceId={DeviceId}, Server={Host}:{Port})",
            options.DeviceId, options.ServerHost, options.ServerPort);

        // Nếu máy đang ở chế độ Đóng băng Baseline (Windows Pro/Home), tự động khôi phục Downloads/Desktop/Documents/Ổ D về nguyên trạng ngay khi Windows khởi động
        if (_agent.ActivePolicy.DriveFreeze.Mode != TouchTechLab.Core.Enums.DriveFreezeMode.None && !_agent.ActivePolicy.DriveFreeze.ThawForMaintenance)
        {
            _ = Task.Run(() =>
            {
                var bootOutcome = policyExecutor.RunBootBaselineRestoreIfFrozen(_agent.ActivePolicy.DriveFreeze);
                _logger.LogInformation("Khôi phục Baseline khi khởi động: {Succeeded} — {Message}", bootOutcome.Succeeded, bootOutcome.Message);
            }, stoppingToken);
        }

        await _agent.StartAsync(stoppingToken).ConfigureAwait(false);
        _ = Task.Run(() => RunTrayWatchdogLoopAsync(stoppingToken), stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
    }

    private async Task RunTrayWatchdogLoopAsync(CancellationToken ct)
    {
        string trayExe = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Tray", "TouchTechLab.Student.Tray.exe"));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(3000, ct).ConfigureAwait(false);
                // Luôn tự động chạy ngầm Student Tray trong Session 1 khi máy khởi động (trừ khi Admin đã xác thực thoát)
                if (!_allowTrayExit && !SessionTrayLauncher.IsProcessRunning("TouchTechLab.Student.Tray") && File.Exists(trayExe))
                {
                    SessionTrayLauncher.TryLaunchInActiveConsoleSession(trayExe);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Tray watchdog iteration warning.");
            }
        }
    }

    private void HandleTrayMessage(SessionIpcMessage msg)
    {
        if (_agent is null) return;
        try
        {
            using var doc = JsonDocument.Parse(msg.PayloadJson);
            switch (msg.Type)
            {
                case "ScreenFrame":
                    if (_screenCapturer is not null)
                    {
                        int disp = doc.RootElement.GetProperty("DisplayIndex").GetInt32();
                        int sw = doc.RootElement.GetProperty("SourceWidth").GetInt32();
                        int sh = doc.RootElement.GetProperty("SourceHeight").GetInt32();
                        int ew = doc.RootElement.GetProperty("EncodedWidth").GetInt32();
                        int eh = doc.RootElement.GetProperty("EncodedHeight").GetInt32();
                        string b64 = doc.RootElement.GetProperty("ImageBase64").GetString() ?? string.Empty;
                        if (b64.Length > 0)
                            _screenCapturer.UpdateFrameFromTray(disp, sw, sh, ew, eh, Convert.FromBase64String(b64));
                    }
                    break;
                case "RequestInitialState":
                    var tp = _agent.ActivePolicy.TamperProtection;
                    _ = _ipcServer.SendToTrayAsync("ConnectionState", new { Connected = _agent.IsConnected, Server = _agent.Options.RoomName, Detail = _agent.LastConnectionDetail });
                    _ = _ipcServer.SendToTrayAsync("TamperProtectionState", new { tp.Enabled, tp.BlockTaskManager, tp.ProtectServiceStop });
                    _ = _ipcServer.SendToTrayAsync("DriveFreezeState", _agent.ActivePolicy.DriveFreeze);
                    _ = _ipcServer.SendToTrayAsync("LockState", _agent.ActivePolicy.LockState);
                    _ = _ipcServer.SendToTrayAsync("StreamConfig", _agent.CurrentStreamConfig);
                    break;
                case "AdminOpenAttempt":
                    string openPwd = doc.RootElement.GetProperty("Password").GetString() ?? string.Empty;
                    bool openAllowed = _agent.TryVerifyAdminExitPassword(openPwd);
                    _ = _ipcServer.SendToTrayAsync("AdminOpenResult", new { Succeeded = openAllowed });
                    break;
                case "AdminExitAttempt":
                    string pwd = doc.RootElement.GetProperty("Password").GetString() ?? string.Empty;
                    bool exitAllowed = _agent.TryVerifyAdminExitPassword(pwd);
                    if (exitAllowed)
                    {
                        _allowTrayExit = true;
                        _logger.LogInformation("Quản trị viên đã xác thực mật khẩu thoát ứng dụng Student Tray.");
                    }
                    else
                    {
                        _logger.LogWarning("Xác thực mật khẩu thoát ứng dụng Student Tray thất bại.");
                    }
                    _ = _ipcServer.SendToTrayAsync("AdminExitResult", new { Succeeded = exitAllowed });
                    break;
                case "EmergencyUnlockAttempt":
                    string nonce = doc.RootElement.GetProperty("Nonce").GetString() ?? string.Empty;
                    string code = doc.RootElement.GetProperty("Code").GetString() ?? string.Empty;
                    bool ok = _agent.TryOfflineEmergencyUnlock(nonce, code);
                    _ = _ipcServer.SendToTrayAsync("EmergencyUnlockResult", new { Succeeded = ok });
                    break;
                case "HelpRequest":
                    _agent.SendHelpRequest(
                        doc.RootElement.GetProperty("StudentName").GetString() ?? Environment.UserName,
                        doc.RootElement.GetProperty("Message").GetString() ?? "Cần giáo viên hỗ trợ");
                    break;
                case "ChatSend":
                    _agent.SendStudentChat(
                        doc.RootElement.GetProperty("StudentName").GetString() ?? Environment.UserName,
                        doc.RootElement.GetProperty("Content").GetString() ?? string.Empty);
                    break;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lỗi xử lý thông điệp IPC từ Student Tray.");
        }
    }

    private static AgentOptions LoadOrCreateAgentOptions(string dataDir)
    {
        string cfgPath = Path.Combine(dataDir, "agent_config.json");
        if (File.Exists(cfgPath))
        {
            try
            {
                var loaded = JsonSerializer.Deserialize<AgentOptions>(File.ReadAllText(cfgPath));
                if (loaded is not null)
                {
                    loaded.DataDirectory = dataDir;
                    return loaded;
                }
            }
            catch { }
        }

        var defaults = new AgentOptions
        {
            DeviceId = $"WIN-{Environment.MachineName}",
            MachineName = Environment.MachineName,
            DataDirectory = dataDir
        };
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(defaults, new JsonSerializerOptions { WriteIndented = true }));
        return defaults;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_agent is not null) await _agent.DisposeAsync().ConfigureAwait(false);
        await _ipcServer.DisposeAsync().ConfigureAwait(false);
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }
}

[SupportedOSPlatform("windows")]
public static class Program
{
    public static async Task Main(string[] args)
    {
        if (args.Any(a => a.Equals("--provision-student", StringComparison.OrdinalIgnoreCase)))
        {
            ProvisionStudentFromInstaller(args);
            return;
        }

        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddWindowsService(o => o.ServiceName = "TouchTechLabStudentService");
        builder.Services.AddHostedService<StudentAgentWorker>();
        var host = builder.Build();
        await host.RunAsync().ConfigureAwait(false);
    }

    private static void ProvisionStudentFromInstaller(string[] args)
    {
        string GetArg(string name, string fallback = "")
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        string dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "TouchTechLab", "Agent");
        Directory.CreateDirectory(dataDir);

        string roomName = GetArg("--room", "PHONG-MAY-01").Trim();
        if (string.IsNullOrWhiteSpace(roomName)) roomName = "PHONG-MAY-01";
        string serverIp = GetArg("--server", "AUTO").Trim();
        if (string.IsNullOrWhiteSpace(serverIp)) serverIp = "AUTO";
        int serverPort = int.TryParse(GetArg("--port", "48700"), out int p) ? p : 48700;
        string studentAccount = GetArg("--student-account", Environment.MachineName);
        string exitPassword = GetArg("--exit-password", string.Empty);

        var options = new AgentOptions
        {
            DeviceId = $"WIN-{Environment.MachineName}",
            LabId = roomName,
            RoomName = roomName,
            MachineName = string.IsNullOrWhiteSpace(studentAccount) ? Environment.MachineName : studentAccount,
            StudentAccountName = studentAccount,
            ServerHost = serverIp,
            ServerPort = serverPort,
            DataDirectory = dataDir
        };

        string cfgPath = Path.Combine(dataDir, "agent_config.json");
        File.WriteAllText(cfgPath, JsonSerializer.Serialize(options, new JsonSerializerOptions { WriteIndented = true }));

        if (!string.IsNullOrWhiteSpace(exitPassword))
        {
            var store = new SignedLocalPolicyStore(dataDir);
            var existing = store.Load();
            string pwdHash = TouchTechLab.Security.PasswordHasher.HashPassword(exitPassword);
            var updated = existing with
            {
                TamperProtection = new TouchTechLab.Core.Models.TamperProtectionPolicy
                {
                    Enabled = true,
                    BlockTaskManager = true,
                    ProtectServiceStop = true,
                    AutoRelaunchTray = true,
                    AdminExitPasswordHash = pwdHash,
                    UpdatedAtUtc = DateTime.UtcNow
                },
                UpdatedAtUtc = DateTime.UtcNow
            };
            store.Save(updated);
        }
    }
}
