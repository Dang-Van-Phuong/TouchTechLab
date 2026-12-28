using System.Windows;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class CreateFolderDialog : Window
{
    public string FolderName { get; private set; } = "BaiTap_Chung";
    public string LocationKey { get; private set; } = "Desktop";

    public CreateFolderDialog(string targetSummary, string defaultFolderName = "BaiTap_Chung")
    {
        InitializeComponent();
        TargetSummaryText.Text = targetSummary;
        if (!string.IsNullOrWhiteSpace(defaultFolderName))
        {
            FolderNameBox.Text = defaultFolderName;
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        string name = (FolderNameBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            System.Windows.MessageBox.Show(this, "Vui lòng nhập tên thư mục.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        FolderName = name;
        LocationKey = LocDocumentsRadio.IsChecked == true ? "Documents"
            : LocDriveDRadio.IsChecked == true ? "DriveD"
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
