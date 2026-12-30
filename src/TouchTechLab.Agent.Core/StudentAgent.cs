using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Security;

namespace TouchTechLab.Agent.Core;

public sealed class StudentAgent : IAsyncDisposable
{
    private readonly AgentOptions _options;
    private readonly ISystemInfoProvider _systemInfo;
    private readonly IScreenCapturer _screenCapturer;
    private readonly IInputInjector _inputInjector;
    private readonly IPlatformPolicyExecutor _policyExecutor;
    private readonly SignedLocalPolicyStore _localStore;
    private readonly AutoUpdateManager _updateManager;

    private readonly ConcurrentDictionary<string, StagedIncomingTransfer> _stagedFiles = new();
    private readonly ConcurrentDictionary<string, StagedSoftwareDeploy> _stagedSoftware = new();
    private readonly ConcurrentDictionary<string, StagedUpdate> _stagedUpdates = new();

    private CancellationTokenSource? _cts;
    private Task? _connectionLoopTask;
    private Channel<ProtocolFrame>? _outboundChannel;
    private X509Certificate2? _lastServerCert;
    private PolicySnapshot _activePolicy;
    private string? _deviceSecret;
    private string? _recoveryKey;
    private string? _activeMultiControlSessionId;
    private MultiControlSessionState _multiControlState = MultiControlSessionState.Idle;
    private ScreenStreamConfigDto _streamConfig = new(true, 0, 960, 540, 70, 10.0, true);
    private long _correlationSeq;

    public bool IsConnected { get; private set; }
    public int ReconnectCount { get; private set; }
    public string DeviceId => _options.DeviceId;
    public PolicySnapshot ActivePolicy => _activePolicy;
    public PersistentLockState CurrentLockState => _activePolicy.LockState;
    public MultiControlSessionState MultiControlState => _multiControlState;
    public AutoUpdateManager UpdateManager => _updateManager;
    public ScreenStreamConfigDto CurrentStreamConfig => _streamConfig;

    public event Action<bool>? ConnectionStateChanged;
    public event Action<PersistentLockState>? LockStateChanged;
    public event Action<NotificationDto>? NotificationReceived;
    public event Action<ScreenStreamConfigDto>? StreamConfigChanged;
    public event Action<BroadcastStartDto>? BroadcastStarted;
    public event Action<BroadcastFrameDto>? BroadcastFrameReceived;
    public event Action<WhiteboardStrokeDto>? WhiteboardStrokeReceived;
    public event Action<string>? BroadcastStopped;
    public event Action<ChatMessage>? ChatMessageReceived;
    public event Action<QuizDefinition>? QuizReceived;
    public event Action<PollDefinition>? PollReceived;
    public event Action<AttendanceRequestDto>? AttendanceRequested;
    public event Action<DriveFreezePolicy>? DriveFreezeChanged;
    public event Action<TamperProtectionPolicy>? TamperProtectionChanged;

    private sealed class StagedIncomingTransfer
    {
        public FileTransferOfferDto Offer { get; init; } = null!;
        public string TempPath { get; init; } = string.Empty;
        public string FinalPath { get; init; } = string.Empty;
        public FileStream Stream { get; init; } = null!;
    }

    private sealed class StagedSoftwareDeploy
    {
        public SoftwareDeployStartDto Start { get; init; } = null!;
        public string FilePath { get; init; } = string.Empty;
        public FileStream Stream { get; init; } = null!;
    }

    private sealed class StagedUpdate
    {
        public AutoUpdateOfferDto Offer { get; init; } = null!;
        public string FilePath { get; init; } = string.Empty;
        public FileStream Stream { get; init; } = null!;
    }

    public StudentAgent(
        AgentOptions options,
        ISystemInfoProvider? systemInfo = null,
        IScreenCapturer? screenCapturer = null,
        IInputInjector? inputInjector = null,
        IPlatformPolicyExecutor? policyExecutor = null,
        Func<string, bool>? updateHealthCheck = null)
    {
        _options = options;
        Directory.CreateDirectory(_options.DataDirectory);

        _systemInfo = systemInfo ?? new DefaultSystemInfoProvider(_options.MachineName, _options.MacAddress);
        _screenCapturer = screenCapturer ?? new HeadlessScreenCapturer();
        _inputInjector = inputInjector ?? new RecordingInputInjector();
        _policyExecutor = policyExecutor ?? new InMemoryPolicyExecutor();
        _localStore = new SignedLocalPolicyStore(_options.DataDirectory);
        _updateManager = new AutoUpdateManager(Path.Combine(_options.DataDirectory, "InstallRoot"), _options.AgentVersion, updateHealthCheck);

        // Load persisted credentials & policy state IMMEDIATELY on boot (lock & tamper protection persist across disconnect/reboot!)
        var creds = _localStore.LoadCredentials();
        if (creds is not null)
        {
            _deviceSecret = creds.DeviceSecret;
            _recoveryKey = creds.RecoveryKey;
            if (string.IsNullOrWhiteSpace(_options.PinnedServerCertThumbprint))
            {
                _options.PinnedServerCertThumbprint = creds.PinnedServerThumbprint;
            }
        }

        _activePolicy = _localStore.Load();
        if (_activePolicy.LockState.IsInputLocked || _activePolicy.LockState.IsScreenBlanked)
        {
            _policyExecutor.ApplyLockState(_activePolicy.LockState);
        }
        if (_activePolicy.TamperProtection.Enabled)
        {
            _policyExecutor.ApplyTamperProtectionPolicy(_activePolicy.TamperProtection);
        }
    }

