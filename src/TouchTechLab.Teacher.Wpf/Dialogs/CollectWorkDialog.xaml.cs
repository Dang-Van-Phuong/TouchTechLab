using System.Windows;
using System.Windows.Controls;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class CollectWorkDialog : Window
{
    private readonly string _lastCreatedFolder;

    public string SourceDirectory { get; private set; } = @"%USERPROFILE%\Desktop";
    public string SearchPattern { get; private set; } = "*";

    public CollectWorkDialog(string targetSummary, string lastCreatedFolder)
    {
        InitializeComponent();
        TargetSummaryText.Text = targetSummary;
        _lastCreatedFolder = string.IsNullOrWhiteSpace(lastCreatedFolder)
            ? @"D:\TouchTechLab_Shared\BaiTap_Chung"
            : lastCreatedFolder;
        SourceFolderBox.Text = _lastCreatedFolder;
    }

    private void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (PrefixPanel is null) return;
        PrefixPanel.Visibility = ModePrefixRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnQuickSourceClick(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string path)
        {
            SourceFolderBox.Text = path;
        }
    }

    private void OnQuickLastFolderClick(object sender, RoutedEventArgs e)
    {
        SourceFolderBox.Text = _lastCreatedFolder;
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        string dir = (SourceFolderBox.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(dir))
        {
            System.Windows.MessageBox.Show(this, "Vui lòng nhập thư mục nguồn trên máy học sinh.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SourceDirectory = dir;
        if (ModePrefixRadio.IsChecked == true)
        {
            string prefix = (FilePrefixBox.Text ?? string.Empty).Trim();
            SearchPattern = string.IsNullOrWhiteSpace(prefix) ? "*" : $"*{prefix}*";
        }
        else
        {
            SearchPattern = "*";
        }

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
