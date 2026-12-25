using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Security;

namespace TouchTechLab.Server;

public sealed partial class TeacherServer
{
    // --- Screen Monitoring ---
    public Task<List<CommandExecutionResult>> ConfigureScreenMonitoringAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        ScreenStreamConfigDto config,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MonitorScreens, "Cấu hình giám sát màn hình");
        return DispatchCommandAsync(deviceIds, MessageType.ScreenStreamConfig, config, ct: ct);
    }

    public Task<List<CommandExecutionResult>> CaptureScreenshotAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        int displayIndex = 0,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MonitorScreens, "Chụp ảnh màn hình học sinh");
        return DispatchCommandAsync(deviceIds, MessageType.RequestScreenshot, new { DisplayIndex = displayIndex }, ct: ct);
    }

    public Task<List<CommandExecutionResult>> SetSessionRecordingAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        bool startRecording,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MonitorScreens, "Ghi phiên hỗ trợ");
        var type = startRecording ? MessageType.StartSessionRecording : MessageType.StopSessionRecording;
        LogAudit(session, startRecording ? "StartSessionRecording" : "StopSessionRecording", string.Join(",", deviceIds), true, "Cập nhật ghi phiên hỗ trợ");
        return DispatchCommandAsync(deviceIds, type, new { Recording = startRecording, Actor = session.Username }, ct: ct);
    }

    // --- Remote Control & Persistent Lock (NO TIMER, NO AUTO-UNLOCK) ---
    public Task<List<CommandExecutionResult>> SendRemoteInputAsync(
        AuthenticatedSession session,
        string deviceId,
        RemoteInputEventDto inputEvent,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.RemoteControl, "Điều khiển chuột/bàn phím từ xa");
        return DispatchCommandAsync(new[] { deviceId }, MessageType.RemoteInputEvent, inputEvent, ct: ct);
    }

    /// <summary>
    /// Locks or unlocks input/screen persistently. Never uses timers, countdowns, or auto-unlock.
    /// Persisted in both Teacher SQLite DB and Student signed local policy store.
    /// </summary>
    public async Task<List<CommandExecutionResult>> SetLockStateAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        bool lockInput,
        bool blankScreen,
        string? lockMessage = null,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.LockUnlock, lockInput || blankScreen ? "Khóa máy học sinh" : "Mở khóa máy học sinh");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        long epoch = NextPolicyEpoch();

        var lockState = new PersistentLockState
        {
            IsInputLocked = lockInput,
            IsScreenBlanked = blankScreen,
            LockMessage = string.IsNullOrWhiteSpace(lockMessage)
                ? "Màn hình đang được giáo viên khóa. Vui lòng chú ý nghe giảng."
                : lockMessage,
            LockedByUsername = session.Username,
            LockedAtUtc = (lockInput || blankScreen) ? DateTime.UtcNow : null,
            PolicyEpoch = epoch
        };

        foreach (string id in ids)
        {
            var existing = _db.GetDeviceWithPolicy(id);
            if (existing is not null)
            {
                var updatedPolicy = existing.Value.Policy with
                {
                    PolicyEpoch = epoch,
                    LockState = lockState,
                    UpdatedAtUtc = DateTime.UtcNow
                };
                _db.UpdateDevicePolicy(id, updatedPolicy);
                NotifyDeviceStatusChanged(id);
            }
        }

        LogAudit(session, (lockInput || blankScreen) ? "LockMachines" : "UnlockMachines",
            $"{ids.Count} máy", true, $"InputLocked={lockInput}, ScreenBlanked={blankScreen}, Epoch={epoch}");

        return await DispatchCommandAsync(ids, MessageType.ApplyLockState, lockState, ct: ct).ConfigureAwait(false);
    }

    public Task<List<CommandExecutionResult>> UnlockAllAsync(AuthenticatedSession session, string? labId = null, CancellationToken ct = default)
    {
        var allDeviceIds = _db.GetAllDevicesWithPolicies(labId).Select(d => d.Device.DeviceId).ToList();
        return SetLockStateAsync(session, allDeviceIds, lockInput: false, blankScreen: false, lockMessage: string.Empty, ct: ct);
    }

    public string GenerateEmergencyRecoveryCode(AuthenticatedSession session, string deviceId, string challengeNonce)
    {
        RbacPolicy.EnsurePermission(session, Permission.EmergencyRecovery, "Sinh mã phục hồi khẩn cấp");
        var dev = _db.GetDeviceWithPolicy(deviceId)
            ?? throw new KeyNotFoundException($"Không tìm thấy thiết bị '{deviceId}'.");
        string code = EmergencyRecoveryService.ComputeRecoveryCode(deviceId, dev.Device.RecoveryKeyEncrypted, challengeNonce);
        LogAudit(session, "GenerateEmergencyRecoveryCode", deviceId, true, $"Challenge={challengeNonce}");
        return code;
    }

    public async Task<List<CommandExecutionResult>> SendWakeOnLanAsync(AuthenticatedSession session, IEnumerable<string> deviceIds, CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.PowerControl, "Bật máy từ xa (Wake-on-LAN)");
        var results = new List<CommandExecutionResult>();
        foreach (string id in deviceIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = _db.GetDeviceWithPolicy(id);
            if (found is null || string.IsNullOrWhiteSpace(found.Value.Device.MacAddress))
            {
                results.Add(new CommandExecutionResult(id, id, false, "Không có địa chỉ MAC để gửi Wake-on-LAN.", DateTime.UtcNow));
                continue;
            }
            try
            {
                await WakeOnLanSender.SendAsync(found.Value.Device.MacAddress, ct: ct).ConfigureAwait(false);
                results.Add(new CommandExecutionResult(id, found.Value.Device.MachineName, true, $"Đã gửi gói Wake-on-LAN tới {found.Value.Device.MacAddress}.", DateTime.UtcNow));
            }
            catch (Exception ex)
            {
                results.Add(new CommandExecutionResult(id, found.Value.Device.MachineName, false, $"Lỗi WOL: {ex.Message}", DateTime.UtcNow));
            }
        }
        LogAudit(session, "WakeOnLan", $"{results.Count} máy", true, "Gửi gói Wake-on-LAN");
        return results;
    }

    public Task<List<CommandExecutionResult>> ExecutePowerActionAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        PowerActionDto powerAction,
        CancellationToken ct = default)
    {
        if (string.Equals(powerAction.Action, "ResetPassword", StringComparison.OrdinalIgnoreCase))
        {
            RbacPolicy.EnsurePermission(session, Permission.ResetWindowsPassword, "Đặt lại mật khẩu Windows");
        }
        else
        {
            RbacPolicy.EnsurePermission(session, Permission.PowerControl, $"Điều khiển nguồn ({powerAction.Action})");
        }

        LogAudit(session, $"Power_{powerAction.Action}", string.Join(",", deviceIds), true, $"TargetUser={powerAction.TargetUsername ?? "(current)"}");
        return DispatchCommandAsync(deviceIds, MessageType.PowerAction, powerAction, ct: ct);
    }

    public Task<List<CommandExecutionResult>> OpenTargetOnStudentsAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string target,
        string? arguments = null,
        bool isUrl = false,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.RemoteControl, "Mở ứng dụng / tệp / website từ xa");
        return DispatchCommandAsync(deviceIds, MessageType.OpenTarget, new OpenTargetDto(target, arguments, isUrl), ct: ct);
    }

    public Task<List<CommandExecutionResult>> CloseProcessOnStudentsAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string processName,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageApplications, "Đóng ứng dụng từ xa");
        return DispatchCommandAsync(deviceIds, MessageType.CloseProcess, new CloseProcessDto(processName), ct: ct);
    }

    public Task<List<CommandExecutionResult>> SetAudioVolumeAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        int volumePercent,
        bool mute,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.RemoteControl, "Điều chỉnh âm lượng");
        int clamped = Math.Clamp(volumePercent, 0, 100);
        return DispatchCommandAsync(deviceIds, MessageType.SetAudioVolume, new SetAudioVolumeDto(clamped, mute), ct: ct);
    }

    public Task<List<CommandExecutionResult>> SendNotificationAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string title,
        string message,
        string severity = "Info",
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Gửi thông báo");
        return DispatchCommandAsync(deviceIds, MessageType.SendNotification, new NotificationDto(title, message, severity), ct: ct);
    }

    // --- Multi-Control (Đồng bộ thao tác hàng loạt) ---
    public async Task<string> StartMultiControlAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string? requiredAppProcess = null,
        string? targetUrl = null,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MultiControl, "Bắt đầu Multi-Control");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string sessionId = MultiControl.BeginSession(ids);

        // Pre-flight check on every target machine
        var preFlightReq = new MultiControlPreFlightRequestDto(sessionId, requiredAppProcess, targetUrl);
        await DispatchCommandAsync(ids, MessageType.MultiControlPreFlightRequest, preFlightReq, ct: ct).ConfigureAwait(false);

        var stateMsg = new MultiControlStateChangeDto(sessionId, MultiControlSessionState.Running, _options.ServerName);
        await DispatchCommandAsync(ids, MessageType.MultiControlStateChange, stateMsg, ct: ct).ConfigureAwait(false);
        LogAudit(session, "MultiControlStart", $"{ids.Count} máy", true, $"Session={sessionId}, App={requiredAppProcess}");
        return sessionId;
    }

    public Task<List<CommandExecutionResult>> SetMultiControlPausedAsync(AuthenticatedSession session, bool paused, CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MultiControl, paused ? "Tạm dừng Multi-Control" : "Tiếp tục Multi-Control");
        if (paused) MultiControl.Pause(); else MultiControl.Resume();
        var dto = new MultiControlStateChangeDto(MultiControl.ActiveSessionId ?? string.Empty, MultiControl.State, _options.ServerName);
        return DispatchCommandAsync(MultiControl.TargetDeviceIds, MessageType.MultiControlStateChange, dto, ct: ct);
    }

    public async Task StopMultiControlAsync(AuthenticatedSession session, bool isEmergencyStop, CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.MultiControl, isEmergencyStop ? "Dừng khẩn cấp Multi-Control" : "Kết thúc Multi-Control");
        var targets = MultiControl.TargetDeviceIds.ToList();
        string sessionId = MultiControl.ActiveSessionId ?? string.Empty;

        if (isEmergencyStop) MultiControl.EmergencyStop(); else MultiControl.Stop();

        var msgType = isEmergencyStop ? MessageType.MultiControlEmergencyStop : MessageType.MultiControlStateChange;
        var dto = new MultiControlStateChangeDto(sessionId, MultiControl.State, _options.ServerName);
        // Priority fan-out without waiting for slow machines
        foreach (string id in targets)
        {
            if (_clients.TryGetValue(id, out var client) && client.IsConnected)
            {
                client.TryEnqueue(ProtocolFrame.FromJson(msgType, dto, NextCorrelationId()));
            }
        }
        LogAudit(session, isEmergencyStop ? "MultiControlEmergencyStop" : "MultiControlStop", $"{targets.Count} máy", true, $"Session={sessionId}");
        await Task.CompletedTask;
    }

    public int BroadcastMultiControlInput(
        AuthenticatedSession session,
        IEnumerable<RemoteInputEventDto> events,
        bool isSourcePasswordField)
    {
        RbacPolicy.EnsurePermission(session, Permission.MultiControl, "Phát thao tác Multi-Control");
        if (MultiControl.State != MultiControlSessionState.Running || MultiControl.ActiveSessionId is null)
        {
            return 0;
        }

        var safeEvents = events
            .Where(e => MultiControlCoordinator.IsEventAllowedForMultiControl(e, isSourcePasswordField))
            .Select(e => e with { IsMultiControl = true, SessionId = MultiControl.ActiveSessionId })
            .ToList();

        if (safeEvents.Count == 0) return 0;

        var batch = new MultiControlInputBatchDto(MultiControl.ActiveSessionId, MultiControl.NextSequenceNumber(), safeEvents);
        var frame = ProtocolFrame.FromJson(MessageType.MultiControlInputBatch, batch, NextCorrelationId());

        int dispatched = 0;
        foreach (string id in MultiControl.TargetDeviceIds)
        {
            if (_clients.TryGetValue(id, out var client) && client.IsConnected && client.TryEnqueue(frame))
            {
                dispatched++;
            }
        }
        return dispatched;
    }

    // --- Broadcast & Whiteboard ---
    public Task<List<CommandExecutionResult>> StartBroadcastAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        BroadcastStartDto startDto,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.Broadcast, "Bắt đầu trình chiếu");
        LogAudit(session, "BroadcastStart", $"{deviceIds.Count()} máy", true, $"Kind={startDto.SourceKind}, Source={startDto.SourceTitle}");
        return DispatchCommandAsync(deviceIds, MessageType.BroadcastStart, startDto, ct: ct);
    }

    public int FanOutBroadcastFrame(AuthenticatedSession session, IEnumerable<string> deviceIds, BroadcastFrameDto frameDto)
    {
        RbacPolicy.EnsurePermission(session, Permission.Broadcast, "Phát khung hình trình chiếu");
        // Encode once, fan-out to all targets
        var frame = ProtocolFrame.FromJson(MessageType.BroadcastFrame, frameDto, NextCorrelationId());
        int sent = 0;
        foreach (string id in deviceIds)
        {
            if (_clients.TryGetValue(id, out var client) && client.IsConnected && client.TryEnqueue(frame))
            {
                sent++;
            }
        }
        return sent;
    }

    public int FanOutWhiteboardStroke(AuthenticatedSession session, IEnumerable<string> deviceIds, WhiteboardStrokeDto stroke)
    {
        RbacPolicy.EnsurePermission(session, Permission.Broadcast, "Vẽ bảng trắng tương tác");
        var frame = ProtocolFrame.FromJson(MessageType.WhiteboardStroke, stroke, NextCorrelationId());
        int sent = 0;
        foreach (string id in deviceIds)
        {
            if (_clients.TryGetValue(id, out var client) && client.IsConnected && client.TryEnqueue(frame))
            {
                sent++;
            }
        }
        return sent;
    }

    public Task<List<CommandExecutionResult>> StopBroadcastAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string broadcastId,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.Broadcast, "Dừng trình chiếu");
        return DispatchCommandAsync(deviceIds, MessageType.BroadcastStop, new { BroadcastId = broadcastId }, ct: ct);
    }
}
