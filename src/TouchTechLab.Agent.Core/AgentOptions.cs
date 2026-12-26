namespace TouchTechLab.Agent.Core;

public sealed class AgentOptions
{
    public string DeviceId { get; set; } = $"DEV-{Environment.MachineName}";
    public string LabId { get; set; } = "lab-01";
    public string MachineName { get; set; } = Environment.MachineName;
    public string StudentAccountName { get; set; } = Environment.UserName;
    public string MacAddress { get; set; } = "AA:BB:CC:DD:EE:01";
    public string AgentVersion { get; set; } = "1.0.0";
    public string ServerHost { get; set; } = "AUTO";
    public int ServerPort { get; set; } = 48700;
    public string RoomName { get; set; } = "PHONG-MAY-01";
    public int DiscoveryUdpPort { get; set; } = 48701;
    public string EnrollmentToken { get; set; } = "TTL-LAB-ENROLL-2026";
    public string? PinnedServerCertThumbprint { get; set; }
    public string DataDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "AgentData");
    public int TelemetryIntervalMs { get; set; } = 5000;
    public int InitialReconnectDelayMs { get; set; } = 500;
    public int MaxReconnectDelayMs { get; set; } = 15_000;
    public bool EnableScreenStreaming { get; set; } = true;
}
