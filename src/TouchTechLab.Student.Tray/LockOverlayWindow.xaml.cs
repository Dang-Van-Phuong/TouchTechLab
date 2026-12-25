using System.ComponentModel;
using System.Windows;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Student.Tray;

public partial class LockOverlayWindow : Window
{
    private readonly Func<string, string, Task> _onRecoverySubmit;
    private string _nonce;

    public bool AllowClose { get; set; }

    public LockOverlayWindow(Func<string, string, Task> onRecoverySubmit)
    {
        InitializeComponent();
        _onRecoverySubmit = onRecoverySubmit;
        _nonce = EmergencyRecoveryService.GenerateChallengeNonce();
        ChallengeText.Text = $"Chuỗi thử thách (Challenge): {_nonce}";
    }

    public void UpdateState(PersistentLockState state)
    {
        LockMessageText.Text = state.IsScreenBlanked
            ? "Màn hình đã được giáo viên tạm làm đen."
            : (string.IsNullOrWhiteSpace(state.LockMessage)
                ? "Màn hình đã được giáo viên khóa."
                : state.LockMessage);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Strictly prevent student from closing lock overlay via Alt+F4; only teacher or verified admin recovery unlocks!
        if (!AllowClose)
        {
            e.Cancel = true;
        }
        base.OnClosing(e);
    }

    private async void OnSubmitRecoveryClick(object sender, RoutedEventArgs e)
    {
        string code = RecoveryCodeBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(code)) return;
        await _onRecoverySubmit(_nonce, code);
        RecoveryCodeBox.Clear();
    }
}
