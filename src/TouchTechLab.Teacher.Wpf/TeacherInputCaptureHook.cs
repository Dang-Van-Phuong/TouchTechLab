using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TouchTechLab.Protocol;
using TouchTechLab.Windows;

namespace TouchTechLab.Teacher.Wpf;

/// <summary>
/// Global low-level mouse & keyboard capture hook for Teacher-Source Multi-Control.
/// Normalizes coordinates (0..1) for cross-resolution accuracy, throttles MouseMove to ~50 Hz,
/// blocks password/UAC fields, and provides Pause/Break emergency stop hotkey.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TeacherInputCaptureHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const int WM_MOUSEMOVE = 0x0200;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_MBUTTONUP = 0x0208;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int VK_PAUSE = 0x13;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly WindowsInputInjector _securityDetector = new();
    private HookProc? _mouseProc;
    private HookProc? _kbdProc;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private IntPtr _kbdHookId = IntPtr.Zero;
    private long _lastMoveTicks;

    public bool IsActive => _mouseHookId != IntPtr.Zero || _kbdHookId != IntPtr.Zero;

    public event Action<RemoteInputEventDto, bool>? InputCaptured;
    public event Action? EmergencyStopRequested;

    public void Start()
    {
        if (IsActive) return;
        IntPtr hMod = GetModuleHandle(null);
        _mouseProc = MouseHookCallback;
        _kbdProc = KeyboardHookCallback;
        _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
        _kbdHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, hMod, 0);
    }

    public void Stop()
    {
        if (_mouseHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
        if (_kbdHookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_kbdHookId);
            _kbdHookId = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            double w = Math.Max(1, GetSystemMetrics(0));
            double h = Math.Max(1, GetSystemMetrics(1));
            double nx = Math.Clamp(info.ptX / w, 0.0, 1.0);
            double ny = Math.Clamp(info.ptY / h, 0.0, 1.0);

            RemoteInputEventDto? evt = null;
            switch (msg)
            {
                case WM_MOUSEMOVE:
                    long now = Environment.TickCount64;
                    if (now - _lastMoveTicks >= 20)
                    {
                        _lastMoveTicks = now;
                        evt = new RemoteInputEventDto("MouseMove", nx, ny, 0, null, 0, 0, false, true, null);
                    }
                    break;
                case WM_LBUTTONDOWN:
                    evt = new RemoteInputEventDto("MouseDown", nx, ny, 0, "Left", 0, 0, false, true, null);
                    break;
                case WM_LBUTTONUP:
                    evt = new RemoteInputEventDto("MouseUp", nx, ny, 0, "Left", 0, 0, false, true, null);
                    break;
                case WM_RBUTTONDOWN:
                    evt = new RemoteInputEventDto("MouseDown", nx, ny, 0, "Right", 0, 0, false, true, null);
                    break;
                case WM_RBUTTONUP:
                    evt = new RemoteInputEventDto("MouseUp", nx, ny, 0, "Right", 0, 0, false, true, null);
                    break;
                case WM_MBUTTONDOWN:
                    evt = new RemoteInputEventDto("MouseDown", nx, ny, 0, "Middle", 0, 0, false, true, null);
                    break;
                case WM_MBUTTONUP:
                    evt = new RemoteInputEventDto("MouseUp", nx, ny, 0, "Middle", 0, 0, false, true, null);
                    break;
                case WM_MOUSEWHEEL:
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    evt = new RemoteInputEventDto("MouseWheel", nx, ny, 0, null, delta, 0, false, true, null);
                    break;
            }

            if (evt is not null)
            {
                InputCaptured?.Invoke(evt, false);
            }
        }
        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)info.vkCode;

            // Phím dừng khẩn cấp: Pause/Break
            if (vk == VK_PAUSE && (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN))
            {
                EmergencyStopRequested?.Invoke();
                return CallNextHookEx(_kbdHookId, nCode, wParam, lParam);
            }

            bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            if (isDown || isUp)
            {
                bool isPasswordField = _securityDetector.IsFocusedControlSensitivePasswordField();
                if (!isPasswordField)
                {
                    bool isExtended = (info.flags & 0x01) != 0;
                    var evt = new RemoteInputEventDto(isDown ? "KeyDown" : "KeyUp", 0, 0, 0, null, 0, vk, isExtended, true, null);
                    InputCaptured?.Invoke(evt, false);
                }
            }
        }
        return CallNextHookEx(_kbdHookId, nCode, wParam, lParam);
    }

    public void Dispose() => Stop();

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int ptX;
        public int ptY;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);
}
