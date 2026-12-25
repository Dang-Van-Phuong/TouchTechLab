using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Protocol;

public sealed record HelloRequestDto(
    string DeviceId,
    string LabId,
    string MachineName,
    string IpAddress,
    string MacAddress,
    string AgentVersion,
    string? EnrollmentToken,
    string? DeviceSecret,
    MachineTelemetry InitialTelemetry);

public sealed record HelloResponseDto(
    bool Accepted,
    string Message,
    string? AssignedLabId,
    string? AssignedDeviceSecret,
    string? RecoveryKey,
    string ServerCertThumbprint,
    PolicySnapshot? ActivePolicySnapshot);

public sealed record HeartbeatDto(long TimestampUnixMs, int ActiveClientsHint = 1);

public sealed record CommandAckDto(
    long CorrelationId,
    string DeviceId,
    bool Succeeded,
    string Message,
    bool WasAuditOnly = false,
    bool RolledBack = false);

public sealed record ScreenStreamConfigDto(
    bool Enabled,
    int DisplayIndex,
    int MaxWidth,
    int MaxHeight,
    int JpegQuality,
    double TargetFps,
    bool AdaptiveBandwidth);

public sealed record ScreenFramePacketDto(
    string DeviceId,
    int DisplayIndex,
    int SourceWidth,
    int SourceHeight,
    int EncodedWidth,
    int EncodedHeight,
    string Format,
    long SequenceNumber,
    string ImageBase64,
    DateTime CapturedAtUtc);

public sealed record RemoteInputEventDto(
    string EventType, // "MouseMove", "MouseDown", "MouseUp", "MouseWheel", "KeyDown", "KeyUp"
    double NormalizedX,
    double NormalizedY,
    int DisplayIndex,
    string? MouseButton,
    int WheelDelta,
    int VirtualKeyCode,
    bool IsExtendedKey,
    bool IsMultiControl,
    string? SessionId);

public sealed record PowerActionDto(
    string Action, // "Shutdown", "Restart", "Logoff", "ResetPassword"
    string? TargetUsername = null,
    string? NewPassword = null);

public sealed record OpenTargetDto(
    string Target,
    string? Arguments = null,
    bool IsUrl = false);

public sealed record CloseProcessDto(string ProcessName);

public sealed record SetAudioVolumeDto(int VolumePercent, bool Mute);

public sealed record NotificationDto(string Title, string Message, string Severity = "Info");

public sealed record MultiControlPreFlightRequestDto(
    string SessionId,
    string? RequiredApplicationProcessName,
    string? TargetUrl);

public sealed record MultiControlPreFlightResponseDto(
    string SessionId,
    string DeviceId,
    string MachineName,
    bool Ready,
    int ScreenWidth,
    int ScreenHeight,
    bool TargetAppRunning,
    string Message);

public sealed record MultiControlStateChangeDto(
    string SessionId,
    MultiControlSessionState State,
    string? SourceMachineName);

public sealed record MultiControlInputBatchDto(
    string SessionId,
    long SequenceNumber,
    List<RemoteInputEventDto> Events);

public sealed record MultiControlActionReportDto(
    string SessionId,
    string DeviceId,
    string MachineName,
    long SequenceNumber,
    bool Succeeded,
    bool SkippedSensitiveField,
    string Message);

public sealed record BroadcastStartDto(
    string BroadcastId,
    BroadcastSourceKind SourceKind,
    string SourceTitle,
    bool FullScreen,
    bool IncludeAudio);

public sealed record BroadcastFrameDto(
    string BroadcastId,
    long SequenceNumber,
    int Width,
    int Height,
    string Format,
    string ImageBase64);

public sealed record WhiteboardStrokeDto(
    string BroadcastId,
    string StrokeId,
    string ColorHex,
    double Thickness,
    List<double[]> NormalizedPoints);

public sealed record FileTransferOfferDto(
    string TransferId,
    string Direction,
    string RelativePath,
    string DestinationDirectory,
    bool CreateDirectoryIfMissing,
    long TotalSizeBytes,
    string Sha256,
    string? StudentName = null);

public sealed record FileTransferChunkDto(
    string TransferId,
    int ChunkIndex,
    string DataBase64,
    bool IsLastChunk);

public sealed record FileTransferCompleteDto(
    string TransferId,
    string DeviceId,
    bool Succeeded,
    string ComputedSha256,
    string Message);

public sealed record CollectFilesRequestDto(
    string RequestId,
    string SourceDirectoryOnStudent,
    string SearchPattern);

public sealed record SoftwareDeployStartDto(
    string JobId,
    ApprovedSoftwarePackage Package,
    string Operation);

public sealed record SoftwareDeployChunkDto(
    string JobId,
    int ChunkIndex,
    string DataBase64,
    bool IsLastChunk);

public sealed record SoftwareDeployProgressDto(
    string JobId,
    string DeviceId,
    string MachineName,
    string State,
    int ProgressPercent,
    string Message);

public sealed record AutoUpdateOfferDto(
    UpdatePackageManifest Manifest,
    bool RequireManualRestart);

public sealed record AutoUpdateChunkDto(
    string Version,
    int ChunkIndex,
    string DataBase64,
    bool IsLastChunk);

public sealed record AutoUpdateResultDto(
    string DeviceId,
    string TargetVersion,
    bool Succeeded,
    bool RolledBack,
    string Message);

public sealed record WallpaperApplyDto(
    WallpaperPolicy Policy,
    string? ImageBase64);

public sealed record DiscoveryBeaconDto(
    string ServerName,
    string ServerIp,
    int TcpPort,
    string CertThumbprint,
    string SignatureBase64,
    long TimestampUnixMs);

public sealed record AttendanceRequestDto(string SessionId, string LabId, string Prompt);

public sealed record AttendanceResponseDto(
    string SessionId,
    string DeviceId,
    string MachineName,
    string StudentName,
    string StudentCode);

public sealed record GroupAssignmentDto(string LabId, string GroupName, bool IsLeader, List<string> MemberMachineNames);
