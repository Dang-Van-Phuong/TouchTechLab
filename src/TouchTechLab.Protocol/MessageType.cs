namespace TouchTechLab.Protocol;

public enum MessageType : ushort
{
    // Connection, Auth, Discovery & Heartbeat (1-99)
    HelloRequest = 1,
    HelloResponse = 2,
    HeartbeatPing = 3,
    HeartbeatPong = 4,
    TelemetryReport = 5,
    CommandAck = 6,
    DisconnectNotice = 7,

    // Screen Monitoring & Adaptive Streaming (100-149)
    ScreenStreamConfig = 100,
    ScreenFrameData = 101,
    RequestScreenshot = 102,
    ScreenshotData = 103,
    StartSessionRecording = 104,
    StopSessionRecording = 105,

    // Remote Control & Power (150-199)
    RemoteInputEvent = 150,
    ApplyLockState = 151,
    PowerAction = 152,
    OpenTarget = 153,
    CloseProcess = 154,
    SetAudioVolume = 155,
    SendNotification = 156,
    ResetWindowsPassword = 157,
    EmergencyRecoveryAttempt = 158,

    // Multi-Control (200-249)
    MultiControlPreFlightRequest = 200,
    MultiControlPreFlightResponse = 201,
    MultiControlStateChange = 202,
    MultiControlInputBatch = 203,
    MultiControlActionReport = 204,
    MultiControlEmergencyStop = 205,

    // Broadcast & Interactive Whiteboard (250-299)
    BroadcastStart = 250,
    BroadcastFrame = 251,
    BroadcastAudioChunk = 252,
    BroadcastStop = 253,
    WhiteboardStroke = 254,
    WhiteboardClear = 255,

    // Policy Enforcement (300-399)
    SyncFullPolicySnapshot = 300,
    ApplyInternetPolicy = 301,
    ApplyApplicationPolicy = 302,
    ApplyInstallRestrictionPolicy = 303,
    RollbackInstallRestrictionPolicy = 304,
    ApplyWallpaperPolicy = 305,
    ApplyBrowserPolicy = 306,
    ApplyDeviceControlPolicy = 307,
    QueryProcessesRequest = 308,
    QueryProcessesResponse = 309,
    QueryInstalledSoftwareRequest = 310,
    QueryInstalledSoftwareResponse = 311,
    QueryUsageHistoryRequest = 312,
    QueryUsageHistoryResponse = 313,
    ApplyDriveFreezePolicy = 314,
    ApplyTamperProtectionPolicy = 315,
    ClearDriveD = 316,

    // Software Deployment & Auto-Update (400-449)
    SoftwareDeployStart = 400,
    SoftwareDeployChunk = 401,
    SoftwareDeployExecute = 402,
    SoftwareDeployProgress = 403,
    AutoUpdateOffer = 410,
    AutoUpdateChunk = 411,
    AutoUpdateApply = 412,
    AutoUpdateResult = 413,

    // File Distribution & Homework Collection (450-499)
    FileTransferOffer = 450,
    FileTransferChunk = 451,
    FileTransferComplete = 452,
    CollectFilesRequest = 453,
    StudentSubmitFile = 454,

    // Teaching, Communication & Exams (500-599)
    AttendanceRequest = 500,
    AttendanceResponse = 501,
    ChatMessagePacket = 502,
    HelpRequestPacket = 503,
    PollDispatch = 504,
    PollResponsePacket = 505,
    RewardNotification = 506,
    QuizDispatch = 507,
    QuizSubmitPacket = 508,
    GroupAssignmentPacket = 509
}
