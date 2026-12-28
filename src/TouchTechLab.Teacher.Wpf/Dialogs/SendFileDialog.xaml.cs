using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class SendFileDialog : Window
{
    private readonly Func<IReadOnlyList<string>, string, Action<int, string>, Task>? _sendAsync;
    private bool _isSending;

    public IReadOnlyList<string> SelectedFilePaths { get; private set; } = Array.Empty<string>();
    public string SelectedDestinationKey { get; private set; } = "Desktop";

    public SendFileDialog(Func<IReadOnlyList<string>, string, Action<int, string>, Task>? sendAsync = null)
    {
        InitializeComponent();
        _sendAsync = sendAsync;
    }

    private void OnPickFilesClick(object sender, RoutedEventArgs e)
    {
        if (_isSending) return;
        var ofd = new OpenFileDialog
        {
            Title = "Chọn tệp để gửi xuống máy Học sinh",
            Filter = "Tất cả tệp (*.*)|*.*",
            Multiselect = true
        };
        if (ofd.ShowDialog(this) == true && ofd.FileNames.Length > 0)
        {
            SelectedFilePaths = ofd.FileNames;
            SelectedFilesBox.Text = ofd.FileNames.Length == 1
                ? Path.GetFileName(ofd.FileNames[0])
                : $"{ofd.FileNames.Length} tệp: {string.Join(", ", ofd.FileNames.Select(Path.GetFileName))}";
            FileCountHint.Text = $"Đã chọn {ofd.FileNames.Length} tệp sẵn sàng gửi.";
            SendNowButton.IsEnabled = true;
        }
    }

    private async void OnSendNowClick(object sender, RoutedEventArgs e)
    {
        if (_isSending || SelectedFilePaths.Count == 0) return;

        SelectedDestinationKey = DestDocumentsRadio.IsChecked == true ? "Documents"
            : DestDriveDRadio.IsChecked == true ? "DriveD"
            : DestSharedRadio.IsChecked == true ? "Shared"
            : "Desktop";

        if (_sendAsync is null)
        {
            DialogResult = true;
            Close();
            return;
        }

        _isSending = true;
        SendNowButton.IsEnabled = false;
        PickFilesButton.IsEnabled = false;
        CancelButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        TransferProgressBar.Value = 0;
        ProgressPercentText.Text = "0%";
        ProgressStatusText.Text = "Đang bắt đầu truyền tệp...";

        try
        {
            await _sendAsync(SelectedFilePaths, SelectedDestinationKey, (pct, msg) =>
            {
                Dispatcher.Invoke(() =>
                {
                    TransferProgressBar.Value = Math.Clamp(pct, 0, 100);
                    ProgressPercentText.Text = $"{Math.Clamp(pct, 0, 100)}%";
                    ProgressStatusText.Text = msg;
                });
            });

            TransferProgressBar.Value = 100;
            ProgressPercentText.Text = "100%";
            CancelButton.Content = "Hoàn tất";
            CancelButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ProgressStatusText.Text = $"Lỗi gửi tệp: {ex.Message}";
            SendNowButton.IsEnabled = true;
            PickFilesButton.IsEnabled = true;
            CancelButton.IsEnabled = true;
        }
        finally
        {
            _isSending = false;
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        if (_isSending) return;
        DialogResult = true;
        Close();
    }
}
