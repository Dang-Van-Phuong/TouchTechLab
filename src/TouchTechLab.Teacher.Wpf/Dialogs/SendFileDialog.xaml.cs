using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class SendFileDialog : Window
{
    public IReadOnlyList<string> SelectedFilePaths { get; private set; } = Array.Empty<string>();
    public string SelectedDestinationKey { get; private set; } = "Desktop";

    public SendFileDialog()
    {
        InitializeComponent();
    }

    private void OnPickFilesClick(object sender, RoutedEventArgs e)
    {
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

    private void OnSendNowClick(object sender, RoutedEventArgs e)
    {
        if (SelectedFilePaths.Count == 0) return;

        SelectedDestinationKey = DestDocumentsRadio.IsChecked == true ? "Documents"
            : DestDriveDRadio.IsChecked == true ? "DriveD"
            : DestSharedRadio.IsChecked == true ? "Shared"
            : "Desktop";

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