    public Task StartAsync(CancellationToken ct = default)
    {
        if (_cts is not null && !_cts.IsCancellationRequested) return Task.CompletedTask;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _connectionLoopTask = Task.Run(() => RunAutoReconnectLoopAsync(_cts.Token));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Verifies the administrator exit password locally (works offline) against the PBKDF2-SHA512 hash pushed by Teacher Server.
    /// Returns true if tamper protection is disabled or if the password matches.
    /// </summary>
    public bool TryVerifyAdminExitPassword(string suppliedPassword)
    {
        var tp = _activePolicy.TamperProtection;
        if (!tp.Enabled)
        {
            return true;
        }
        if (string.IsNullOrWhiteSpace(tp.AdminExitPasswordHash) || string.IsNullOrEmpty(suppliedPassword))
        {
            return false;
        }
        return PasswordHasher.VerifyPassword(suppliedPassword, tp.AdminExitPasswordHash);
    }

    /// <summary>
    /// Offline Emergency Recovery: unlocks locally ONLY when an authorized admin provides a valid HMAC recovery code.
    /// </summary>
    public bool TryOfflineEmergencyUnlock(string challengeNonce, string suppliedRecoveryCode)
    {
        if (string.IsNullOrWhiteSpace(_recoveryKey))
        {
            return false;
        }

        if (!EmergencyRecoveryService.VerifyRecoveryCode(_options.DeviceId, _recoveryKey, challengeNonce, suppliedRecoveryCode))
        {
            return false;
        }

        var unlocked = _activePolicy.LockState with
        {
            IsInputLocked = false,
            IsScreenBlanked = false,
            LockMessage = string.Empty,
            LockedAtUtc = null
        };
        _activePolicy = _activePolicy with { LockState = unlocked, UpdatedAtUtc = DateTime.UtcNow };
        _localStore.Save(_activePolicy);
        _policyExecutor.ApplyLockState(unlocked);
        LockStateChanged?.Invoke(unlocked);
        return true;
    }

    public bool SendStudentChat(string studentName, string content)
    {
        var msg = new ChatMessage(Guid.NewGuid().ToString("N"), _options.LabId, _options.DeviceId, studentName, null, content, false, DateTime.UtcNow);
        return TryEnqueue(ProtocolFrame.FromJson(MessageType.ChatMessagePacket, msg, NextCorrelationId()));
    }

    public bool SendHelpRequest(string studentName, string message)
    {
        var req = new HelpRequest(Guid.NewGuid().ToString("N"), _options.DeviceId, _options.MachineName, studentName, message, false, DateTime.UtcNow, null);
        return TryEnqueue(ProtocolFrame.FromJson(MessageType.HelpRequestPacket, req, NextCorrelationId()));
    }

    public bool SubmitAttendance(string sessionId, string studentName, string studentCode)
    {
        var resp = new AttendanceResponseDto(sessionId, _options.DeviceId, _options.MachineName, studentName, studentCode);
        return TryEnqueue(ProtocolFrame.FromJson(MessageType.AttendanceResponse, resp, NextCorrelationId()));
    }

    public bool SubmitQuiz(string quizId, string studentName, Dictionary<string, int> answers)
    {
        var sub = new QuizSubmission(Guid.NewGuid().ToString("N"), quizId, _options.DeviceId, _options.MachineName, studentName, answers, 0, 0, DateTime.UtcNow);
        return TryEnqueue(ProtocolFrame.FromJson(MessageType.QuizSubmitPacket, sub, NextCorrelationId()));
    }

    public async Task<bool> SubmitHomeworkFileAsync(string localFilePath, string studentName, CancellationToken ct = default)
    {
        if (!IsConnected || !File.Exists(localFilePath)) return false;
        byte[] data = await File.ReadAllBytesAsync(localFilePath, ct).ConfigureAwait(false);
        string sha256 = PackageIntegrity.ComputeBytesSha256(data);
        string transferId = Guid.NewGuid().ToString("N");
        string fileName = Path.GetFileName(localFilePath);

        var offer = new FileTransferOfferDto(transferId, "StudentSubmit", fileName, string.Empty, true, data.LongLength, sha256, studentName);
        TryEnqueue(ProtocolFrame.FromJson(MessageType.FileTransferOffer, offer, NextCorrelationId()));

        const int chunkSize = 128 * 1024;
        int idx = 0;
        for (int offset = 0; offset < data.Length; offset += chunkSize)
        {
            int len = Math.Min(chunkSize, data.Length - offset);
            bool isLast = offset + len >= data.Length;
            TryEnqueue(ProtocolFrame.FromJson(MessageType.FileTransferChunk,
                new FileTransferChunkDto(transferId, idx++, Convert.ToBase64String(data, offset, len), isLast),
                NextCorrelationId()));
        }
        return true;
    }

    private async Task RunAutoReconnectLoopAsync(CancellationToken ct)
    {
        int delayMs = _options.InitialReconnectDelayMs;
        bool hadConnectedOnce = false;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await RunSingleConnectionSessionAsync(ct, () =>
                {
                    if (hadConnectedOnce) ReconnectCount++;
                    hadConnectedOnce = true;
                    delayMs = _options.InitialReconnectDelayMs;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                // Transient disconnect / server restart / wrong cert — NEVER unlock on disconnect!
            }

            if (IsConnected)
            {
                IsConnected = false;
                ConnectionStateChanged?.Invoke(false);
            }

            int jitter = Random.Shared.Next(50, 250);
            try
            {
                await Task.Delay(delayMs + jitter, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }

            delayMs = Math.Min(_options.MaxReconnectDelayMs, delayMs * 2);
        }
    }

    public AgentOptions Options => _options;
    public string LastConnectionDetail { get; private set; } = "Đang khởi tạo kết nối...";
    public event Action<string>? ConnectionDetailChanged;

    private void ReportDetail(string detail)
    {
        LastConnectionDetail = detail;
        ConnectionDetailChanged?.Invoke(detail);
    }

    private static List<(IPAddress LocalIp, IPEndPoint Target)> GetPerNicBroadcastProbes(int port)
    {
        var probes = new List<(IPAddress, IPEndPoint)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Loopback) continue;
                foreach (var uni in nic.GetIPProperties().UnicastAddresses)
                {
                    if (uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] ipBytes = uni.Address.GetAddressBytes();
                    byte[] maskBytes = uni.IPv4Mask.GetAddressBytes();
                    if (ipBytes.Length == 4 && maskBytes.Length == 4)
                    {
                        byte[] bcast = new byte[4];
                        for (int i = 0; i < 4; i++) bcast[i] = (byte)(ipBytes[i] | ~maskBytes[i]);
                        var bcastAddr = new IPAddress(bcast);
                        if (seen.Add($"{uni.Address}->{bcastAddr}"))
                            probes.Add((uni.Address, new IPEndPoint(bcastAddr, port)));
                        if (seen.Add($"{uni.Address}->255.255.255.255"))
                            probes.Add((uni.Address, new IPEndPoint(IPAddress.Broadcast, port)));
                    }
                }
            }
        }
        catch { }

