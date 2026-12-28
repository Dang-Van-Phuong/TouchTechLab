using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Student.Tray;

public partial class LockOverlayWindow : Window
{
    private readonly Func<string, string, Task> _onRecoverySubmit;
    private readonly string _nonce;
    private IntPtr _keyboardHookId = IntPtr.Zero;
    private LowLevelKeyboardProc? _keyboardProc;

    public bool AllowClose { get; set; }

    public LockOverlayWindow(Func<string, string, Task> onRecoverySubmit)
    {
        InitializeComponent();
        _onRecoverySubmit = onRecoverySubmit;
        _nonce = EmergencyRecoveryService.GenerateChallengeNonce();
        ChallengeText.Text = $"Chuỗi thử thách (Challenge): {_nonce}";

        Loaded += (_, _) =>
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            Topmost = true;
            Activate();
            InstallKeyboardHook();
        };
        Closed += (_, _) => UninstallKeyboardHook();
    }

    public void UpdateState(PersistentLockState state)
    {
        LockMessageText.Text = state.IsScreenBlanked
            ? "Màn hình đã được giáo viên tạm làm đen."
            : (string.IsNullOrWhiteSpace(state.LockMessage)
                ? "Màn hình đã được giáo viên khóa."
                : state.LockMessage);
        Topmost = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Strictly prevent student from closing lock overlay via Alt+F4; only teacher or verified admin recovery unlocks!
        if (!AllowClose)
        {
            e.Cancel = true;
            return;
        }
        UninstallKeyboardHook();
        base.OnClosing(e);
    }

    private async void OnSubmitRecoveryClick(object sender, RoutedEventArgs e)
    {
        string code = RecoveryCodeBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code)) return;
        await _onRecoverySubmit(_nonce, code);
        RecoveryCodeBox.Clear();
    }

    // ==================== SESSION 1 LOW-LEVEL KEYBOARD HOOK (BLOCKS ALT+TAB, WIN, ALT+F4, CTRL+ESC) ====================
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_TAB = 0x09;
    private const int VK_ESCAPE = 0x1B;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;
    private const int VK_F4 = 0x73;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private void InstallKeyboardHook()
    {
        if (_keyboardHookId != IntPtr.Zero) return;
        try
        {
            _keyboardProc = HookCallback;
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            IntPtr hMod = curModule is not null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;
            _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
        }
        catch { }
    }

    private void UninstallKeyboardHook()
    {
        if (_keyboardHookId == IntPtr.Zero) return;
        try { UnhookWindowsHookEx(_keyboardHookId); } catch { }
        _keyboardHookId = IntPtr.Zero;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !AllowClose && (wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN))
        {
            int vkCode = Marshal.ReadInt32(lParam);
            bool altDown = (GetAsyncKeyState(0x12) & 0x8000) != 0;
            bool ctrlDown = (GetAsyncKeyState(0x11) & 0x8000) != 0;

            if (vkCode == VK_LWIN || vkCode == VK_RWIN ||
                (altDown && vkCode == VK_TAB) ||
                (altDown && vkCode == VK_F4) ||
                (altDown && vkCode == VK_ESCAPE) ||
                (ctrlDown && vkCode == VK_ESCAPE))
            {
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
