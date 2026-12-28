using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Persistence;
using TouchTechLab.Protocol;
using TouchTechLab.Security;

namespace TouchTechLab.Server;

public sealed partial class TeacherServer : IAsyncDisposable
{
    private readonly ServerOptions _options;
    private readonly LabDatabase _db;
    private readonly X509Certificate2 _serverCert;
    private readonly string _certThumbprint;
    private readonly ConcurrentDictionary<string, ConnectedStudentClient> _clients = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IncomingFileTransferState> _incomingFiles = new();
    private readonly ConcurrentDictionary<string, SoftwareDeploymentJob> _deploymentJobs = new();
    private readonly ConcurrentDictionary<string, List<ChatMessage>> _chatHistory = new();
    private readonly ConcurrentDictionary<string, HelpRequest> _helpRequests = new();
    private readonly ConcurrentDictionary<string, PollDefinition> _polls = new();
    private readonly ConcurrentDictionary<string, List<PollResponse>> _pollResponses = new();
    private readonly ConcurrentDictionary<string, List<StudentReward>> _rewards = new();
    private readonly ConcurrentDictionary<string, List<LessonPlanItem>> _lessonPlans = new();
    private readonly ConcurrentDictionary<string, List<UsageHistoryRecord>> _usageHistory = new();
    private readonly ConcurrentDictionary<string, List<AutoUpdateResultDto>> _updateResults = new();

    private TcpListener? _tcpListener;
    private UdpClient? _discoveryUdp;
    private CancellationTokenSource? _serverCts;
    private Task? _acceptLoopTask;
    private Task? _heartbeatLoopTask;
    private Task? _discoveryLoopTask;
    private long _correlationSeq;
    private long _policyEpoch;

    public LabDatabase Database => _db;
    public ServerOptions Options => _options;
    public MultiControlCoordinator MultiControl { get; } = new();
    public string ServerCertThumbprint => _certThumbprint;
    public int BoundPort { get; private set; }
    public bool IsRunning => _serverCts is not null && !_serverCts.IsCancellationRequested;
    public int ConnectedCount => _clients.Count;

    public event Action<StudentDevice>? DeviceUpdated;
    public event Action<ScreenFramePacketDto>? ScreenFrameReceived;
    public event Action<ChatMessage>? ChatMessageReceived;
    public event Action<HelpRequest>? HelpRequestReceived;
    public event Action<SoftwareDeployProgressDto>? SoftwareProgressReceived;
    public event Action<AutoUpdateResultDto>? AutoUpdateResultReceived;

    public TeacherServer(ServerOptions options, LabDatabase database)
    {
        _options = options;
        _db = database;

        Directory.CreateDirectory(_options.DataDirectory);
        Directory.CreateDirectory(_options.WallpapersDirectory);
        Directory.CreateDirectory(_options.PackagesDirectory);
        Directory.CreateDirectory(_options.UpdatesDirectory);
        Directory.CreateDirectory(_options.CollectedHomeworkDirectory);
        Directory.CreateDirectory(_options.RecordingsDirectory);

        string certPath = Path.Combine(_options.DataDirectory, "server_cert.pfx");
        _serverCert = _options.ServerCertificate
            ?? LabCertificateAuthority.LoadOrCreateServerCertificate(certPath, "TouchTechLab-Internal-Cert-Key");
        _certThumbprint = LabCertificateAuthority.GetSha256Thumbprint(_serverCert);

        if (long.TryParse(_db.GetSetting("policy_epoch"), out long savedEpoch))
        {
            _policyEpoch = savedEpoch;
        }
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        if (IsRunning) return Task.CompletedTask;

        _serverCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var ip = IPAddress.Parse(_options.BindAddress);
        _tcpListener = new TcpListener(ip, _options.TcpPort);
        _tcpListener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _tcpListener.Start(backlog: 256);
        BoundPort = ((IPEndPoint)_tcpListener.LocalEndpoint).Port;

        _acceptLoopTask = Task.Run(() => RunAcceptLoopAsync(_serverCts.Token));
        _heartbeatLoopTask = Task.Run(() => RunHeartbeatLoopAsync(_serverCts.Token));

        if (_options.EnableDiscoveryBeacon)
        {
            StartDiscoveryListener(_serverCts.Token);
        }

        return Task.CompletedTask;
    }

