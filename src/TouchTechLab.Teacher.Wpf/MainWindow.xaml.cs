using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
}
