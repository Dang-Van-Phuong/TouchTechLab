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
    private readonly bool _isMultiControlMirror;
    private ClientViewMode _mode = ClientViewMode.Share;
    private bool _scaleToFit = true;
    private bool _isFullScreen;
    private DateTime _lastMoveSentUtc = DateTime.MinValue;

    public ClientViewWindow(StudentMachineItemViewModel machine, TeacherMainViewModel viewModel, bool isMultiControlMirror = false)
    {
        InitializeComponent();
        _machine = machine;
        _viewModel = viewModel;
        _isMultiControlMirror = isMultiControlMirror;
        DataContext = machine;
        Title = isMultiControlMirror
            ? $"TouchTech Lab — Đồng bộ Multi-Control từ máy mẫu {machine.MachineName} (Đóng để dừng)"
            : $"TouchTech Lab — {machine.MachineName} (Client View — Full HD 30 FPS)";
        _machine.IsRemoteControlled = true;
        ActiveModeBadge.Text = isMultiControlMirror
            ? "Multi-Control: Đồng bộ tới cả lớp"
            : "Chế độ: Share (Cùng điều khiển)";
        Loaded += async (_, _) => await SwitchStudentStreamProfileAsync(fullView: true);
        Closed += (_, _) =>
        {
            if (_mode == ClientViewMode.Control)
            {
                _ = SendInputLockAsync(false);
            }
            if (_isMultiControlMirror)
            {
                _viewModel.EmergencyStopMultiControlCommand.Execute(null);
            }
            _machine.IsRemoteControlled = false;
            _ = SwitchStudentStreamProfileAsync(fullView: false);
        };
    }

    private async Task SwitchStudentStreamProfileAsync(bool fullView)
    {
        if (_viewModel.CurrentSession is null) return;
        try
        {
            var cfg = fullView
                ? TouchTechLab.Server.AdaptiveStreamPolicy.ComputeFullViewConfig(avgRttMs: 5)
                : TouchTechLab.Server.AdaptiveStreamPolicy.ComputeThumbnailConfig(Math.Max(1, _viewModel.Machines.Count), avgRttMs: 5);
            await _viewModel.Server.ConfigureScreenMonitoringAsync(_viewModel.CurrentSession, new[] { _machine.DeviceId }, cfg);
        }
        catch { }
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

    private async Task DispatchInputEventAsync(RemoteInputEventDto evt)
    {
        try
        {
            await _viewModel.Server.SendRemoteInputAsync(_viewModel.CurrentSession!, _machine.DeviceId, evt);
            if (_isMultiControlMirror && _viewModel.MultiControlState == TouchTechLab.Core.Enums.MultiControlSessionState.Running)
            {
                _viewModel.Server.BroadcastMultiControlInput(_viewModel.CurrentSession!, new[] { evt }, isSourcePasswordField: false);
            }
        }
        catch { }
    }

    private (double nx, double ny) GetNormalizedPoint(MouseEventArgs e)
    {
        // Đo trực tiếp trên LiveScreenImage (không đo trên khung viền đen) để bấm chuột chính xác từng pixel
        UIElement target = LiveScreenImage.ActualWidth > 1 && LiveScreenImage.ActualHeight > 1
            ? LiveScreenImage
            : ScreenHostGrid;
        var pos = e.GetPosition(target);
        double w = target is FrameworkElement fe ? Math.Max(1, fe.ActualWidth) : 1;
        double h = target is FrameworkElement fe2 ? Math.Max(1, fe2.ActualHeight) : 1;
        return (Math.Clamp(pos.X / w, 0, 1), Math.Clamp(pos.Y / h, 0, 1));
    }

    private async void OnScreenMouseMove(object sender, MouseEventArgs e)
    {
        if (!CanSendInput) return;
        // 83 Hz (12ms) cho chuyển động chuột siêu mượt gần như thao tác trực tiếp
        if ((DateTime.UtcNow - _lastMoveSentUtc).TotalMilliseconds < 12) return;
        _lastMoveSentUtc = DateTime.UtcNow;
        var (nx, ny) = GetNormalizedPoint(e);
        await DispatchInputEventAsync(new RemoteInputEventDto("MouseMove", nx, ny, 0, null, 0, 0, false, false, null));
    }

    private async void OnScreenMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        string btn = e.ChangedButton == MouseButton.Right ? "Right" : e.ChangedButton == MouseButton.Middle ? "Middle" : "Left";
        await DispatchInputEventAsync(new RemoteInputEventDto("MouseDown", nx, ny, 0, btn, 0, 0, false, false, null));
    }

    private async void OnScreenMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        string btn = e.ChangedButton == MouseButton.Right ? "Right" : e.ChangedButton == MouseButton.Middle ? "Middle" : "Left";
        await DispatchInputEventAsync(new RemoteInputEventDto("MouseUp", nx, ny, 0, btn, 0, 0, false, false, null));
    }

    private async void OnScreenMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!CanSendInput) return;
        var (nx, ny) = GetNormalizedPoint(e);
        await DispatchInputEventAsync(new RemoteInputEventDto("MouseWheel", nx, ny, 0, null, e.Delta, 0, false, false, null));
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
        await DispatchInputEventAsync(new RemoteInputEventDto("KeyDown", 0, 0, 0, null, 0, vk, false, false, null));
    }

    private async void OnWindowKeyUp(object sender, KeyEventArgs e)
    {
        if (!CanSendInput) return;
        int vk = KeyInterop.VirtualKeyFromKey(e.Key);
        await DispatchInputEventAsync(new RemoteInputEventDto("KeyUp", 0, 0, 0, null, 0, vk, false, false, null));
    }
}