        probes.Add((IPAddress.Loopback, new IPEndPoint(IPAddress.Loopback, port)));
        return probes;
    }

    private async Task<(string Host, int Port)> ResolveServerEndpointAsync(CancellationToken ct)
    {
        string room = string.IsNullOrWhiteSpace(_options.RoomName) ? "PHONG-MAY-01" : _options.RoomName.Trim();
        bool autoDiscover = string.IsNullOrWhiteSpace(_options.ServerHost)
            || _options.ServerHost.Equals("AUTO", StringComparison.OrdinalIgnoreCase);

        if (!autoDiscover)
        {
            ReportDetail($"Đang kết nối tới {_options.ServerHost}:{_options.ServerPort} (Phòng {room})...");
            return (_options.ServerHost, _options.ServerPort);
        }

        ReportDetail($"Đang tìm phòng '{room}' trong mạng LAN...");
        byte[] probe = Encoding.UTF8.GetBytes($"TTL_DISCOVER|{room}");
        var nicProbes = GetPerNicBroadcastProbes(_options.DiscoveryUdpPort);

        var clients = new List<UdpClient>();
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2.5));

            var receiveTasks = new List<Task<UdpReceiveResult>>();
            foreach (var group in nicProbes.GroupBy(p => p.LocalIp))
            {
                try
                {
                    var udp = new UdpClient(new IPEndPoint(group.Key, 0));
                    udp.EnableBroadcast = true;
                    clients.Add(udp);
                    foreach (var item in group)
                    {
                        try { await udp.SendAsync(probe, item.Target, timeoutCts.Token).ConfigureAwait(false); } catch { }
                    }
                    receiveTasks.Add(udp.ReceiveAsync(timeoutCts.Token).AsTask());
                }
                catch { }
            }

            while (receiveTasks.Count > 0 && !timeoutCts.IsCancellationRequested)
            {
                var completed = await Task.WhenAny(receiveTasks).ConfigureAwait(false);
                receiveTasks.Remove(completed);
                UdpReceiveResult received;
                try { received = await completed.ConfigureAwait(false); }
                catch { continue; }

                var beacon = JsonSerializer.Deserialize<DiscoveryBeaconDto>(received.Buffer, ProtocolFrame.JsonOptions);
                if (beacon is null || beacon.TcpPort <= 0)
                    continue;

                if (string.Equals(beacon.ServerName, room, StringComparison.OrdinalIgnoreCase))
                {
                    string host = received.RemoteEndPoint.Address.IsIPv4MappedToIPv6
                        ? received.RemoteEndPoint.Address.MapToIPv4().ToString()
                        : received.RemoteEndPoint.Address.ToString();
                    if (string.IsNullOrWhiteSpace(host) || host == "0.0.0.0")
                        host = beacon.ServerIp;
                    ReportDetail($"Đã thấy phòng '{room}' tại {host}:{beacon.TcpPort}, đang bắt tay TLS...");
                    return (host, beacon.TcpPort);
                }
            }
        }
        finally
        {
            foreach (var c in clients) { try { c.Dispose(); } catch { } }
        }

        string msg = $"Chưa thấy máy Giáo viên phòng '{room}' trên LAN (UDP {_options.DiscoveryUdpPort}).";
        ReportDetail(msg);
        throw new TimeoutException(msg);
    }

    private async Task RunSingleConnectionSessionAsync(CancellationToken ct, Action onAuthenticated)
    {
        var (targetHost, targetPort) = await ResolveServerEndpointAsync(ct).ConfigureAwait(false);

        using var tcp = new TcpClient { NoDelay = true, SendBufferSize = 262144, ReceiveBufferSize = 262144 };
        await tcp.ConnectAsync(targetHost, targetPort, ct).ConfigureAwait(false);

        using var ssl = new SslStream(tcp.GetStream(), false, ValidateServerCertificate);
        await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = targetHost,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }, ct).ConfigureAwait(false);

        var telemetry = _systemInfo.CollectTelemetry(_options.DeviceId, _updateManager.CurrentVersion);
        var hello = new HelloRequestDto(
            _options.DeviceId,
            _options.LabId,
            _options.MachineName,
            telemetry.IpAddress,
            _options.MacAddress,
            _updateManager.CurrentVersion,
            _options.EnrollmentToken,
            _deviceSecret,
            telemetry);

        await ProtocolFrame.WriteAsync(ssl, ProtocolFrame.FromJson(MessageType.HelloRequest, hello, NextCorrelationId()), ct).ConfigureAwait(false);
        var respFrame = await ProtocolFrame.ReadAsync(ssl, ct).ConfigureAwait(false);
        if (respFrame is null || respFrame.Type != MessageType.HelloResponse)
        {
            throw new IOException("Phản hồi bắt tay không hợp lệ từ máy chủ.");
        }

        var resp = respFrame.DeserializeJson<HelloResponseDto>();
        if (!resp.Accepted)
        {
            throw new UnauthorizedAccessException($"Máy chủ từ chối kết nối: {resp.Message}");
        }

        // Persist device credentials & server cert thumbprint
        if (!string.IsNullOrWhiteSpace(resp.AssignedDeviceSecret)) _deviceSecret = resp.AssignedDeviceSecret;
        if (!string.IsNullOrWhiteSpace(resp.RecoveryKey)) _recoveryKey = resp.RecoveryKey;
        if (string.IsNullOrWhiteSpace(_options.PinnedServerCertThumbprint))
        {
            _options.PinnedServerCertThumbprint = resp.ServerCertThumbprint;
        }
        _localStore.SaveCredentials(new SignedLocalPolicyStore.AgentCredentials(
            _options.DeviceId, _deviceSecret, _recoveryKey, _options.PinnedServerCertThumbprint));

        // Sync policy snapshot from server if newer (or preserve existing lock if local epoch is newer)
        if (resp.ActivePolicySnapshot is not null && resp.ActivePolicySnapshot.PolicyEpoch >= _activePolicy.PolicyEpoch)
        {
            ApplyFullSnapshot(resp.ActivePolicySnapshot);
        }

        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _outboundChannel = Channel.CreateBounded<ProtocolFrame>(new BoundedChannelOptions(128)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

        IsConnected = true;
        onAuthenticated();
        ConnectionStateChanged?.Invoke(true);

        var writerTask = Task.Run(() => RunWriterLoopAsync(ssl, _outboundChannel.Reader, sessionCts.Token), sessionCts.Token);
        var telemetryTask = Task.Run(() => RunTelemetryLoopAsync(sessionCts.Token), sessionCts.Token);
        var screenTask = Task.Run(() => RunScreenStreamLoopAsync(sessionCts.Token), sessionCts.Token);

        try
        {
            while (!sessionCts.IsCancellationRequested)
            {
                var frame = await ProtocolFrame.ReadAsync(ssl, sessionCts.Token).ConfigureAwait(false);
                if (frame is null) break;
                await HandleServerFrameAsync(frame, sessionCts.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            sessionCts.Cancel();
            _outboundChannel.Writer.TryComplete();
            try { await Task.WhenAll(writerTask, telemetryTask, screenTask).ConfigureAwait(false); } catch { }
        }
    }

    private bool ValidateServerCertificate(object sender, X509Certificate? cert, X509Chain? chain, SslPolicyErrors errors)
    {
        if (cert is null) return false;
        _lastServerCert = new X509Certificate2(cert);

        // If pinned thumbprint is set, strictly verify it (blocks rogue/spoofed LAN servers!)
        if (!string.IsNullOrWhiteSpace(_options.PinnedServerCertThumbprint))
        {
            return LabCertificateAuthority.ValidatePinnedThumbprint(cert, _options.PinnedServerCertThumbprint);
        }

        // First-time enrollment accepts server certificate and pins it immediately after HelloResponse
        return true;
    }

    private async Task RunWriterLoopAsync(Stream stream, ChannelReader<ProtocolFrame> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var frame in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await ProtocolFrame.WriteAsync(stream, frame, ct).ConfigureAwait(false);
            }
        }
        catch { }
    }

    private async Task RunTelemetryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_options.TelemetryIntervalMs, ct).ConfigureAwait(false);
                var telemetry = _systemInfo.CollectTelemetry(_options.DeviceId, _updateManager.CurrentVersion);
                TryEnqueue(ProtocolFrame.FromJson(MessageType.TelemetryReport, telemetry, NextCorrelationId()));
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task RunScreenStreamLoopAsync(CancellationToken ct)
    {
        long lastSentSeq = -1;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var cfg = _streamConfig;
                if (!_options.EnableScreenStreaming || !cfg.Enabled)
                {
                    await Task.Delay(500, ct).ConfigureAwait(false);
                    continue;
                }

                int intervalMs = Math.Clamp((int)(1000.0 / Math.Max(0.2, cfg.TargetFps)), 25, 5000);
                await Task.Delay(intervalMs, ct).ConfigureAwait(false);

                var captured = _screenCapturer.CaptureDisplay(cfg.DisplayIndex, cfg.MaxWidth, cfg.MaxHeight, cfg.JpegQuality);
                if (captured.ImageBytes.Length == 0 || captured.SequenceNumber == lastSentSeq)
                {
                    continue;
                }
                lastSentSeq = captured.SequenceNumber;

                var dto = new ScreenFramePacketDto(
                    _options.DeviceId,
                    captured.DisplayIndex,
                    captured.SourceWidth,
                    captured.SourceHeight,
                    captured.EncodedWidth,
                    captured.EncodedHeight,
                    captured.Format,
                    captured.SequenceNumber,
                    Convert.ToBase64String(captured.ImageBytes),
                    captured.CapturedAtUtc);
                TryEnqueue(ProtocolFrame.FromJson(MessageType.ScreenFrameData, dto, NextCorrelationId()));
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    private async Task HandleServerFrameAsync(ProtocolFrame frame, CancellationToken ct)
    {
        switch (frame.Type)
        {
            case MessageType.HeartbeatPing:
            {
                var ping = frame.DeserializeJson<HeartbeatDto>();
                TryEnqueue(ProtocolFrame.FromJson(MessageType.HeartbeatPong, ping, frame.CorrelationId));
                break;
            }
            case MessageType.ScreenStreamConfig:
            {
                _streamConfig = frame.DeserializeJson<ScreenStreamConfigDto>();
                StreamConfigChanged?.Invoke(_streamConfig);
                SendAck(frame.CorrelationId, true, "Đã cập nhật cấu hình luồng màn hình.");
                break;
            }
            case MessageType.RequestScreenshot:
            {
                var captured = _screenCapturer.CaptureDisplay(0, 1920, 1080, 85);
                var dto = new ScreenFramePacketDto(
                    _options.DeviceId, captured.DisplayIndex, captured.SourceWidth, captured.SourceHeight,
                    captured.EncodedWidth, captured.EncodedHeight, captured.Format, captured.SequenceNumber,
                    Convert.ToBase64String(captured.ImageBytes), captured.CapturedAtUtc);
                TryEnqueue(ProtocolFrame.FromJson(MessageType.ScreenshotData, dto, frame.CorrelationId));
                SendAck(frame.CorrelationId, true, "Đã chụp ảnh màn hình.");
                break;
            }
            case MessageType.StartSessionRecording:
            case MessageType.StopSessionRecording:
            {
                SendAck(frame.CorrelationId, true, frame.Type == MessageType.StartSessionRecording ? "Đã bắt đầu ghi phiên." : "Đã dừng ghi phiên.");
                break;
            }
            case MessageType.ApplyLockState:
            {
                var lockState = frame.DeserializeJson<PersistentLockState>();
                _activePolicy = _activePolicy with { PolicyEpoch = Math.Max(_activePolicy.PolicyEpoch, lockState.PolicyEpoch), LockState = lockState, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyLockState(lockState);
                LockStateChanged?.Invoke(lockState);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.RemoteInputEvent:
            {
                var evt = frame.DeserializeJson<RemoteInputEventDto>();
                ApplyInputEvent(evt);
                SendAck(frame.CorrelationId, true, "Đã thực thi thao tác điều khiển từ xa.");
                break;
            }
            case MessageType.PowerAction:
            {
                var act = frame.DeserializeJson<PowerActionDto>();
                var outcome = _policyExecutor.ExecutePowerAction(act.Action, act.TargetUsername, act.NewPassword);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.OpenTarget:
            {
                var open = frame.DeserializeJson<OpenTargetDto>();
                var outcome = _policyExecutor.LaunchApplication(open.Target, open.Arguments);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.CloseProcess:
            {
                var close = frame.DeserializeJson<CloseProcessDto>();
                var outcome = _policyExecutor.CloseApplication(close.ProcessName);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.SetAudioVolume:
            {
                var vol = frame.DeserializeJson<SetAudioVolumeDto>();
                var outcome = _policyExecutor.SetAudioVolume(vol.VolumePercent, vol.Mute);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.SendNotification:
            {
                var note = frame.DeserializeJson<NotificationDto>();
                NotificationReceived?.Invoke(note);
                SendAck(frame.CorrelationId, true, "Đã hiển thị thông báo.");
                break;
            }
            // --- Multi-Control ---
            case MessageType.MultiControlPreFlightRequest:
            {
                var req = frame.DeserializeJson<MultiControlPreFlightRequestDto>();
                var displays = _screenCapturer.GetDisplays();
                var primary = displays.FirstOrDefault() ?? new DisplayInfo(0, 1920, 1080, true);
                bool appRunning = string.IsNullOrWhiteSpace(req.RequiredApplicationProcessName) ||
                    _systemInfo.GetRunningProcesses().Any(p => p.ProcessName.Equals(req.RequiredApplicationProcessName, StringComparison.OrdinalIgnoreCase));
                var resp = new MultiControlPreFlightResponseDto(
                    req.SessionId, _options.DeviceId, _options.MachineName,
                    Ready: true, primary.Width, primary.Height, appRunning,
                    appRunning ? "Sẵn sàng đồng bộ thao tác." : $"Cảnh báo: chưa mở ứng dụng '{req.RequiredApplicationProcessName}'.");
                TryEnqueue(ProtocolFrame.FromJson(MessageType.MultiControlPreFlightResponse, resp, frame.CorrelationId));
                SendAck(frame.CorrelationId, true, resp.Message);
                break;
            }
            case MessageType.MultiControlStateChange:
            {
                var st = frame.DeserializeJson<MultiControlStateChangeDto>();
                _activeMultiControlSessionId = st.State is MultiControlSessionState.Idle or MultiControlSessionState.EmergencyStopped ? null : st.SessionId;
                _multiControlState = st.State;
                SendAck(frame.CorrelationId, true, $"Multi-Control -> {st.State}");
                break;
            }
            case MessageType.MultiControlEmergencyStop:
            {
                _activeMultiControlSessionId = null;
                _multiControlState = MultiControlSessionState.EmergencyStopped;
                break;
            }
            case MessageType.MultiControlInputBatch:
            {
                var batch = frame.DeserializeJson<MultiControlInputBatchDto>();
                if (_multiControlState != MultiControlSessionState.Running || batch.SessionId != _activeMultiControlSessionId)
                {
                    break;
                }

                bool skippedSensitive = false;
                foreach (var evt in batch.Events)
                {
                    if ((evt.EventType is "KeyDown" or "KeyUp") && _inputInjector.IsFocusedControlSensitivePasswordField())
                    {
                        skippedSensitive = true;
                        continue;
                    }
                    ApplyInputEvent(evt);
                }

                var report = new MultiControlActionReportDto(
                    batch.SessionId, _options.DeviceId, _options.MachineName, batch.SequenceNumber,
                    Succeeded: true, SkippedSensitiveField: skippedSensitive,
                    skippedSensitive ? "Đã bỏ qua phím do ô nhập mật khẩu/xác thực." : "Đã đồng bộ thao tác thành công.");
                TryEnqueue(ProtocolFrame.FromJson(MessageType.MultiControlActionReport, report, frame.CorrelationId));
                break;
            }
            // --- Broadcast & Whiteboard ---
            case MessageType.BroadcastStart:
            {
                var b = frame.DeserializeJson<BroadcastStartDto>();
                BroadcastStarted?.Invoke(b);
                SendAck(frame.CorrelationId, true, "Đã sẵn sàng nhận trình chiếu.");
                break;
            }
            case MessageType.BroadcastFrame:
            {
                BroadcastFrameReceived?.Invoke(frame.DeserializeJson<BroadcastFrameDto>());
                break;
            }
            case MessageType.WhiteboardStroke:
            {
                WhiteboardStrokeReceived?.Invoke(frame.DeserializeJson<WhiteboardStrokeDto>());
                break;
            }
            case MessageType.BroadcastStop:
            {
                BroadcastStopped?.Invoke(string.Empty);
                SendAck(frame.CorrelationId, true, "Đã dừng trình chiếu.");
                break;
            }
            // --- Policies ---
            case MessageType.SyncFullPolicySnapshot:
            {
                var snap = frame.DeserializeJson<PolicySnapshot>();
                ApplyFullSnapshot(snap);
                SendAck(frame.CorrelationId, true, "Đã đồng bộ toàn bộ chính sách phòng máy.");
                break;
            }
            case MessageType.ApplyInternetPolicy:
            {
                var pol = frame.DeserializeJson<InternetPolicy>();
                _activePolicy = _activePolicy with { Internet = pol, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyInternetPolicy(pol, _options.ServerHost);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyApplicationPolicy:
            {
                var pol = frame.DeserializeJson<ApplicationPolicy>();
                _activePolicy = _activePolicy with { Applications = pol, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyApplicationPolicy(pol);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyInstallRestrictionPolicy:
            {
                var pol = frame.DeserializeJson<InstallRestrictionPolicy>();
                var outcome = _policyExecutor.ApplyInstallRestrictionPolicy(pol);
                if (outcome.Succeeded)
                {
                    _activePolicy = _activePolicy with { InstallRestriction = pol, UpdatedAtUtc = DateTime.UtcNow };
                    _localStore.Save(_activePolicy);
                }
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message, outcome.WasAuditOnly, outcome.RolledBack);
                break;
            }
            case MessageType.RollbackInstallRestrictionPolicy:
            {
                var outcome = _policyExecutor.RollbackInstallRestrictionPolicy();
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message, rolledBack: outcome.RolledBack);
                break;
            }
            case MessageType.ApplyDriveFreezePolicy:
            {
                var pol = frame.DeserializeJson<DriveFreezePolicy>();
                var dfState = _systemInfo.DetectDeepFreezeState();
                var outcome = _policyExecutor.ApplyDriveFreezePolicy(pol, dfState);
                if (outcome.Succeeded)
                {
                    _activePolicy = _activePolicy with { DriveFreeze = pol, UpdatedAtUtc = DateTime.UtcNow };
                    _localStore.Save(_activePolicy);
                    DriveFreezeChanged?.Invoke(pol);
                }
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyTamperProtectionPolicy:
            {
                var pol = frame.DeserializeJson<TamperProtectionPolicy>();
                var outcome = _policyExecutor.ApplyTamperProtectionPolicy(pol);
                if (outcome.Succeeded)
                {
                    _activePolicy = _activePolicy with { TamperProtection = pol, UpdatedAtUtc = DateTime.UtcNow };
                    _localStore.Save(_activePolicy);
                    TamperProtectionChanged?.Invoke(pol);
                }
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ClearDriveD:
            {
                var outcome = _policyExecutor.ClearDriveD();
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyWallpaperPolicy:
            {
                var dto = frame.DeserializeJson<WallpaperApplyDto>();
                string? localImg = null;
                if (!dto.Policy.RestorePrevious && !string.IsNullOrEmpty(dto.ImageBase64))
                {
                    string wpDir = Path.Combine(_options.DataDirectory, "Wallpapers");
                    Directory.CreateDirectory(wpDir);
                    localImg = Path.Combine(wpDir, dto.Policy.FileName ?? "wallpaper.jpg");
                    byte[] imgBytes = Convert.FromBase64String(dto.ImageBase64);
                    if (!string.IsNullOrEmpty(dto.Policy.Sha256) &&
                        !string.Equals(PackageIntegrity.ComputeBytesSha256(imgBytes), dto.Policy.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        SendAck(frame.CorrelationId, false, "Ảnh hình nền bị hỏng (sai SHA-256).");
                        break;
                    }
                    await File.WriteAllBytesAsync(localImg, imgBytes, ct).ConfigureAwait(false);
                }
                _activePolicy = _activePolicy with { Wallpaper = dto.Policy, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyWallpaperPolicy(dto.Policy, localImg);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyBrowserPolicy:
            {
                var pol = frame.DeserializeJson<BrowserPolicy>();
                _activePolicy = _activePolicy with { Browser = pol, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyBrowserPolicy(pol);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.ApplyDeviceControlPolicy:
            {
                var pol = frame.DeserializeJson<DeviceControlPolicy>();
                _activePolicy = _activePolicy with { Devices = pol, UpdatedAtUtc = DateTime.UtcNow };
                _localStore.Save(_activePolicy);
                var outcome = _policyExecutor.ApplyDeviceControlPolicy(pol);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            case MessageType.QueryProcessesRequest:
            {
                var procs = _systemInfo.GetRunningProcesses().ToList();
                TryEnqueue(ProtocolFrame.FromJson(MessageType.QueryProcessesResponse, procs, frame.CorrelationId));
                SendAck(frame.CorrelationId, true, $"Tìm thấy {procs.Count} tiến trình.");
                break;
            }
            case MessageType.QueryInstalledSoftwareRequest:
            {
                var sw = _systemInfo.GetInstalledSoftware().ToList();
                TryEnqueue(ProtocolFrame.FromJson(MessageType.QueryInstalledSoftwareResponse, sw, frame.CorrelationId));
                SendAck(frame.CorrelationId, true, $"Tìm thấy {sw.Count} phần mềm.");
                break;
            }
            // --- File Distribution & Collection ---
            case MessageType.FileTransferOffer:
            {
                var offer = frame.DeserializeJson<FileTransferOfferDto>();
                try
                {
                    string baseDir = string.IsNullOrWhiteSpace(offer.DestinationDirectory)
                        ? Path.Combine(_options.DataDirectory, "ReceivedFiles")
                        : offer.DestinationDirectory;
                    if (offer.CreateDirectoryIfMissing) Directory.CreateDirectory(baseDir);

                    string safeRel = offer.RelativePath.Replace("..", "_").TrimStart('/', '\\');
                    string finalPath = Path.Combine(baseDir, safeRel);
                    Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                    string tempPath = finalPath + ".part";
                    var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    _stagedFiles[offer.TransferId] = new StagedIncomingTransfer
                    {
                        Offer = offer, TempPath = tempPath, FinalPath = finalPath, Stream = fs
                    };
                    SendAck(frame.CorrelationId, true, "Sẵn sàng nhận tệp.");
                }
                catch (Exception ex)
                {
                    SendAck(frame.CorrelationId, false, $"Không thể tạo tệp đích: {ex.Message}");
                }
                break;
            }
            case MessageType.FileTransferChunk:
            {
                var chunk = frame.DeserializeJson<FileTransferChunkDto>();
                if (_stagedFiles.TryGetValue(chunk.TransferId, out var st))
                {
                    if (!string.IsNullOrEmpty(chunk.DataBase64))
                    {
                        byte[] bytes = Convert.FromBase64String(chunk.DataBase64);
                        await st.Stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                    }
                    if (chunk.IsLastChunk)
                    {
                        await st.Stream.FlushAsync(ct).ConfigureAwait(false);
                        await st.Stream.DisposeAsync().ConfigureAwait(false);
                    }
                }
                break;
            }
            case MessageType.FileTransferComplete:
            {
                var done = frame.DeserializeJson<FileTransferCompleteDto>();
                if (_stagedFiles.TryRemove(done.TransferId, out var st))
                {
                    string actualSha = PackageIntegrity.ComputeFileSha256(st.TempPath);
                    bool ok = string.Equals(actualSha, st.Offer.Sha256, StringComparison.OrdinalIgnoreCase);
                    if (ok)
                    {
                        File.Move(st.TempPath, st.FinalPath, overwrite: true);
                        SendAck(frame.CorrelationId, true, $"Đã nhận tệp '{st.Offer.RelativePath}' (SHA-256 hợp lệ).");
                    }
                    else
                    {
                        try { File.Delete(st.TempPath); } catch { }
                        SendAck(frame.CorrelationId, false, "Lỗi toàn vẹn SHA-256 khi nhận tệp.");
                    }
                }
                else
                {
                    SendAck(frame.CorrelationId, false, "Không tìm thấy phiên truyền tệp.");
                }
                break;
            }
            case MessageType.CollectFilesRequest:
            {
                var req = frame.DeserializeJson<CollectFilesRequestDto>();
                if (!Directory.Exists(req.SourceDirectoryOnStudent))
                {
                    SendAck(frame.CorrelationId, false, $"Không tồn tại thư mục '{req.SourceDirectoryOnStudent}'.");
                    break;
                }
                var foundFiles = Directory.GetFiles(req.SourceDirectoryOnStudent, req.SearchPattern, SearchOption.TopDirectoryOnly);
                foreach (string f in foundFiles)
                {
                    await SubmitHomeworkFileAsync(f, Environment.UserName, ct).ConfigureAwait(false);
                }
                SendAck(frame.CorrelationId, true, $"Đã gửi {foundFiles.Length} tệp bài tập về máy giáo viên.");
                break;
            }
            // --- Approved Software Deployment ---
            case MessageType.SoftwareDeployStart:
            {
                var start = frame.DeserializeJson<SoftwareDeployStartDto>();
                // Verify RSA-PSS server signature before accepting package
                if (_lastServerCert is not null)
                {
                    byte[] signedData = System.Text.Encoding.UTF8.GetBytes($"{start.Package.PackageId}|{start.Package.Version}|{start.Package.Sha256}");
                    if (!LabCertificateAuthority.VerifyDataWithCertificate(_lastServerCert, signedData, start.Package.SignatureBase64))
                    {
                        SendAck(frame.CorrelationId, false, "Từ chối cài đặt: chữ ký phê duyệt của máy chủ không hợp lệ.");
                        break;
                    }
                }
                string swDir = Path.Combine(_options.DataDirectory, "SoftwareCache");
                Directory.CreateDirectory(swDir);
                string filePath = Path.Combine(swDir, $"{start.JobId}_{start.Package.InstallerFileName}");
                var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
                _stagedSoftware[start.JobId] = new StagedSoftwareDeploy { Start = start, FilePath = filePath, Stream = fs };
                SendAck(frame.CorrelationId, true, "Đã xác thực gói phê duyệt, sẵn sàng tải.");
                break;
            }
            case MessageType.SoftwareDeployChunk:
            {
                var chunk = frame.DeserializeJson<SoftwareDeployChunkDto>();
                if (_stagedSoftware.TryGetValue(chunk.JobId, out var st))
                {
                    if (!string.IsNullOrEmpty(chunk.DataBase64))
                    {
                        byte[] bytes = Convert.FromBase64String(chunk.DataBase64);
                        await st.Stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                    }
                    if (chunk.IsLastChunk)
                    {
                        await st.Stream.DisposeAsync().ConfigureAwait(false);
                    }
                }
                break;
            }
            case MessageType.SoftwareDeployExecute:
            {
                var doc = System.Text.Json.JsonDocument.Parse(frame.Payload);
                string jobId = doc.RootElement.GetProperty("jobId").GetString() ?? string.Empty;
                if (!_stagedSoftware.TryRemove(jobId, out var st))
                {
                    SendAck(frame.CorrelationId, false, "Không tìm thấy gói phần mềm đã tải.");
                    break;
                }
                if (!PackageIntegrity.VerifyFileSha256(st.FilePath, st.Start.Package.Sha256))
                {
                    try { File.Delete(st.FilePath); } catch { }
                    SendAck(frame.CorrelationId, false, "Từ chối cài đặt: sai mã kiểm tra SHA-256.");
                    break;
                }
                var outcome = _policyExecutor.InstallApprovedPackage(st.Start.Package, st.FilePath, st.Start.Operation);
                SendAck(frame.CorrelationId, outcome.Succeeded, outcome.Message);
                break;
            }
            // --- Auto-Update ---
            case MessageType.AutoUpdateOffer:
            {
                var offer = frame.DeserializeJson<AutoUpdateOfferDto>();
                string updDir = Path.Combine(_options.DataDirectory, "UpdateDownloads");
                Directory.CreateDirectory(updDir);
                string filePath = Path.Combine(updDir, offer.Manifest.PackageFileName);
                var fs = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
                _stagedUpdates[offer.Manifest.Version] = new StagedUpdate { Offer = offer, FilePath = filePath, Stream = fs };
                SendAck(frame.CorrelationId, true, "Sẵn sàng nhận gói cập nhật.");
                break;
            }
            case MessageType.AutoUpdateChunk:
            {
                var chunk = frame.DeserializeJson<AutoUpdateChunkDto>();
                if (_stagedUpdates.TryGetValue(chunk.Version, out var st))
                {
                    if (!string.IsNullOrEmpty(chunk.DataBase64))
                    {
                        byte[] bytes = Convert.FromBase64String(chunk.DataBase64);
                        await st.Stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                    }
                    if (chunk.IsLastChunk)
                    {
                        await st.Stream.DisposeAsync().ConfigureAwait(false);
                    }
                }
                break;
            }
            case MessageType.AutoUpdateApply:
            {
                var doc = System.Text.Json.JsonDocument.Parse(frame.Payload);
                string ver = doc.RootElement.GetProperty("version").GetString() ?? string.Empty;
                if (!_stagedUpdates.TryRemove(ver, out var st))
                {
                    SendAck(frame.CorrelationId, false, "Không tìm thấy gói cập nhật đã tải.");
                    break;
                }
                var (ok, rolledBack, msg) = _updateManager.VerifyAndApply(st.Offer.Manifest, st.FilePath, _lastServerCert);
                TryEnqueue(ProtocolFrame.FromJson(MessageType.AutoUpdateResult,
                    new AutoUpdateResultDto(_options.DeviceId, ver, ok, rolledBack, msg), frame.CorrelationId));
                SendAck(frame.CorrelationId, ok, msg, rolledBack: rolledBack);
                break;
            }
            // --- Teaching ---
            case MessageType.AttendanceRequest:
            {
                AttendanceRequested?.Invoke(frame.DeserializeJson<AttendanceRequestDto>());
                SendAck(frame.CorrelationId, true, "Đã hiển thị yêu cầu điểm danh.");
                break;
            }
            case MessageType.ChatMessagePacket:
            {
                ChatMessageReceived?.Invoke(frame.DeserializeJson<ChatMessage>());
                SendAck(frame.CorrelationId, true, "Đã nhận tin nhắn.");
                break;
            }
            case MessageType.PollDispatch:
            {
                PollReceived?.Invoke(frame.DeserializeJson<PollDefinition>());
                SendAck(frame.CorrelationId, true, "Đã nhận bình chọn.");
                break;
            }
            case MessageType.QuizDispatch:
            {
                QuizReceived?.Invoke(frame.DeserializeJson<QuizDefinition>());
                SendAck(frame.CorrelationId, true, "Đã nhận bài kiểm tra.");
                break;
            }
            case MessageType.RewardNotification:
            {
                var r = frame.DeserializeJson<StudentReward>();
                NotificationReceived?.Invoke(new NotificationDto("Khen thưởng", $"Chúc mừng {r.StudentName}: +{r.Points} điểm ({r.Reason})!", "Success"));
                SendAck(frame.CorrelationId, true, "Đã nhận khen thưởng.");
                break;
            }
        }
    }

    private void ApplyFullSnapshot(PolicySnapshot snap)
    {
        _activePolicy = snap;
        _localStore.Save(snap);
        _policyExecutor.ApplyLockState(snap.LockState);
        _policyExecutor.ApplyInternetPolicy(snap.Internet, _options.ServerHost);
        _policyExecutor.ApplyApplicationPolicy(snap.Applications);
        _policyExecutor.ApplyInstallRestrictionPolicy(snap.InstallRestriction);
        _policyExecutor.ApplyBrowserPolicy(snap.Browser);
        _policyExecutor.ApplyDeviceControlPolicy(snap.Devices);
        _policyExecutor.ApplyTamperProtectionPolicy(snap.TamperProtection);
        if (snap.DriveFreeze.Mode != DriveFreezeMode.None || snap.DriveFreeze.ThawForMaintenance)
        {
            _policyExecutor.ApplyDriveFreezePolicy(snap.DriveFreeze, _systemInfo.DetectDeepFreezeState());
        }
        LockStateChanged?.Invoke(snap.LockState);
        TamperProtectionChanged?.Invoke(snap.TamperProtection);
        DriveFreezeChanged?.Invoke(snap.DriveFreeze);
    }

    private void ApplyInputEvent(RemoteInputEventDto evt)
    {
        switch (evt.EventType)
        {
            case "MouseMove":
                _inputInjector.MoveMouseNormalized(evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseDown":
                _inputInjector.MouseButton(evt.MouseButton ?? "Left", true, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseUp":
                _inputInjector.MouseButton(evt.MouseButton ?? "Left", false, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseWheel":
                _inputInjector.MouseWheel(evt.WheelDelta, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "KeyDown":
                _inputInjector.KeyEvent(evt.VirtualKeyCode, true, evt.IsExtendedKey);
                break;
            case "KeyUp":
                _inputInjector.KeyEvent(evt.VirtualKeyCode, false, evt.IsExtendedKey);
                break;
        }
    }

    private void SendAck(long correlationId, bool succeeded, string message, bool wasAuditOnly = false, bool rolledBack = false)
    {
        TryEnqueue(ProtocolFrame.FromJson(
            MessageType.CommandAck,
            new CommandAckDto(correlationId, _options.DeviceId, succeeded, message, wasAuditOnly, rolledBack),
            correlationId));
    }

    private bool TryEnqueue(ProtocolFrame frame) => _outboundChannel?.Writer.TryWrite(frame) == true;
    private long NextCorrelationId() => Interlocked.Increment(ref _correlationSeq);

    public async ValueTask DisposeAsync()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null) return;
        try { cts.Cancel(); } catch { }
        if (_connectionLoopTask is not null) { try { await _connectionLoopTask.ConfigureAwait(false); } catch { } }
        cts.Dispose();
    }
}
