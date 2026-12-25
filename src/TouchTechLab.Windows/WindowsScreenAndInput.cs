using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using TouchTechLab.Core.Interfaces;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsScreenCapturer : IScreenCapturer
{
    private long _sequence;

    public IReadOnlyList<DisplayInfo> GetDisplays()
    {
        var displays = new List<DisplayInfo>();
        int idx = 0;
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            bool primary = GetMonitorInfo(hMon, ref info) && (info.dwFlags & 1) != 0;
            displays.Add(new DisplayInfo(idx++, rect.Right - rect.Left, rect.Bottom - rect.Top, primary));
            return true;
        }, IntPtr.Zero);

        if (displays.Count == 0)
        {
            int w = Math.Max(800, GetSystemMetrics(0));
            int h = Math.Max(600, GetSystemMetrics(1));
            displays.Add(new DisplayInfo(0, w, h, true));
        }
        return displays;
    }

    public CapturedFrame CaptureDisplay(int displayIndex, int maxWidth, int maxHeight, int jpegQuality)
    {
        var bounds = GetMonitorRect(displayIndex);
        int srcW = Math.Max(1, bounds.Right - bounds.Left);
        int srcH = Math.Max(1, bounds.Bottom - bounds.Top);

        double scale = Math.Min(1.0, Math.Min((double)maxWidth / srcW, (double)maxHeight / srcH));
        int dstW = Math.Max(64, (int)Math.Round(srcW * scale));
        int dstH = Math.Max(36, (int)Math.Round(srcH * scale));

        using var fullBmp = new Bitmap(srcW, srcH, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(fullBmp))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, new Size(srcW, srcH), CopyPixelOperation.SourceCopy);
        }

        using var resized = new Bitmap(dstW, dstH, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(resized))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(fullBmp, 0, 0, dstW, dstH);
        }

        byte[] jpegBytes = EncodeJpeg(resized, Math.Clamp(jpegQuality, 20, 95));
        return new CapturedFrame(displayIndex, srcW, srcH, dstW, dstH, jpegBytes, "jpeg", Interlocked.Increment(ref _sequence), DateTime.UtcNow);
    }

    private static byte[] EncodeJpeg(Bitmap bmp, int quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.MimeType == "image/jpeg");
        using var ms = new MemoryStream();
        if (codec is null)
        {
            bmp.Save(ms, ImageFormat.Jpeg);
            return ms.ToArray();
        }

        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
        bmp.Save(ms, codec, ep);
        return ms.ToArray();
    }

    private static RECT GetMonitorRect(int displayIndex)
    {
        var rects = new List<RECT>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref RECT rect, IntPtr data) =>
        {
            rects.Add(rect);
            return true;
        }, IntPtr.Zero);

        if (rects.Count > 0)
        {
            return rects[Math.Clamp(displayIndex, 0, rects.Count - 1)];
        }

        return new RECT { Left = 0, Top = 0, Right = Math.Max(800, GetSystemMetrics(0)), Bottom = Math.Max(600, GetSystemMetrics(1)) };
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}

[SupportedOSPlatform("windows")]
public sealed class WindowsInputInjector : IInputInjector
{
    private const int INPUT_MOUSE = 0;
    private const int INPUT_KEYBOARD = 1;
    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const int GWL_STYLE = -16;
    private const int ES_PASSWORD = 0x0020;

    /// <summary>
    /// Detects password edit controls, Windows Credential UI, and Lock/UAC desktops so Multi-Control NEVER syncs credentials.
    /// </summary>
    public bool IsFocusedControlSensitivePasswordField()
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return true; // Secure desktop (UAC / LogonUI) returns NULL

            var cls = new StringBuilder(256);
            _ = GetClassName(fg, cls, cls.Capacity);
            string className = cls.ToString();
            if (className.Contains("Credential", StringComparison.OrdinalIgnoreCase) ||
                className.Contains("LockScreen", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var gui = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
            uint tid = GetWindowThreadProcessId(fg, out _);
            if (GetGUIThreadInfo(tid, ref gui) && gui.hwndFocus != IntPtr.Zero)
            {
                int style = GetWindowLong(gui.hwndFocus, GWL_STYLE);
                if ((style & ES_PASSWORD) != 0)
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    public void MoveMouseNormalized(double normalizedX, double normalizedY, int displayIndex)
    {
        int absX = (int)Math.Round(Math.Clamp(normalizedX, 0.0, 1.0) * 65535);
        int absY = (int)Math.Round(Math.Clamp(normalizedY, 0.0, 1.0) * 65535);
        SendMouse(absX, absY, 0, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK);
    }

    public void MouseButton(string button, bool isDown, double normalizedX, double normalizedY, int displayIndex)
    {
        int absX = (int)Math.Round(Math.Clamp(normalizedX, 0.0, 1.0) * 65535);
        int absY = (int)Math.Round(Math.Clamp(normalizedY, 0.0, 1.0) * 65535);
        uint flag = button.ToLowerInvariant() switch
        {
            "right" => isDown ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP,
            "middle" => isDown ? MOUSEEVENTF_MIDDLEDOWN : MOUSEEVENTF_MIDDLEUP,
            _ => isDown ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP
        };
        SendMouse(absX, absY, 0, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK | flag);
    }

    public void MouseWheel(int delta, double normalizedX, double normalizedY, int displayIndex)
    {
        int absX = (int)Math.Round(Math.Clamp(normalizedX, 0.0, 1.0) * 65535);
        int absY = (int)Math.Round(Math.Clamp(normalizedY, 0.0, 1.0) * 65535);
        SendMouse(absX, absY, delta, MOUSEEVENTF_WHEEL | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK);
    }

    public void KeyEvent(int virtualKeyCode, bool isDown, bool isExtended)
    {
        uint flags = (isDown ? 0u : KEYEVENTF_KEYUP) | (isExtended ? KEYEVENTF_EXTENDEDKEY : 0u);
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion
            {
                ki = new KEYBDINPUT { wVk = (ushort)virtualKeyCode, dwFlags = flags }
            }
        };
        _ = SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    private static void SendMouse(int dx, int dy, int mouseData, uint flags)
    {
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            U = new InputUnion
            {
                mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = mouseData, dwFlags = flags }
            }
        };
        _ = SendInput(1, new[] { input }, Marshal.SizeOf<INPUT>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public int type; public InputUnion U; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
}
