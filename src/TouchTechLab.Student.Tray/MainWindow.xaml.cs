using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Windows;
using TouchTechLab.Core.Models;
using TouchTechLab.Windows;

namespace TouchTechLab.Student.Tray;

public partial class MainWindow : Window
{
    private readonly CancellationTokenSource _cts = new();
    private NamedPipeClientStream? _pipe;
    private LockOverlayWindow? _lockOverlay;

    public MainWindow()
    {
        InitializeComponent();
        StudentNameBox.Text = Environment.UserName;
        Loaded += (_, _) => _ = Task.Run(() => ConnectServicePipeLoopAsync(_cts.Token));
        Closed += (_, _) => _cts.Cancel();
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

                Dispatcher.Invoke(() => StatusText.Text = "Trạng thái: Đang được giám sát & kết nối với TouchTech Lab Service");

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
                Dispatcher.Invoke(() => StatusText.Text = "Trạng thái: Đang chờ kết nối lại TouchTech Lab Service...");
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
            case "Notification":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Thông báo: {msg.PayloadJson}");
                break;
            case "ChatMessage":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Tin nhắn: {msg.PayloadJson}");
                break;
            case "EmergencyUnlockResult":
                NotificationList.Items.Insert(0, $"[{DateTime.Now:HH:mm}] Phục hồi khẩn cấp: {msg.PayloadJson}");
                break;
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
