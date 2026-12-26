using System.Security.Cryptography.X509Certificates;

namespace TouchTechLab.Server;

public sealed class ServerOptions
{
    public string BindAddress { get; init; } = "0.0.0.0";
    public int TcpPort { get; init; } = 48700;
    public int DiscoveryUdpPort { get; init; } = 48701;
    public bool EnableDiscoveryBeacon { get; init; } = true;
    public string ServerName { get; init; } = Environment.MachineName;
    public string RoomName { get; set; } = "PHONG-MAY-01";
    public string DataDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "TeacherData");
    public string EnrollmentToken { get; set; } = "TTL-LAB-ENROLL-2026";
    public int HeartbeatIntervalSeconds { get; init; } = 10;
    public int ClientTimeoutSeconds { get; init; } = 35;
    public int OutboundChannelCapacity { get; init; } = 256;
    public X509Certificate2? ServerCertificate { get; init; }

    public string WallpapersDirectory => Path.Combine(DataDirectory, "Wallpapers");
    public string PackagesDirectory => Path.Combine(DataDirectory, "ApprovedPackages");
    public string UpdatesDirectory => Path.Combine(DataDirectory, "Updates");
    public string CollectedHomeworkDirectory => Path.Combine(DataDirectory, "CollectedHomework");
    public string RecordingsDirectory => Path.Combine(DataDirectory, "Recordings");
}
