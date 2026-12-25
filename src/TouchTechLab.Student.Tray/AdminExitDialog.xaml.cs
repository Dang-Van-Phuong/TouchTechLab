using System.Windows;

namespace TouchTechLab.Student.Tray;

public partial class AdminExitDialog : Window
{
    public string EnteredPassword { get; private set; } = string.Empty;

    public AdminExitDialog()
    {
        InitializeComponent();
        Loaded += (_, _) => PasswordInput.Focus();
    }

    public void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
        PasswordInput.Clear();
        PasswordInput.Focus();
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PasswordInput.Password))
        {
            ShowError("Vui lòng nhập mật khẩu quản trị viên.");
            return;
        }
        EnteredPassword = PasswordInput.Password;
        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
