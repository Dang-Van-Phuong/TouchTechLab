using TouchTechLab.Protocol;

namespace TouchTechLab.Server;

/// <summary>
/// NetSupport-class Dual-Stream Adaptive Bandwidth Engine:
/// - Thumbnail Grid (1 to 100+ PCs): crisp low-bandwidth stream (400-480px @ 1.5-3 FPS) + pixel-diff skipping.
/// - Active ClientView / Remote Control: instant switch to Native Full HD 1920x1080 @ 30 FPS (Q90) for razor-sharp text & zero-lag control.
/// </summary>
public static class AdaptiveStreamPolicy
{
    public static ScreenStreamConfigDto ComputeThumbnailConfig(int concurrentMachines, double avgRttMs, int displayIndex = 0)
    {
        (int w, int h, int q, double fps) = concurrentMachines switch
        {
            <= 20 => (480, 270, 72, 3.0),
            <= 60 => (400, 225, 68, 2.0),
            _ => (320, 180, 62, 1.2)
        };

        if (avgRttMs > 150)
        {
            q = Math.Max(40, q - 15);
            fps = Math.Max(0.5, Math.Round(fps * 0.5, 2));
        }
        else if (avgRttMs > 60)
        {
            q = Math.Max(48, q - 8);
            fps = Math.Max(0.8, Math.Round(fps * 0.75, 2));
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
        int q = avgRttMs > 120 ? 74 : avgRttMs > 50 ? 82 : 90;
        double fps = avgRttMs > 120 ? 15.0 : avgRttMs > 50 ? 22.0 : 30.0;
        int maxW = avgRttMs > 120 ? 1280 : avgRttMs > 50 ? 1600 : 1920;
        int maxH = avgRttMs > 120 ? 720 : avgRttMs > 50 ? 900 : 1080;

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
