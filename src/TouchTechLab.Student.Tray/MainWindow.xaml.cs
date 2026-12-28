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
    private bool _tamperProtectionEnabled;
    private bool _allowExit;

    public MainWindow()
    {
        InitializeComponent();
        StudentNameBox.Text = Environment.UserName;
        Loaded += (_, _) => _ = Task.Run(() => ConnectServicePipeLoopAsync(_cts.Token));
        Closed += (_, _) => _cts.Cancel();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_tamperProtectionEnabled && !_allowExit)
        {
            e.Cancel = true;
            PromptAdminExit();
            return;
        }
        base.OnClosing(e);
    }

    private void OnAdminExitClick(object sender, RoutedEventArgs e)
    {
        if (!_tamperProtectionEnabled)
        {
            _allowExit = true;
            Application.Current.Shutdown();
            return;
        }
        PromptAdminExit();
    }

    private void PromptAdminExit()
    {
        var dlg = new AdminExitDialog { Owner = this };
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

                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                while (!ct.IsCancellationRequested && pipe.IsConnected)
                {
                    string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null) break;
                    var msg = JsonSerializer.Deserialize<SessionIpcMessage>(line);
                    if (msg is not null) Dispatcher.Invoke(() => HandleServiceMessage(msg));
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
            case "AdminExitResult":
                using (var doc = JsonDocument.Parse(msg.PayloadJson))
                {
                    bool ok = doc.RootElement.TryGetProperty("Succeeded", out var prop) && prop.GetBoolean();
                    if (ok)
                    {
                        _allowExit = true;
                        Application.Current.Shutdown();
                    }
                    else
                    {
                        NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Sai mật khẩu Quản trị viên — không thể thoát ứng dụng.");
                        MessageBox.Show(this, "Mật khẩu Quản trị viên không đúng.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            case "EmergencyUnlockResult":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Phục hồi khẩn cấp: {msg.PayloadJson}");
                break;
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