    private string GetUserRoomFilePath()
    {
        string localDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TouchTechLab", "Teacher");
        return Path.Combine(localDir, "teacher_room.txt");
    }

    public string RoomName
    {
        get => _options.RoomName;
        set
        {
            string normalized = string.IsNullOrWhiteSpace(value) ? "PHONG-MAY-01" : value.Trim();
            _options.RoomName = normalized;
            try
            {
                string userFile = GetUserRoomFilePath();
                Directory.CreateDirectory(Path.GetDirectoryName(userFile)!);
                File.WriteAllText(userFile, normalized);
            }
            catch { }
            try
            {
                Directory.CreateDirectory(_options.DataDirectory);
                File.WriteAllText(Path.Combine(_options.DataDirectory, "teacher_room.txt"), normalized);
            }
            catch { }
        }
    }

    private void LoadSavedRoomName()
    {
        try
        {
            string userFile = GetUserRoomFilePath();
            if (File.Exists(userFile))
            {
                string saved = File.ReadAllText(userFile).Trim();
                if (!string.IsNullOrWhiteSpace(saved))
                {
                    _options.RoomName = saved;
                    return;
                }
            }
            string roomFile = Path.Combine(_options.DataDirectory, "teacher_room.txt");
            if (File.Exists(roomFile))
            {
                string saved = File.ReadAllText(roomFile).Trim();
                if (!string.IsNullOrWhiteSpace(saved))
                    _options.RoomName = saved;
            }
        }
        catch { }
    }

    private void StartDiscoveryListener(CancellationToken ct)
    {
        LoadSavedRoomName();
        try
        {
            _discoveryUdp = new UdpClient();
            _discoveryUdp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _discoveryUdp.Client.Bind(new IPEndPoint(IPAddress.Any, _options.DiscoveryUdpPort));
            _discoveryLoopTask = Task.Run(() => RunDiscoveryLoopAsync(ct));
        }
        catch
        {
            // UDP discovery port may already be bound in multi-instance test setups
            _discoveryUdp?.Dispose();
            _discoveryUdp = null;
        }
    }

