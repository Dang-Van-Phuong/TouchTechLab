using System.Windows;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string message, string confirmLabel = "Xác nhận", bool isDanger = false)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;
        if (isDanger && TryFindResource("DangerButtonStyle") is Style dangerStyle)
        {
            ConfirmButton.Style = dangerStyle;
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
