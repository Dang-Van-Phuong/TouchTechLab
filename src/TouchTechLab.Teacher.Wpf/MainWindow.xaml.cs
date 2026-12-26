using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using TouchTechLab.Teacher.ViewModels;
using TouchTechLab.Teacher.Wpf.Dialogs;

namespace TouchTechLab.Teacher.Wpf;

public partial class MainWindow : Window
{
    private readonly TeacherMainViewModel _viewModel;

    public MainWindow(TeacherMainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        _viewModel.TeacherUpdaterScriptReady += scriptPath =>
        {
            Dispatcher.Invoke(() =>
            {
                var dlg = new ConfirmDialog(
                    "Sẵn sàng cập nhật TouchTech Lab",
                    "Bản cập nhật mới đã được tải và xác thực SHA-256. Ứng dụng sẽ đóng tạm thời để cập nhật và tự mở lại (giữ nguyên toàn bộ dữ liệu).",
                    "Cập nhật ngay",
                    isDanger: false) { Owner = this };
                if (dlg.ShowDialog() == true)
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "cmd.exe",
                        Arguments = $"/c \"\"{scriptPath}\"\"",
                        UseShellExecute = true,
                        WindowStyle = ProcessWindowStyle.Hidden
                    });
                    Application.Current.Shutdown();
                }
            });
        };
        Loaded += (_, _) =>
        {
            if (_viewModel.AutoCheckUpdatesOnStartup)
            {
                _viewModel.CheckForUpdatesCommand.Execute(null);
            }
        };
    }

    private void OnOverflowMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is not null)
        {
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.IsOpen = true;
        }
    }

    private void OnOpenUpdatesClick(object sender, RoutedEventArgs e)
    {
        _viewModel.NavigateCommand.Execute(TouchTechLab.Core.Enums.NavigationSection.Updates);
        _viewModel.CheckForUpdatesCommand.Execute(null);
    }

    private void OnMachineCardClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is StudentMachineItemViewModel machine)
        {
            _viewModel.InspectMachineCommand.Execute(machine);
        }
    }

    private void OnTableDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedMachine is not null)
        {
            _viewModel.InspectMachineCommand.Execute(_viewModel.SelectedMachine);
        }
    }

    private void OnBrowseWallpaperClick(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Chọn hình nền (JPG, JPEG, PNG)",
            Filter = "Hình ảnh (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png"
        };
        if (ofd.ShowDialog(this) == true)
        {
            _viewModel.SelectedWallpaperPath = ofd.FileName;
        }
    }

    private void OnBrowseSendFileClick(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Chọn tệp bất kỳ để gửi tới máy học sinh",
            Filter = "Tất cả tệp (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) == true)
        {
            _viewModel.SendFilePath = ofd.FileName;
        }
    }

    private void OnApplyTamperProtectionClick(object sender, RoutedEventArgs e)
    {
        string pwd = AdminTamperPasswordBox.Password;
        AdminTamperPasswordBox.Clear();
        _viewModel.ApplyTamperProtectionCommand.Execute(pwd);
    }

    private void OnConfirmedRestartClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận khởi động lại",
            "Bạn có chắc chắn muốn khởi động lại các máy học sinh đã chọn?",
            "Khởi động lại",
            isDanger: false) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.PowerActionCommand.Execute("Restart");
        }
    }

    private void OnConfirmedShutdownClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận tắt máy đã chọn",
            "Bạn có chắc chắn muốn tắt nguồn các máy học sinh đã chọn? Dữ liệu chưa lưu có thể bị mất.",
            "Tắt máy đã chọn",
            isDanger: true) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.ShutdownSelectedMachinesCommand.Execute(null);
        }
    }

    private void OnConfirmedShutdownAllClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận tắt TẤT CẢ máy",
            "Bạn có chắc chắn muốn tắt nguồn toàn bộ máy học sinh trong phòng?",
            "Tắt tất cả",
            isDanger: true) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.ShutdownAllMachinesCommand.Execute(null);
        }
    }

    private void OnConfirmedRestartAllClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận khởi động lại TẤT CẢ máy",
            "Bạn có chắc chắn muốn khởi động lại (Reset) toàn bộ máy học sinh trong phòng?",
            "Khởi động lại tất cả",
            isDanger: false) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.RestartAllMachinesCommand.Execute(null);
        }
    }

    private void OnConfirmedDriveFreezeClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận bật Đóng băng ổ đĩa",
            "Mọi dữ liệu thay đổi ngoài thư mục loại trừ sẽ tự động quay về trạng thái ban đầu sau khi khởi động lại máy.",
            "Áp dụng đóng băng",
            isDanger: false) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.ApplyDriveFreezeCommand.Execute(null);
        }
    }

    private void OnExportExamPdfClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string outDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TouchTechLab", "ExamPapers");
            System.IO.Directory.CreateDirectory(outDir);
            string filePath = System.IO.Path.Combine(outDir, $"DeThi_{DateTime.Now:yyyyMMdd_HHmmss}.html");
            System.IO.File.WriteAllText(filePath, _viewModel.BuildExamPaperHtml(), System.Text.Encoding.UTF8);

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = filePath,
                UseShellExecute = true
            });
            _viewModel.StatusBanner = $"Đã xuất đề thi chuẩn A4 ({System.IO.Path.GetFileName(filePath)}). Bấm 'In / Lưu thành file PDF' để lưu PDF.";
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Không thể xuất đề thi: {ex.Message}", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
