using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TouchTechLab.Protocol;
using TouchTechLab.Teacher.ViewModels;

namespace TouchTechLab.Teacher.Wpf;

public enum ClientViewMode
{
    Watch,
    Share,
    Control
}

public partial class ClientViewWindow : Window
{
    private readonly StudentMachineItemViewModel _machine;
    private readonly TeacherMainViewModel _viewModel;
    private ClientViewMode _mode = ClientViewMode.Share;
    private bool _scaleToFit = true;
    private bool _isFullScreen;
    private DateTime _lastMoveSentUtc = DateTime.MinValue;

    public ClientViewWindow(StudentMachineItemViewModel machine, TeacherMainViewModel viewModel)
    {
        InitializeComponent();
        _machine = machine;
        _viewModel = viewModel;
        DataContext = machine;
        Title = $"TouchTech Lab — {machine.MachineName} (Client View — Full HD)";
        _machine.IsRemoteControlled = true;
        ActiveModeBadge.Text = "Chế độ: Share (Cùng điều khiển)";
        Closed += (_, _) =>
        {
            if (_mode == ClientViewMode.Control)
            {
                _ = SendInputLockAsync(false);
            }
            _machine.IsRemoteControlled = false;
        };
    }

    private async Task SendInputLockAsync(bool lockStudentInput)
    {
        if (_viewModel.CurrentSession is null) return;
        try
        {
            await _viewModel.Server.SendNotificationAsync(
                _viewModel.CurrentSession,
                new[] { _machine.DeviceId },
                "__TTL_INPUT_LOCK__",
                lockStudentInput ? "ON" : "OFF");
        }
        catch { }
    }

    private void OnViewModeMenuClick(object sender, RoutedEventArgs e)
    {
        if (ViewModeButton.ContextMenu is { } menu)
        {
            menu.PlacementTarget = ViewModeButton;
            menu.IsOpen = true;
        }
    }

    private async void OnSetWatchModeClick(object sender, RoutedEventArgs e)
    {
        if (_mode == ClientViewMode.Control)
        {
            await SendInputLockAsync(false);
        }
        _mode = ClientViewMode.Watch;
        _machine.IsRemoteControlled = false;
        ActiveModeBadge.Text = "Chế độ: Watch (Chỉ xem)";
    }

    private async void OnSetShareModeClick(object sender, RoutedEventArgs e)
    {
        if (_mode == ClientViewMode.Control)
        {
            await SendInputLockAsync(false);
        }
        _mode = ClientViewMode.Share;
        _machine.IsRemoteControlled = true;
        ActiveModeBadge.Text = "Chế độ: Share (Cùng điều khiển)";
    }

    private async void OnSetControlModeClick(object sender, RoutedEventArgs e)
    {
        _mode = ClientViewMode.Control;
        _machine.IsRemoteControlled = true;
        ActiveModeBadge.Text = "Chế độ: Control (GV toàn quyền • HS chỉ xem)";
        await SendInputLockAsync(true);
    }

    private void OnToggleScaleToFitClick(object sender, RoutedEventArgs e)
    {
        _scaleToFit = !_scaleToFit;
        LiveScreenImage.Stretch = _scaleToFit ? Stretch.Uniform : Stretch.None;
    }

    private void OnToggleFullScreenClick(object sender, RoutedEventArgs e)
    {
        _isFullScreen = !_isFullScreen;
        WindowStyle = _isFullScreen ? WindowStyle.None : WindowStyle.SingleBorderWindow;
        WindowState = _isFullScreen ? WindowState.Maximized : WindowState.Normal;
    }

    private void OnScreenshotClick(object sender, RoutedEventArgs e)
    {
        _viewModel.ScreenshotSingleMachineCommand.Execute(_machine);
    }

    private async void OnQuickMessageClick(object sender, RoutedEventArgs e)
    {
        if (_viewModel.CurrentSession is null) return;
        await _viewModel.Server.SendNotificationAsync(_viewModel.CurrentSession, new[] { _machine.DeviceId }, "Thông báo từ Giáo viên", "Giáo viên đang hỗ trợ máy của em.");
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    private bool CanSendInput => _mode is ClientViewMode.Share or ClientViewMode.Control && _viewModel.CurrentSession is not null;

    private (double nx, double ny) GetNormalizedPoint(MouseEventArgs e)
    {
        var pos = e.GetPosition(ScreenHostGrid);
        double w = Math.Max(1, ScreenHostGrid.ActualWidth);
        double h = Math.Max(1, ScreenHostGrid.ActualHeight);
        return (Math.Clamp(pos.X / w, 0, 1), Math.Clamp(pos.Y / h, 0, 1));
    }

    private async void OnScreenMouseMove(object sender, MouseEventArgs e)
    {
        if (!CanSendInput) return;
        if ((DateTime.UtcNow - _lastMoveSentUtc).TotalMilliseconds < 35) return;
        _lastMoveSentUtc = DateTime.UtcNow;
        var (nx, ny) = GetNormalizedPoint(e);
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("MouseMove", nx, ny, 0, null, 0, 0, false, false, null));
        }
        catch { }
    }

    private async void OnScreenMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        string btn = e.ChangedButton == MouseButton.Right ? "Right" : e.ChangedButton == MouseButton.Middle ? "Middle" : "Left";
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("MouseDown", nx, ny, 0, btn, 0, 0, false, false, null));
        }
        catch { }
    }

    private async void OnScreenMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        string btn = e.ChangedButton == MouseButton.Right ? "Right" : e.ChangedButton == MouseButton.Middle ? "Middle" : "Left";
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("MouseUp", nx, ny, 0, btn, 0, 0, false, false, null));
        }
        catch { }
    }

    private async void OnScreenMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("MouseWheel", nx, ny, 0, null, e.Delta, 0, false, false, null));
        }
        catch { }
    }

    private async void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _isFullScreen)
        {
            OnToggleFullScreenClick(sender, e);
            return;
        }
        if (!CanSendInput) return;
        int vk = KeyInterop.VirtualKeyFromKey(e.Key);
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("KeyDown", 0, 0, 0, null, 0, vk, false, false, null));
        }
        catch { }
    }

    private async void OnWindowKeyUp(object sender, KeyEventArgs e)
    {
        if (!CanSendInput) return;
        int vk = KeyInterop.VirtualKeyFromKey(e.Key);
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId,
                new RemoteInputEventDto("KeyUp", 0, 0, 0, null, 0, vk, false, false, null));
        }
        catch { }
    }
}
