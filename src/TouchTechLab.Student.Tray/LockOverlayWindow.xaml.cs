using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Student.Tray;

public partial class LockOverlayWindow : Window
{
    private readonly Func<string, string, Task> _onRecoverySubmit;
    private readonly string _nonce;
    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;
    private LowLevelHookProc? _keyboardProc;
    private LowLevelHookProc? _mouseProc;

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
            InstallInputHooks();
        };
        Closed += (_, _) => UninstallInputHooks();
    }

    public void UpdateState(PersistentLockState state)
    {
        if (state.IsScreenBlanked)
        {
            Background = System.Windows.Media.Brushes.Black;
            LockCard.Visibility = Visibility.Collapsed;
        }
        else
        {
            Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(248, 247, 242));
            LockCard.Visibility = Visibility.Visible;
            LockMessageText.Text = string.IsNullOrWhiteSpace(state.LockMessage)
                ? "Màn hình đã được giáo viên khóa."
                : state.LockMessage;
        }
        Topmost = true;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            return;
        }
        UninstallInputHooks();
        base.OnClosing(e);
    }

    private async void OnSubmitRecoveryClick(object sender, RoutedEventArgs e)
    {
        string code = RecoveryCodeBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code)) return;
        await _onRecoverySubmit(_nonce, code);
        RecoveryCodeBox.Clear();
    }

    // ==================== SESSION 1 LOW-LEVEL KEYBOARD + MOUSE HOOKS (TOTAL LOCK UNTIL TEACHER UNLOCKS) ====================
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;

    private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);

    private void InstallInputHooks()
    {
        try
        {
            using var curProcess = Process.GetCurrentProcess();
            using var curModule = curProcess.MainModule;
            IntPtr hMod = curModule is not null ? GetModuleHandle(curModule.ModuleName) : IntPtr.Zero;

            if (_keyboardHookId == IntPtr.Zero)
            {
                _keyboardProc = KeyboardHookCallback;
                _keyboardHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
            }
            if (_mouseHookId == IntPtr.Zero)
            {
                _mouseProc = MouseHookCallback;
                _mouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
            }
        }
        catch { }
    }

    private void UninstallInputHooks()
    {
        if (_keyboardHookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_keyboardHookId); } catch { }
            _keyboardHookId = IntPtr.Zero;
        }
        if (_mouseHookId != IntPtr.Zero)
        {
            try { UnhookWindowsHookEx(_mouseHookId); } catch { }
            _mouseHookId = IntPtr.Zero;
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !AllowClose)
        {
            // Block ALL keyboard input while locked until Teacher unlocks
            return (IntPtr)1;
        }
        return CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && !AllowClose)
        {
            // Block ALL mouse movement, clicks, and wheel while locked until Teacher unlocks
            return (IntPtr)1;
        }
        return CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string lpModuleName);
}
