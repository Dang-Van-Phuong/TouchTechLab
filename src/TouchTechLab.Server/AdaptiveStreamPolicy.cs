using TouchTechLab.Protocol;

namespace TouchTechLab.Server;

/// <summary>
/// Automatically tunes screen thumbnail resolution, JPEG quality, and FPS based on
/// concurrent online machine count (1 to 100+) and measured LAN RTT.
/// </summary>
public static class AdaptiveStreamPolicy
{
    public static ScreenStreamConfigDto ComputeThumbnailConfig(int concurrentMachines, double avgRttMs, int displayIndex = 0)
    {
        (int w, int h, int q, double fps) = concurrentMachines switch
        {
            <= 15 => (480, 270, 62, 3.0),
            <= 50 => (320, 180, 52, 1.5),
            _ => (240, 135, 45, 0.8)
        };

        if (avgRttMs > 150)
        {
            q = Math.Max(30, q - 15);
            fps = Math.Max(0.4, Math.Round(fps * 0.5, 2));
        }
        else if (avgRttMs > 60)
        {
            q = Math.Max(35, q - 8);
            fps = Math.Max(0.5, Math.Round(fps * 0.75, 2));
        }

        return new ScreenStreamConfigDto(
            Enabled: true,
            DisplayIndex: displayIndex,
            MaxWidth: w,
            MaxHeight: h,
            JpegQuality: q,
            TargetFps: fps,
            AdaptiveBandwidth: true);
    }

    public static ScreenStreamConfigDto ComputeFullViewConfig(double avgRttMs, int displayIndex = 0)
    {
        int q = avgRttMs > 120 ? 55 : avgRttMs > 50 ? 70 : 82;
        double fps = avgRttMs > 120 ? 10.0 : avgRttMs > 50 ? 18.0 : 25.0;
        int maxW = avgRttMs > 120 ? 1024 : 1280;
        int maxH = avgRttMs > 120 ? 576 : 720;

        return new ScreenStreamConfigDto(
            Enabled: true,
            DisplayIndex: displayIndex,
            MaxWidth: maxW,
            MaxHeight: maxH,
            JpegQuality: q,
            TargetFps: fps,
            AdaptiveBandwidth: true);
    }
}
