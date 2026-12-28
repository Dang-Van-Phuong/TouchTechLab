using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Windows;

namespace TouchTechLab.Student.Tray;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeClientStream? _pipe;
    private LockOverlayWindow? _lockOverlay;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private bool _tamperProtectionEnabled;
    private bool _allowExit;

    public MainWindow()
    {
        InitializeComponent();
        StudentNameBox.Text = Environment.MachineName;
        ShowInTaskbar = false;
        Visibility = Visibility.Hidden;

        InitSystemTrayIcon();
        Loaded += (_, _) => _ = Task.Run(() => ConnectServicePipeLoopAsync(_cts.Token));
        Closed += (_, _) =>
        {
            _cts.Cancel();
            if (_trayIcon is not null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
        };
    }

    private void InitSystemTrayIcon()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Shield,
            Visible = true,
            Text = "TouchTech Lab — Máy học sinh (Giữ Shift + nhấp đúp để mở)"
        };
        _trayIcon.DoubleClick += (_, _) =>
        {
            // Chỉ mở cửa sổ khi giữ phím Shift + nhấp chuột 2 lần
            bool shiftHeld = (System.Windows.Forms.Control.ModifierKeys & System.Windows.Forms.Keys.Shift) == System.Windows.Forms.Keys.Shift;
            if (!shiftHeld) return;

            Dispatcher.Invoke(() =>
            {
                if (_tamperProtectionEnabled)
                {
                    var dlg = new AdminExitDialog();
                    if (dlg.ShowDialog() == true)
                    {
                        _ = SendToServiceAsync("AdminOpenAttempt", new { Password = dlg.EnteredPassword });
                    }
                }
                else
                {
                    RevealWindow();
                }
            });
        };
    }

    private void RevealWindow()
    {
        ShowInTaskbar = true;
        Visibility = Visibility.Visible;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowExit)
        {
            // Bấm X sẽ thu gọn ẩn xuống khay hệ thống thay vì thoát app
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
            return;
        }
        base.OnClosing(e);
    }

    private void OnAdminExitClick(object sender, RoutedEventArgs e)
    {
        if (!_tamperProtectionEnabled)
        {
            _allowExit = true;
            System.Windows.Application.Current.Shutdown();
            return;
        }
        PromptAdminExit();
    }

    private void PromptAdminExit()
    {
        var dlg = new AdminExitDialog { Owner = IsVisible ? this : null };
        if (dlg.ShowDialog() == true)
        {
            _ = SendToServiceAsync("AdminExitAttempt", new { Password = dlg.EnteredPassword });
        }
    }

    private async Task ConnectServicePipeLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", StudentSessionIpcServer.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
                await pipe.ConnectAsync(3000, ct).ConfigureAwait(false);
                _pipe = pipe;

                Dispatcher.Invoke(() => StatusText.Text = "Đang giám sát");
                await SendToServiceAsync("RequestInitialState", new { }).ConfigureAwait(false);

                using var pipeSessionCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                _ = Task.Run(() => RunSession1ScreenCaptureLoopAsync(pipeSessionCts.Token), pipeSessionCts.Token);

                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                try
                {
                    while (!ct.IsCancellationRequested && pipe.IsConnected)
                    {
                        string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                        if (line is null) break;
                        var msg = JsonSerializer.Deserialize<SessionIpcMessage>(line);
                        if (msg is not null) Dispatcher.Invoke(() => HandleServiceMessage(msg));
                    }
                }
                finally
                {
                    pipeSessionCts.Cancel();
                }
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                Dispatcher.Invoke(() => StatusText.Text = "Đang chờ kết nối lại...");
                try { await Task.Delay(2000, ct).ConfigureAwait(false); } catch { break; }
            }
            finally
            {
                _pipe = null;
            }
        }
    }

    private void HandleServiceMessage(SessionIpcMessage msg)
    {
        switch (msg.Type)
        {
            case "LockState":
                var state = JsonSerializer.Deserialize<PersistentLockState>(msg.PayloadJson);
                if (state is not null) ApplyLockOverlay(state);
                break;
            case "DriveFreezeState":
                var df = JsonSerializer.Deserialize<DriveFreezePolicy>(msg.PayloadJson);
                if (df is not null)
                {
                    bool active = df.Mode != DriveFreezeMode.None && !df.ThawForMaintenance;
                    FreezeBadge.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                    FreezeBadgeText.Text = df.Mode switch
                    {
                        DriveFreezeMode.FreezeC => "Đóng băng ổ C:",
                        DriveFreezeMode.FreezeD => "Đóng băng ổ D:",
                        DriveFreezeMode.FreezeBothCAndD => "Đóng băng ổ C: & D:",
                        _ => "Xả băng"
                    };
                }
                break;
            case "TamperProtectionState":
                using (var doc = JsonDocument.Parse(msg.PayloadJson))
                {
                    _tamperProtectionEnabled = doc.RootElement.TryGetProperty("Enabled", out var prop) && prop.GetBoolean();
                    TamperBadge.Visibility = _tamperProtectionEnabled ? Visibility.Visible : Visibility.Collapsed;
                }
                break;
            case "AdminOpenResult":
                using (var doc = JsonDocument.Parse(msg.PayloadJson))
                {
                    bool ok = doc.RootElement.TryGetProperty("Succeeded", out var prop) && prop.GetBoolean();
                    if (ok)
                    {
                        RevealWindow();
                    }
                    else
                    {
                        System.Windows.MessageBox.Show("Mật khẩu Quản trị viên không đúng.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                break;
            case "AdminExitResult":
                using (var doc = JsonDocument.Parse(msg.PayloadJson))
                {
                    bool ok = doc.RootElement.TryGetProperty("Succeeded", out var prop) && prop.GetBoolean();
                    if (ok)
                    {
                        _allowExit = true;
                        System.Windows.Application.Current.Shutdown();
                    }
                    else
                    {
                        NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Sai mật khẩu Quản trị viên — không thể thoát ứng dụng.");
                        System.Windows.MessageBox.Show(this, "Mật khẩu Quản trị viên không đúng.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                break;
            case "ConnectionState":
                using (var doc = JsonDocument.Parse(msg.PayloadJson))
                {
                    bool connected = doc.RootElement.TryGetProperty("Connected", out var cProp) && cProp.GetBoolean();
                    string room = doc.RootElement.TryGetProperty("Server", out var sProp) ? (sProp.GetString() ?? "") : "";
                    string detail = doc.RootElement.TryGetProperty("Detail", out var dProp) ? (dProp.GetString() ?? "") : "";
                    StatusText.Text = connected ? "Đã kết nối Giáo viên" : "Đang chờ kết nối lại...";
                    ConnectionDetailText.Text = connected
                        ? $"Phòng: {room} — Đang hoạt động bình thường"
                        : (string.IsNullOrWhiteSpace(detail) ? $"Phòng: {room} — Đang tìm máy Giáo viên trên mạng LAN..." : detail);
                }
                break;
            case "Notification":
                try
                {
                    using var doc = JsonDocument.Parse(msg.PayloadJson);
                    string title = doc.RootElement.TryGetProperty("Title", out var tProp) ? (tProp.GetString() ?? "") : "";
                    string body = doc.RootElement.TryGetProperty("Message", out var mProp) ? (mProp.GetString() ?? "") : msg.PayloadJson;
                    if (title == "__TTL_TOOLBAR__")
                    {
                        ApplyStudentToolbarCommand(body);
                        break;
                    }
                    if (title == "__TTL_INPUT_LOCK__")
                    {
                        SetRemoteControlInputLock(body.Equals("ON", StringComparison.OrdinalIgnoreCase));
                        break;
                    }
                    NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] {title}: {body}");
                }
                catch
                {
                    NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Thông báo: {msg.PayloadJson}");
                }
                break;
            case "ChatMessage":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Tin nhắn: {msg.PayloadJson}");
                break;
            case "BroadcastStart":
                try
                {
                    using var doc = JsonDocument.Parse(msg.PayloadJson);
                    string title = doc.RootElement.TryGetProperty("SourceTitle", out var stp)
                        ? (stp.GetString() ?? "Trình chiếu từ Giáo viên")
                        : (doc.RootElement.TryGetProperty("Title", out var tp)
                            ? (tp.GetString() ?? "Trình chiếu từ Giáo viên")
                            : "Trình chiếu từ Giáo viên");
                    _broadcastViewer ??= new BroadcastViewerWindow();
                    _broadcastViewer.SetTitleText(title);
                    if (!_broadcastViewer.IsVisible) _broadcastViewer.Show();
                    _broadcastViewer.Topmost = true;
                    _broadcastViewer.Activate();
                }
                catch { }
                break;
            case "BroadcastFrame":
                try
                {
                    var frameDto = JsonSerializer.Deserialize<TouchTechLab.Protocol.BroadcastFrameDto>(msg.PayloadJson);
                    if (frameDto is not null && !string.IsNullOrEmpty(frameDto.ImageBase64))
                    {
                        _broadcastViewer ??= new BroadcastViewerWindow();
                        if (!_broadcastViewer.IsVisible) _broadcastViewer.Show();
                        _broadcastViewer.UpdateFrame(Convert.FromBase64String(frameDto.ImageBase64));
                    }
                }
                catch { }
                break;
            case "BroadcastStop":
                if (_broadcastViewer is not null)
                {
                    _broadcastViewer.AllowClose = true;
                    _broadcastViewer.Close();
                    _broadcastViewer = null;
                }
                break;
            case "ApplyWallpaper":
                try
                {
                    using var doc = JsonDocument.Parse(msg.PayloadJson);
                    string path = doc.RootElement.TryGetProperty("Path", out var pProp) ? (pProp.GetString() ?? "") : "";
                    int fitInt = doc.RootElement.TryGetProperty("FitStyle", out var fProp) ? fProp.GetInt32() : 0;
                    ApplyWallpaperInSession1(path, (WallpaperFitStyle)fitInt);
                }
                catch { }
                break;
            case "StreamConfig":
                try
                {
                    var cfg = JsonSerializer.Deserialize<TouchTechLab.Protocol.ScreenStreamConfigDto>(msg.PayloadJson);
                    if (cfg is not null)
                    {
                        _captureDisplayIndex = cfg.DisplayIndex;
                        _captureMaxWidth = Math.Clamp(cfg.MaxWidth, 240, 3840);
                        _captureMaxHeight = Math.Clamp(cfg.MaxHeight, 135, 2160);
                        _captureQuality = Math.Clamp(cfg.JpegQuality, 35, 95);
                        _captureIntervalMs = Math.Clamp((int)(1000.0 / Math.Max(0.5, cfg.TargetFps)), 30, 2000);
                    }
                }
                catch { }
                break;
            case "RemoteInput":
                try
                {
                    var evt = JsonSerializer.Deserialize<TouchTechLab.Protocol.RemoteInputEventDto>(msg.PayloadJson);
                    if (evt is not null) ExecuteSession1Input(evt);
                }
                catch { }
                break;
            case "EmergencyUnlockResult":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Phục hồi khẩn cấp: {msg.PayloadJson}");
                break;
        }
    }

    private volatile int _captureDisplayIndex;
    private volatile int _captureMaxWidth = 480;
    private volatile int _captureMaxHeight = 270;
    private volatile int _captureQuality = 72;
    private volatile int _captureIntervalMs = 350;

    private BroadcastViewerWindow? _broadcastViewer;

    // ==================== CONTROL MODE: INPUT-ONLY HOOK (CHẶN HS, CHO PHÉP GV THAO TÁC) ====================
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const uint LLKHF_INJECTED = 0x00000010;
    private const uint LLMHF_INJECTED = 0x00000001;

    private delegate IntPtr LowLevelHookProc(int nCode, IntPtr wParam, IntPtr lParam);
    private LowLevelHookProc? _ctrlKbdProc;
    private LowLevelHookProc? _ctrlMouseProc;
    private IntPtr _ctrlKbdHookId = IntPtr.Zero;
    private IntPtr _ctrlMouseHookId = IntPtr.Zero;

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int ptX;
        public int ptY;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelHookProc lpfn, IntPtr hMod, uint dwThreadId);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Auto, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    private void SetRemoteControlInputLock(bool enabled)
    {
        if (enabled)
        {
            IntPtr hMod = GetModuleHandle(null);
            if (_ctrlKbdHookId == IntPtr.Zero)
            {
                _ctrlKbdProc = ControlKeyboardHookCallback;
                _ctrlKbdHookId = SetWindowsHookEx(WH_KEYBOARD_LL, _ctrlKbdProc, hMod, 0);
            }
            if (_ctrlMouseHookId == IntPtr.Zero)
            {
                _ctrlMouseProc = ControlMouseHookCallback;
                _ctrlMouseHookId = SetWindowsHookEx(WH_MOUSE_LL, _ctrlMouseProc, hMod, 0);
            }
        }
        else
        {
            if (_ctrlKbdHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_ctrlKbdHookId);
                _ctrlKbdHookId = IntPtr.Zero;
            }
            if (_ctrlMouseHookId != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_ctrlMouseHookId);
                _ctrlMouseHookId = IntPtr.Zero;
            }
        }
    }

    private IntPtr ControlKeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = System.Runtime.InteropServices.Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            // Cho phép phím mô phỏng từ Giáo viên (LLKHF_INJECTED), chặn toàn bộ phím vật lý của Học sinh
            if ((info.flags & LLKHF_INJECTED) == 0)
            {
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_ctrlKbdHookId, nCode, wParam, lParam);
    }

    private IntPtr ControlMouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = System.Runtime.InteropServices.Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            // Cho phép chuột mô phỏng từ Giáo viên (LLMHF_INJECTED), chặn toàn bộ chuột vật lý của Học sinh
            if ((info.flags & LLMHF_INJECTED) == 0)
            {
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(_ctrlMouseHookId, nCode, wParam, lParam);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool SystemParametersInfo(int uAction, int uParam, string lpvParam, int fuWinIni);

    private static void ApplyWallpaperInSession1(string imagePath, WallpaperFitStyle fit)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath)) return;
        try
        {
            // Chuyển đổi sang BMP trong LocalAppData của người dùng hiện tại để Windows 10/11 luôn áp dụng thành công kể cả ảnh PNG
            string localDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TouchTechLab", "Wallpaper");
            Directory.CreateDirectory(localDir);
            string bmpPath = Path.Combine(localDir, "active_wallpaper.bmp");
            using (var img = System.Drawing.Image.FromFile(imagePath))
            {
                img.Save(bmpPath, System.Drawing.Imaging.ImageFormat.Bmp);
            }

            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop", writable: true);
            if (key is not null)
            {
                var (wpStyle, tile) = fit switch
                {
                    WallpaperFitStyle.Fill => ("10", "0"),
                    WallpaperFitStyle.Fit => ("6", "0"),
                    WallpaperFitStyle.Stretch => ("2", "0"),
                    WallpaperFitStyle.Center => ("0", "0"),
                    WallpaperFitStyle.Tile => ("0", "1"),
                    _ => ("10", "0")
                };
                key.SetValue("Wallpaper", bmpPath);
                key.SetValue("WallpaperStyle", wpStyle);
                key.SetValue("TileWallpaper", tile);
            }
            SystemParametersInfo(0x0014, 0, bmpPath, 0x01 | 0x02);
        }
        catch { }
    }

    private readonly WindowsScreenCapturer _session1Capturer = new();
    private readonly WindowsInputInjector _session1Injector = new();

    private void ExecuteSession1Input(TouchTechLab.Protocol.RemoteInputEventDto evt)
    {
        switch (evt.EventType)
        {
            case "MouseMove":
                _session1Injector.MoveMouseNormalized(evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseDown":
                _session1Injector.MouseButton(evt.MouseButton ?? "Left", true, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseUp":
                _session1Injector.MouseButton(evt.MouseButton ?? "Left", false, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "MouseWheel":
                _session1Injector.MouseWheel(evt.WheelDelta, evt.NormalizedX, evt.NormalizedY, evt.DisplayIndex);
                break;
            case "KeyDown":
                _session1Injector.KeyEvent(evt.VirtualKeyCode, true, evt.IsExtendedKey);
                break;
            case "KeyUp":
                _session1Injector.KeyEvent(evt.VirtualKeyCode, false, evt.IsExtendedKey);
                break;
        }
    }

    private async Task RunSession1ScreenCaptureLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (_pipe is { IsConnected: true })
                {
                    // Dual-Stream động (NetSupport-class): Thumbnail nhẹ cho lưới 55+ máy, Full HD 30 FPS khi GV mở xem/điều khiển
                    var frame = _session1Capturer.CaptureDisplayIfChanged(
                        _captureDisplayIndex, _captureMaxWidth, _captureMaxHeight, _captureQuality);
                    if (frame is not null && frame.ImageBytes.Length > 0)
                    {
                        await SendToServiceAsync("ScreenFrame", new
                        {
                            frame.DisplayIndex,
                            frame.SourceWidth,
                            frame.SourceHeight,
                            frame.EncodedWidth,
                            frame.EncodedHeight,
                            ImageBase64 = Convert.ToBase64String(frame.ImageBytes)
                        }).ConfigureAwait(false);
                    }
                }
                await Task.Delay(_captureIntervalMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { await Task.Delay(300, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private StudentToolbarWindow? _studentToolbar;

    private void ApplyStudentToolbarCommand(string payload)
    {
        if (payload.StartsWith("SHOW", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = payload.Split('|');
            string lesson = parts.Length > 1 ? parts[1] : "TouchTech Lab";
            string timer = parts.Length > 2 ? parts[2] : "";
            _studentToolbar ??= new StudentToolbarWindow(
                () => _ = SendToServiceAsync("HelpRequest", new { StudentName = StudentNameBox.Text, Message = "Cần giáo viên hỗ trợ (từ Toolbar)" }),
                () => { Show(); Activate(); });
            _studentToolbar.UpdateLessonInfo(lesson, timer);
            if (!_studentToolbar.IsVisible) _studentToolbar.Show();
        }
        else if (_studentToolbar is not null)
        {
            _studentToolbar.Close();
            _studentToolbar = null;
        }
    }

    private void ApplyLockOverlay(PersistentLockState state)
    {
        if (state.IsInputLocked || state.IsScreenBlanked)
        {
            _lockOverlay ??= new LockOverlayWindow(SendEmergencyUnlockAttemptAsync);
            _lockOverlay.UpdateState(state);
            if (!_lockOverlay.IsVisible) _lockOverlay.Show();
        }
        else if (_lockOverlay is not null)
        {
            _lockOverlay.AllowClose = true;
            _lockOverlay.Close();
            _lockOverlay = null;
        }
    }

    private async Task SendEmergencyUnlockAttemptAsync(string nonce, string code)
    {
        await SendToServiceAsync("EmergencyUnlockAttempt", new { Nonce = nonce, Code = code }).ConfigureAwait(false);
    }

    private async void OnSendHelpClick(object sender, RoutedEventArgs e)
    {
        string text = string.IsNullOrWhiteSpace(MessageBoxInput.Text) ? "Em cần giáo viên hỗ trợ." : MessageBoxInput.Text.Trim();
        await SendToServiceAsync("HelpRequest", new { StudentName = StudentNameBox.Text.Trim(), Message = text });
        NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Đã gửi yêu cầu trợ giúp tới giáo viên.");
        MessageBoxInput.Clear();
    }

    private async void OnSendChatClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(MessageBoxInput.Text)) return;
        await SendToServiceAsync("ChatSend", new { StudentName = StudentNameBox.Text.Trim(), Content = MessageBoxInput.Text.Trim() });
        NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Bạn: {MessageBoxInput.Text.Trim()}");
        MessageBoxInput.Clear();
    }

    private async Task SendToServiceAsync<T>(string type, T payload)
    {
        var pipe = _pipe;
        if (pipe is null || !pipe.IsConnected) return;
        string line = JsonSerializer.Serialize(new SessionIpcMessage(type, JsonSerializer.Serialize(payload))) + "\n";
        byte[] bytes = Encoding.UTF8.GetBytes(line);
        try
        {
            await pipe.WriteAsync(bytes).ConfigureAwait(false);
            await pipe.FlushAsync().ConfigureAwait(false);
        }
        catch { }
    }
}