    private async Task RunDiscoveryLoopAsync(CancellationToken ct)
    {
        if (_discoveryUdp is null) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var result = await _discoveryUdp.ReceiveAsync(ct).ConfigureAwait(false);
                string probe = Encoding.UTF8.GetString(result.Buffer).Trim();
                if (!probe.StartsWith("TTL_DISCOVER", StringComparison.Ordinal)) continue;

                // Support NetSupport-style room matching: "TTL_DISCOVER|<RoomName>"
                string[] parts = probe.Split('|', 2);
                if (parts.Length == 2 && !string.IsNullOrWhiteSpace(parts[1]))
                {
                    if (!string.Equals(parts[1].Trim(), _options.RoomName, StringComparison.OrdinalIgnoreCase))
                        continue;
                }

                long ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                string payloadToSign = $"{_options.RoomName}|{BoundPort}|{_certThumbprint}|{ts}";
                string sig = LabCertificateAuthority.SignDataWithCertificate(_serverCert, Encoding.UTF8.GetBytes(payloadToSign));
                var beacon = new DiscoveryBeaconDto(_options.RoomName, GetPrimaryLanIp(), BoundPort, _certThumbprint, sig, ts);
                byte[] resp = JsonSerializer.SerializeToUtf8Bytes(beacon, ProtocolFrame.JsonOptions);
                await _discoveryUdp.SendAsync(resp, result.RemoteEndPoint, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private static string GetPrimaryLanIp()
    {
        try
        {
            foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                {
                    return ip.ToString();
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private async Task RunAcceptLoopAsync(CancellationToken ct)
    {
        if (_tcpListener is null) return;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tcpClient = await _tcpListener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                tcpClient.NoDelay = true;
                tcpClient.SendBufferSize = 262144;
                tcpClient.ReceiveBufferSize = 262144;
                _ = Task.Run(() => HandleIncomingClientAsync(tcpClient, ct), ct);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch { }
        }
    }

    private async Task HandleIncomingClientAsync(TcpClient tcpClient, CancellationToken ct)
    {
        string remoteIp = (tcpClient.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "unknown";
        SslStream? sslStream = null;
        ConnectedStudentClient? client = null;

        try
        {
            sslStream = new SslStream(tcpClient.GetStream(), leaveInnerStreamOpen: false);
            using var authCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            authCts.CancelAfter(TimeSpan.FromSeconds(10));

            await sslStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = _serverCert,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, authCts.Token).ConfigureAwait(false);

            var helloFrame = await ProtocolFrame.ReadAsync(sslStream, authCts.Token).ConfigureAwait(false);
            if (helloFrame is null || helloFrame.Type != MessageType.HelloRequest)
            {
                return;
            }

            var hello = helloFrame.DeserializeJson<HelloRequestDto>();
            var (accepted, respDto, resolvedLabId) = ProcessDeviceHandshake(hello, remoteIp);
            await ProtocolFrame.WriteAsync(sslStream, ProtocolFrame.FromJson(MessageType.HelloResponse, respDto, helloFrame.CorrelationId), authCts.Token).ConfigureAwait(false);

            if (!accepted)
            {
                return;
            }

            client = new ConnectedStudentClient(
                hello.DeviceId,
                resolvedLabId,
                hello.MachineName,
                remoteIp,
                tcpClient,
                sslStream,
                _options.OutboundChannelCapacity)
            {
                LatestTelemetry = hello.InitialTelemetry
            };

            if (_clients.TryRemove(hello.DeviceId, out var previous))
            {
                await previous.DisposeAsync().ConfigureAwait(false);
            }
            _clients[hello.DeviceId] = client;
            NotifyDeviceStatusChanged(hello.DeviceId);

            // Push adaptive thumbnail configuration based on total connected devices
            var thumbCfg = AdaptiveStreamPolicy.ComputeThumbnailConfig(_clients.Count, client.LastRttMs);
            client.TryEnqueue(ProtocolFrame.FromJson(MessageType.ScreenStreamConfig, thumbCfg, NextCorrelationId()));

            // Main read loop
            while (!ct.IsCancellationRequested && client.IsConnected)
            {
                var frame = await ProtocolFrame.ReadAsync(sslStream, ct).ConfigureAwait(false);
                if (frame is null) break;

                client.LastSeenAtUtc = DateTime.UtcNow;
                await HandleClientFrameAsync(client, frame, ct).ConfigureAwait(false);
            }
        }
        catch
        {
            // Connection terminated or handshake failed
        }
        finally
        {
            if (client is not null)
            {
                if (_clients.TryGetValue(client.DeviceId, out var current) && ReferenceEquals(current, client))
                {
                    _clients.TryRemove(client.DeviceId, out _);
                    NotifyDeviceStatusChanged(client.DeviceId);
                }
                await client.DisposeAsync().ConfigureAwait(false);
            }
            else
            {
                try { sslStream?.Dispose(); } catch { }
                try { tcpClient.Dispose(); } catch { }
            }
        }
    }

    private (bool Accepted, HelloResponseDto Response, string ResolvedLabId) ProcessDeviceHandshake(HelloRequestDto hello, string remoteIp)
    {
        if (string.IsNullOrWhiteSpace(hello.DeviceId) || string.IsNullOrWhiteSpace(hello.MachineName))
        {
            return (false, new HelloResponseDto(false, "Thiếu thông tin định danh máy học sinh.", null, null, null, _certThumbprint, null), string.Empty);
        }

        var existing = _db.GetDeviceWithPolicy(hello.DeviceId);
        if (existing is not null)
        {
            var (dev, policy) = existing.Value;
            if (dev.IsRevoked)
            {
                return (false, new HelloResponseDto(false, "Thiết bị đã bị thu hồi quyền kết nối.", null, null, null, _certThumbprint, null), dev.LabId);
            }

            bool secretOk = !string.IsNullOrWhiteSpace(hello.DeviceSecret) &&
                            PasswordHasher.VerifyPassword(hello.DeviceSecret, dev.DeviceSecretHash);
            bool tokenOk = !string.IsNullOrWhiteSpace(hello.EnrollmentToken) &&
                           string.Equals(hello.EnrollmentToken, _options.EnrollmentToken, StringComparison.Ordinal);

            if (!secretOk && !tokenOk)
            {
                return (false, new HelloResponseDto(false, "Xác thực thiết bị không hợp lệ.", null, null, null, _certThumbprint, null), dev.LabId);
            }

            string? assignedSecret = null;
            string secretHash = dev.DeviceSecretHash;
            if (!secretOk && tokenOk)
            {
                assignedSecret = PasswordHasher.GenerateSecureToken(24);
                secretHash = PasswordHasher.HashPassword(assignedSecret);
            }

            var updated = dev with
            {
                MachineName = hello.MachineName,
                IpAddress = string.IsNullOrWhiteSpace(hello.IpAddress) ? remoteIp : hello.IpAddress,
                MacAddress = hello.MacAddress,
                DeviceSecretHash = secretHash,
                LastSeenAtUtc = DateTime.UtcNow
            };
            var savedTamper = LoadDefaultTamperPolicy();
            if (savedTamper is not null)
                policy = policy with { TamperProtection = savedTamper };
            _db.UpsertDevice(updated, policy);
            return (true, new HelloResponseDto(true, "Kết nối lại thành công.", updated.LabId, assignedSecret, updated.RecoveryKeyEncrypted, _certThumbprint, policy), updated.LabId);
        }

        // New device enrollment requires valid enrollment token
        if (string.IsNullOrWhiteSpace(hello.EnrollmentToken) ||
            !string.Equals(hello.EnrollmentToken, _options.EnrollmentToken, StringComparison.Ordinal))
        {
            return (false, new HelloResponseDto(false, "Mã đăng ký phòng máy (Enrollment Token) không hợp lệ.", null, null, null, _certThumbprint, null), string.Empty);
        }

        string targetLabId = string.IsNullOrWhiteSpace(hello.LabId) ? (_db.GetLabs().FirstOrDefault()?.LabId ?? "lab-01") : hello.LabId;
        string newSecret = PasswordHasher.GenerateSecureToken(24);
        string recoveryKey = EmergencyRecoveryService.GenerateRecoveryKey();

        var existingDevices = _db.GetAllDevicesWithPolicies(targetLabId);
        int slot = existingDevices.Count;
        var newDevice = new StudentDevice
        {
            DeviceId = hello.DeviceId,
            LabId = targetLabId,
            MachineName = hello.MachineName,
            IpAddress = string.IsNullOrWhiteSpace(hello.IpAddress) ? remoteIp : hello.IpAddress,
            MacAddress = hello.MacAddress,
            CertThumbprint = _certThumbprint,
            DeviceSecretHash = PasswordHasher.HashPassword(newSecret),
            RecoveryKeyEncrypted = recoveryKey,
            FloorX = 24 + (slot % 6) * 180,
            FloorY = 24 + (slot / 6) * 110,
            RegisteredAtUtc = DateTime.UtcNow,
            LastSeenAtUtc = DateTime.UtcNow
        };
        var initialPolicy = new PolicySnapshot { PolicyEpoch = _policyEpoch };
        var defaultTamper = LoadDefaultTamperPolicy();
        if (defaultTamper is not null)
            initialPolicy = initialPolicy with { TamperProtection = defaultTamper };
        _db.UpsertDevice(newDevice, initialPolicy);

        return (true, new HelloResponseDto(true, "Đăng ký thiết bị thành công.", targetLabId, newSecret, recoveryKey, _certThumbprint, initialPolicy), targetLabId);
    }

    private TamperProtectionPolicy? _defaultTamperPolicy;

    private static string GetTamperPolicyFilePath()
    {
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TouchTechLab", "Teacher");
        return Path.Combine(dir, "tamper_policy.json");
    }

    private void SaveDefaultTamperPolicy(TamperProtectionPolicy policy)
    {
        _defaultTamperPolicy = policy;
        try
        {
            string path = GetTamperPolicyFilePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(policy, ProtocolFrame.JsonOptions));
        }
        catch { }
    }

    private TamperProtectionPolicy? LoadDefaultTamperPolicy()
    {
        if (_defaultTamperPolicy is not null) return _defaultTamperPolicy;
        try
        {
            string path = GetTamperPolicyFilePath();
            if (File.Exists(path))
            {
                _defaultTamperPolicy = JsonSerializer.Deserialize<TamperProtectionPolicy>(File.ReadAllText(path), ProtocolFrame.JsonOptions);
            }
        }
        catch { }
        return _defaultTamperPolicy;
    }

    private async Task HandleClientFrameAsync(ConnectedStudentClient client, ProtocolFrame frame, CancellationToken ct)
    {
        switch (frame.Type)
        {
            case MessageType.HeartbeatPong:
            {
                var pong = frame.DeserializeJson<HeartbeatDto>();
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                client.LastRttMs = Math.Max(0.5, nowMs - pong.TimestampUnixMs);
                break;
            }
            case MessageType.TelemetryReport:
            {
                client.LatestTelemetry = frame.DeserializeJson<MachineTelemetry>();
                NotifyDeviceStatusChanged(client.DeviceId);
                break;
            }
            case MessageType.CommandAck:
            {
                client.CompleteAck(frame.DeserializeJson<CommandAckDto>());
                break;
            }
            case MessageType.ScreenFrameData:
            case MessageType.ScreenshotData:
            {
                var pkt = frame.DeserializeJson<ScreenFramePacketDto>();
                client.LatestThumbnail = pkt;
                ScreenFrameReceived?.Invoke(pkt);
                break;
            }
            case MessageType.MultiControlPreFlightResponse:
            {
                MultiControl.RecordPreFlightResponse(frame.DeserializeJson<MultiControlPreFlightResponseDto>());
                break;
            }
            case MessageType.MultiControlActionReport:
            {
                MultiControl.RecordActionReport(frame.DeserializeJson<MultiControlActionReportDto>());
                break;
            }
            case MessageType.QueryProcessesResponse:
            {
                client.LatestProcesses = frame.DeserializeJson<List<RunningProcessInfo>>();
                break;
            }
            case MessageType.QueryInstalledSoftwareResponse:
            {
                client.LatestInstalledSoftware = frame.DeserializeJson<List<InstalledSoftwareInfo>>();
                break;
            }
            case MessageType.QueryUsageHistoryResponse:
            {
                _usageHistory[client.DeviceId] = frame.DeserializeJson<List<UsageHistoryRecord>>();
                break;
            }
            case MessageType.SoftwareDeployProgress:
            {
                var progress = frame.DeserializeJson<SoftwareDeployProgressDto>();
                if (_deploymentJobs.TryGetValue(progress.JobId, out var job))
                {
                    job.DeviceStatuses[progress.DeviceId] = new SoftwareDeploymentDeviceStatus(
                        progress.DeviceId, progress.MachineName, progress.State, progress.ProgressPercent, progress.Message, DateTime.UtcNow);
                }
                SoftwareProgressReceived?.Invoke(progress);
                break;
            }
            case MessageType.AutoUpdateResult:
            {
                var res = frame.DeserializeJson<AutoUpdateResultDto>();
                _updateResults.AddOrUpdate(res.TargetVersion,
                    _ => new List<AutoUpdateResultDto> { res },
                    (_, list) => { lock (list) { list.Add(res); } return list; });
                AutoUpdateResultReceived?.Invoke(res);
                break;
            }
            case MessageType.FileTransferOffer:
            {
                HandleIncomingFileOffer(client, frame.DeserializeJson<FileTransferOfferDto>());
                break;
            }
            case MessageType.FileTransferChunk:
            {
                await HandleIncomingFileChunkAsync(client, frame.DeserializeJson<FileTransferChunkDto>(), ct).ConfigureAwait(false);
                break;
            }
            case MessageType.AttendanceResponse:
            {
                var resp = frame.DeserializeJson<AttendanceResponseDto>();
                _db.RecordAttendance(new AttendanceRecord(
                    Guid.NewGuid().ToString("N"),
                    client.LabId,
                    client.DeviceId,
                    client.MachineName,
                    resp.StudentName,
                    resp.StudentCode,
                    true,
                    DateTime.UtcNow));
                break;
            }
            case MessageType.ChatMessagePacket:
            {
                var msg = frame.DeserializeJson<ChatMessage>();
                var list = _chatHistory.GetOrAdd(client.LabId, _ => new List<ChatMessage>());
                lock (list) list.Add(msg);
                ChatMessageReceived?.Invoke(msg);
                break;
            }
            case MessageType.HelpRequestPacket:
            {
                var req = frame.DeserializeJson<HelpRequest>();
                _helpRequests[req.RequestId] = req;
                HelpRequestReceived?.Invoke(req);
                break;
            }
            case MessageType.PollResponsePacket:
            {
                var resp = frame.DeserializeJson<PollResponse>();
                var list = _pollResponses.GetOrAdd(resp.PollId, _ => new List<PollResponse>());
                lock (list) list.Add(resp);
                break;
            }
            case MessageType.QuizSubmitPacket:
            {
                var rawSub = frame.DeserializeJson<QuizSubmission>();
                GradeAndStoreQuizSubmission(rawSub);
                break;
            }
        }
    }

    private async Task RunHeartbeatLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(_options.HeartbeatIntervalSeconds), ct).ConfigureAwait(false);
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var cutoff = DateTime.UtcNow.AddSeconds(-_options.ClientTimeoutSeconds);
                int count = _clients.Count;

                foreach (var kv in _clients.ToArray())
                {
                    if (kv.Value.LastSeenAtUtc < cutoff)
                    {
                        if (_clients.TryRemove(kv.Key, out var stale))
                        {
                            await stale.DisposeAsync().ConfigureAwait(false);
                            NotifyDeviceStatusChanged(kv.Key);
                        }
                        continue;
                    }

                    kv.Value.TryEnqueue(ProtocolFrame.FromJson(
                        MessageType.HeartbeatPing,
                        new HeartbeatDto(nowMs, count),
                        NextCorrelationId()));
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    public List<StudentDevice> GetDevices(string? labId = null, string? searchQuery = null, MachineStatus? statusFilter = null)
    {
        var dbDevices = _db.GetAllDevicesWithPolicies(labId);
        var result = new List<StudentDevice>(dbDevices.Count);
        foreach (var (dev, _) in dbDevices)
        {
            bool online = _clients.TryGetValue(dev.DeviceId, out var conn) && conn.IsConnected;
            MachineStatus status = dev.IsRevoked
                ? MachineStatus.Revoked
                : !online
                    ? MachineStatus.Offline
                    : dev.LockState.IsInputLocked || dev.LockState.IsScreenBlanked
                        ? MachineStatus.Locked
                        : MachineStatus.Online;

            var merged = dev with
            {
                Status = status,
                LatestTelemetry = conn?.LatestTelemetry,
                LastSeenAtUtc = conn?.LastSeenAtUtc ?? dev.LastSeenAtUtc
            };

            if (statusFilter.HasValue && merged.Status != statusFilter.Value) continue;
            if (!string.IsNullOrWhiteSpace(searchQuery))
            {
                bool match = merged.MachineName.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)
                    || merged.IpAddress.Contains(searchQuery, StringComparison.OrdinalIgnoreCase)
                    || (merged.LatestTelemetry?.LoggedInUser?.Contains(searchQuery, StringComparison.OrdinalIgnoreCase) ?? false);
                if (!match) continue;
            }
            result.Add(merged);
        }
        return result;
    }

    public bool TryGetConnectedClient(string deviceId, out ConnectedStudentClient? client) =>
        _clients.TryGetValue(deviceId, out client);

    public async Task RevokeDeviceAsync(AuthenticatedSession session, string deviceId)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageDevices, "Thu hồi thiết bị");
        _db.SetDeviceRevoked(deviceId, true);
        if (_clients.TryRemove(deviceId, out var conn))
        {
            conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.DisconnectNotice, new NotificationDto("Thu hồi", "Thiết bị đã bị thu hồi quyền kết nối."), NextCorrelationId()));
            await conn.DisposeAsync().ConfigureAwait(false);
        }
        LogAudit(session, "RevokeDevice", deviceId, true, "Đã thu hồi thiết bị");
        NotifyDeviceStatusChanged(deviceId);
    }

    public void UpdateFloorPosition(AuthenticatedSession session, string deviceId, int x, int y)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageLabs, "Sắp xếp sơ đồ phòng máy");
        _db.UpdateDeviceFloorPosition(deviceId, x, y);
        NotifyDeviceStatusChanged(deviceId);
    }

    internal long NextCorrelationId() => Interlocked.Increment(ref _correlationSeq);

    internal long NextPolicyEpoch()
    {
        long epoch = Interlocked.Increment(ref _policyEpoch);
        _db.SetSetting("policy_epoch", epoch.ToString());
        return epoch;
    }

    internal void LogAudit(AuthenticatedSession session, string action, string targets, bool succeeded, string details)
    {
        _db.AppendAuditLog(new AuditLogEntry
        {
            ActorUsername = session.Username,
            ActorRole = session.Role,
            Action = action,
            TargetSummary = targets,
            Succeeded = succeeded,
            Details = details
        });
    }

    internal async Task<List<CommandExecutionResult>> DispatchCommandAsync<TPayload>(
        IEnumerable<string> deviceIds,
        MessageType type,
        TPayload payload,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var effectiveTimeout = timeout ?? TimeSpan.FromSeconds(8);
        var tasks = ids.Select(async id =>
        {
            if (!_clients.TryGetValue(id, out var client) || !client.IsConnected)
            {
                return new CommandExecutionResult(id, id, false, "Máy học sinh đang ngoại tuyến.", DateTime.UtcNow);
            }
            var frame = ProtocolFrame.FromJson(type, payload, NextCorrelationId());
            var ack = await client.SendCommandAndWaitAckAsync(frame, effectiveTimeout, ct).ConfigureAwait(false);
            return new CommandExecutionResult(id, client.MachineName, ack.Succeeded, ack.Message, DateTime.UtcNow);
        });

        return (await Task.WhenAll(tasks).ConfigureAwait(false)).ToList();
    }

    private void NotifyDeviceStatusChanged(string deviceId)
    {
        var item = GetDevices().FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        if (item is not null)
        {
            DeviceUpdated?.Invoke(item);
        }
    }

    public async ValueTask DisposeAsync()
    {
        var cts = Interlocked.Exchange(ref _serverCts, null);
        if (cts is null) return;

        try { cts.Cancel(); } catch { }
        try { _tcpListener?.Stop(); } catch { }
        try { _discoveryUdp?.Dispose(); } catch { }

        var disconnectTasks = _clients.Values.Select(c => c.DisposeAsync().AsTask());
        await Task.WhenAll(disconnectTasks).ConfigureAwait(false);
        _clients.Clear();

        if (_acceptLoopTask is not null) { try { await _acceptLoopTask.ConfigureAwait(false); } catch { } }
        if (_heartbeatLoopTask is not null) { try { await _heartbeatLoopTask.ConfigureAwait(false); } catch { } }
        if (_discoveryLoopTask is not null) { try { await _discoveryLoopTask.ConfigureAwait(false); } catch { } }
        cts.Dispose();
    }
}
