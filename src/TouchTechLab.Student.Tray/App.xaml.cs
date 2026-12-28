using System.Runtime.InteropServices;
using System.Windows;

namespace TouchTechLab.Student.Tray;

public partial class App : System.Windows.Application
{
    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiFlag);

    protected override void OnStartup(StartupEventArgs e)
    {
        // Per-Monitor V2 DPI Awareness (-4): đảm bảo chụp đúng độ phân giải vật lý Full HD 1920x1080 ngay cả khi Windows đặt Scale 125%/150%
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        base.OnStartup(e);
    }
}
