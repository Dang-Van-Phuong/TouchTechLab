using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using Microsoft.Win32;
using TouchTechLab.Teacher.ViewModels;
using TouchTechLab.Teacher.Wpf.Dialogs;

namespace TouchTechLab.Teacher.Wpf;

public partial class MainWindow : Window
{
    private readonly TeacherMainViewModel _viewModel;
    private readonly System.Windows.Threading.DispatcherTimer _lessonCountdownTimer;
    private readonly TouchTechLab.Windows.WindowsScreenCapturer _teacherScreenCapturer = new();
    private readonly CancellationTokenSource _broadcastPumpCts = new();
    private readonly TeacherInputCaptureHook _teacherInputHook = new();
    private System.Windows.Forms.NotifyIcon? _broadcastTrayIcon;
    private long _broadcastSeq;

    public MainWindow(TeacherMainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        InitBroadcastTrayIcon();
        _teacherInputHook.InputCaptured += (evt, isPwd) =>
        {
            if (_viewModel.CurrentSession is not null &&
                _viewModel.MultiControlState == TouchTechLab.Core.Enums.MultiControlSessionState.Running)
            {
                _viewModel.Server.BroadcastMultiControlInput(_viewModel.CurrentSession, new[] { evt }, isPwd);
            }
        };
        _teacherInputHook.EmergencyStopRequested += () => Dispatcher.Invoke(() => StopTeacherMultiControlAndRestore());
        _lessonCountdownTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _lessonCountdownTimer.Tick += (_, _) => _viewModel.TickLessonTimerOneSecond();
        _lessonCountdownTimer.Start();
        _ = Task.Run(() => RunTeacherBroadcastPumpLoopAsync(_broadcastPumpCts.Token));
        Closed += (_, _) =>
        {
            _lessonCountdownTimer.Stop();
            _broadcastPumpCts.Cancel();
            _teacherInputHook.Dispose();
            if (_broadcastTrayIcon is not null)
            {
                _broadcastTrayIcon.Visible = false;
                _broadcastTrayIcon.Dispose();
                _broadcastTrayIcon = null;
            }
        };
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

    private void OpenClientView(StudentMachineItemViewModel machine)
    {
        var win = new ClientViewWindow(machine, _viewModel) { Owner = this };
        win.Show();
    }

    private void OnMachineCardClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is StudentMachineItemViewModel machine)
        {
            if (e.ClickCount >= 2)
            {
                OpenClientView(machine);
                return;
            }
            _viewModel.InspectMachineCommand.Execute(machine);
        }
    }

    private void OnTableDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel.SelectedMachine is not null)
        {
            OpenClientView(_viewModel.SelectedMachine);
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

    // ==================== RANDOM STUDENT GAMES ENGINE ====================
    private string _selectedRandomGame = "DuckRace";
    private System.Windows.Threading.DispatcherTimer? _randomGameTimer;

    private void OnSelectRandomGameClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string mode) return;
        _selectedRandomGame = mode;

        var primary = (Style)FindResource("PrimaryButtonStyle");
        var secondary = (Style)FindResource("SecondaryButtonStyle");
        BtnGameDuck.Style = mode == "DuckRace" ? primary : secondary;
        BtnGameBomb.Style = mode == "PassBomb" ? primary : secondary;
        BtnGameUfo.Style = mode == "Ufo" ? primary : secondary;
        BtnGameDart.Style = mode == "DartThrow" ? primary : secondary;

        RandomGameWinnerText.Text = mode switch
        {
            "DuckRace" => "Đua vịt — Bấm 'Bắt đầu chơi' để các chú vịt tăng tốc về đích!",
            "PassBomb" => "Chuyền bom — Quả bom sẽ chuyền qua từng máy cho đến khi phát nổ!",
            "Ufo" => "UFO bắt cóc — Đĩa bay sẽ quét qua cả lớp và chọn ngẫu nhiên 1 học sinh!",
            _ => "Phóng phi tiêu — Phi tiêu sẽ xoay và ghim trúng 1 máy học sinh ngẫu nhiên!"
        };
    }

    private async void OnStopRandomGameBroadcastClick(object sender, RoutedEventArgs e)
    {
        _randomGameTimer?.Stop();
        await _viewModel.StopRandomGameBroadcastAsync();
        RandomGameWinnerText.Text = "Đã dừng trình chiếu trò chơi.";
    }

    private async void OnStartRandomGameClick(object sender, RoutedEventArgs e)
    {
        _randomGameTimer?.Stop();
        var participants = _viewModel.GetRandomGameParticipants();
        if (participants.Count == 0) return;

        await _viewModel.StartRandomGameBroadcastAsync();

        RandomGameCanvas.Children.Clear();
        double w = RandomGameCanvas.ActualWidth > 200 ? RandomGameCanvas.ActualWidth : 900;
        double h = RandomGameCanvas.ActualHeight > 200 ? RandomGameCanvas.ActualHeight : 440;

        int winnerIndex = Random.Shared.Next(participants.Count);
        string winner = participants[winnerIndex];
        RandomGameWinnerText.Text = "Đang chạy trò chơi...";

        switch (_selectedRandomGame)
        {
            case "DuckRace":
                RunDuckRaceAnimation(participants, winnerIndex, w, h);
                break;
            case "PassBomb":
                RunPassBombAnimation(participants, winnerIndex, w, h);
                break;
            case "Ufo":
                RunUfoAnimation(participants, winnerIndex, w, h);
                break;
            default:
                RunDartThrowAnimation(participants, winnerIndex, w, h);
                break;
        }
    }

    private void FinishRandomGame(string winner)
    {
        _randomGameTimer?.Stop();
        RandomGameWinnerText.Text = $"Chúc mừng học sinh được chọn: {winner}!";
        _ = _viewModel.AnnounceRandomGameWinnerAsync(winner);
    }

    private void RunDuckRaceAnimation(List<string> players, int winnerIdx, double w, double h)
    {
        int count = Math.Min(players.Count, 12);
        if (winnerIdx >= count) winnerIdx = Random.Shared.Next(count);
        double laneH = Math.Max(30, (h - 24) / count);
        double finishX = w - 95;

        // Finish line
        var finishLine = new System.Windows.Shapes.Rectangle
        {
            Width = 6, Height = h - 16,
            Fill = new SolidColorBrush(Color.FromRgb(155, 63, 38))
        };
        Canvas.SetLeft(finishLine, finishX);
        Canvas.SetTop(finishLine, 8);
        RandomGameCanvas.Children.Add(finishLine);

        var ducks = new Border[count];
        var posX = new double[count];
        for (int i = 0; i < count; i++)
        {
            var lane = new Border
            {
                Width = w - 24, Height = laneH - 4,
                Background = new SolidColorBrush(i % 2 == 0 ? Color.FromRgb(255, 255, 255) : Color.FromRgb(248, 247, 242)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(222, 217, 206)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6)
            };
            Canvas.SetLeft(lane, 12);
            Canvas.SetTop(lane, 10 + i * laneH);
            RandomGameCanvas.Children.Add(lane);

            var duck = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(243, 229, 221)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(155, 63, 38)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(10, 3, 10, 3),
                Child = new TextBlock { Text = $"🦆 {players[i]}", FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(41, 37, 36)) }
            };
            posX[i] = 20;
            Canvas.SetLeft(duck, posX[i]);
            Canvas.SetTop(duck, 12 + i * laneH);
            RandomGameCanvas.Children.Add(duck);
            ducks[i] = duck;
        }

        _randomGameTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _randomGameTimer.Tick += (_, _) =>
        {
            for (int i = 0; i < count; i++)
            {
                double step = Random.Shared.NextDouble() * 9.5 + (i == winnerIdx ? 3.2 : 1.5);
                posX[i] += step;
                Canvas.SetLeft(ducks[i], Math.Min(posX[i], finishX - 20));
                if (posX[i] >= finishX - 20)
                {
                    ducks[i].Background = new SolidColorBrush(Color.FromRgb(155, 63, 38));
                    ((TextBlock)ducks[i].Child).Foreground = Brushes.White;
                    FinishRandomGame(players[i]);
                    return;
                }
            }
        };
        _randomGameTimer.Start();
    }

    private void RunPassBombAnimation(List<string> players, int winnerIdx, double w, double h)
    {
        int count = Math.Min(players.Count, 16);
        if (winnerIdx >= count) winnerIdx = Random.Shared.Next(count);
        double cx = w / 2, cy = h / 2, r = Math.Min(w, h) * 0.36;
        var badges = new Border[count];

        for (int i = 0; i < count; i++)
        {
            double angle = 2 * Math.PI * i / count - Math.PI / 2;
            var b = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(222, 217, 206)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 6, 12, 6),
                Child = new TextBlock { Text = players[i], FontWeight = FontWeights.SemiBold, FontSize = 13.5, Foreground = new SolidColorBrush(Color.FromRgb(41, 37, 36)) }
            };
            Canvas.SetLeft(b, cx + r * Math.Cos(angle) - 45);
            Canvas.SetTop(b, cy + r * Math.Sin(angle) - 18);
            RandomGameCanvas.Children.Add(b);
            badges[i] = b;
        }

        var bomb = new TextBlock { Text = "💣", FontSize = 42 };
        Canvas.SetLeft(bomb, cx - 22);
        Canvas.SetTop(bomb, cy - 26);
        RandomGameCanvas.Children.Add(bomb);

        int totalSteps = count * 3 + winnerIdx;
        int step = 0;
        _randomGameTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(95) };
        _randomGameTimer.Tick += (_, _) =>
        {
            int cur = step % count;
            for (int i = 0; i < count; i++)
            {
                badges[i].Background = i == cur ? new SolidColorBrush(Color.FromRgb(220, 38, 38)) : Brushes.White;
                ((TextBlock)badges[i].Child).Foreground = i == cur ? Brushes.White : new SolidColorBrush(Color.FromRgb(41, 37, 36));
            }
            if (step >= totalSteps)
            {
                bomb.Text = "💥";
                FinishRandomGame(players[cur]);
                return;
            }
            step++;
            if (totalSteps - step < 8)
                _randomGameTimer.Interval = TimeSpan.FromMilliseconds(140 + (8 - (totalSteps - step)) * 35);
        };
        _randomGameTimer.Start();
    }

    private void RunUfoAnimation(List<string> players, int winnerIdx, double w, double h)
    {
        int count = Math.Min(players.Count, 12);
        if (winnerIdx >= count) winnerIdx = Random.Shared.Next(count);
        double slotW = (w - 40) / count;
        var badges = new Border[count];

        for (int i = 0; i < count; i++)
        {
            var b = new Border
            {
                Width = Math.Max(68, slotW - 8),
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(222, 217, 206)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 8, 6, 8),
                Child = new TextBlock { Text = players[i], FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextAlignment = TextAlignment.Center, Foreground = new SolidColorBrush(Color.FromRgb(41, 37, 36)) }
            };
            Canvas.SetLeft(b, 20 + i * slotW);
            Canvas.SetTop(b, h - 74);
            RandomGameCanvas.Children.Add(b);
            badges[i] = b;
        }

        var beam = new System.Windows.Shapes.Polygon
        {
            Fill = new SolidColorBrush(Color.FromArgb(90, 22, 163, 74)),
            Visibility = Visibility.Collapsed
        };
        RandomGameCanvas.Children.Add(beam);

        var ufo = new TextBlock { Text = "🛸", FontSize = 48 };
        Canvas.SetLeft(ufo, 40);
        Canvas.SetTop(ufo, 36);
        RandomGameCanvas.Children.Add(ufo);

        double targetX = 20 + winnerIdx * slotW + slotW / 2 - 26;
        int tick = 0;
        _randomGameTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _randomGameTimer.Tick += (_, _) =>
        {
            tick++;
            if (tick < 65)
            {
                double x = (w - 100) * (0.5 + 0.45 * Math.Sin(tick * 0.19)) + 20;
                Canvas.SetLeft(ufo, x);
            }
            else if (tick < 95)
            {
                double curX = Canvas.GetLeft(ufo);
                Canvas.SetLeft(ufo, curX + (targetX - curX) * 0.18);
            }
            else if (tick == 95)
            {
                Canvas.SetLeft(ufo, targetX);
                double cx = targetX + 26;
                beam.Points = new PointCollection { new Point(cx - 12, 86), new Point(cx + 12, 86), new Point(cx + 42, h - 30), new Point(cx - 42, h - 30) };
                beam.Visibility = Visibility.Visible;
                badges[winnerIdx].Background = new SolidColorBrush(Color.FromRgb(155, 63, 38));
                ((TextBlock)badges[winnerIdx].Child).Foreground = Brushes.White;
            }
            else if (tick < 125)
            {
                Canvas.SetTop(badges[winnerIdx], Canvas.GetTop(badges[winnerIdx]) - 5);
            }
            else
            {
                FinishRandomGame(players[winnerIdx]);
            }
        };
        _randomGameTimer.Start();
    }

    private void RunDartThrowAnimation(List<string> players, int winnerIdx, double w, double h)
    {
        int count = Math.Min(players.Count, 14);
        if (winnerIdx >= count) winnerIdx = Random.Shared.Next(count);
        double cx = w / 2, cy = h / 2, r = Math.Min(w, h) * 0.36;

        // Concentric target rings
        double[] rings = { r + 26, r - 20, r - 66 };
        Color[] ringColors = { Color.FromRgb(243, 229, 221), Color.FromRgb(255, 255, 255), Color.FromRgb(243, 229, 221) };
        for (int k = 0; k < rings.Length; k++)
        {
            double rad = Math.Max(30, rings[k]);
            var el = new System.Windows.Shapes.Ellipse
            {
                Width = rad * 2, Height = rad * 2,
                Fill = new SolidColorBrush(ringColors[k]),
                Stroke = new SolidColorBrush(Color.FromRgb(155, 63, 38)),
                StrokeThickness = 1.5
            };
            Canvas.SetLeft(el, cx - rad);
            Canvas.SetTop(el, cy - rad);
            RandomGameCanvas.Children.Add(el);
        }

        var badges = new Border[count];
        var pts = new Point[count];
        for (int i = 0; i < count; i++)
        {
            double angle = 2 * Math.PI * i / count - Math.PI / 2;
            double px = cx + r * Math.Cos(angle);
            double py = cy + r * Math.Sin(angle);
            pts[i] = new Point(px, py);
            var b = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(222, 217, 206)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 5, 10, 5),
                Child = new TextBlock { Text = players[i], FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = new SolidColorBrush(Color.FromRgb(41, 37, 36)) }
            };
            Canvas.SetLeft(b, px - 42);
            Canvas.SetTop(b, py - 16);
            RandomGameCanvas.Children.Add(b);
            badges[i] = b;
        }

        var dart = new TextBlock { Text = "🎯", FontSize = 36 };
        Canvas.SetLeft(dart, cx - 18);
        Canvas.SetTop(dart, cy - 18);
        RandomGameCanvas.Children.Add(dart);

        int tick = 0;
        _randomGameTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _randomGameTimer.Tick += (_, _) =>
        {
            tick++;
            if (tick < 55)
            {
                double a = tick * 0.35;
                Canvas.SetLeft(dart, cx + 60 * Math.Cos(a) - 18);
                Canvas.SetTop(dart, cy + 60 * Math.Sin(a) - 18);
            }
            else if (tick < 75)
            {
                double t = (tick - 55) / 20.0;
                double curX = Canvas.GetLeft(dart);
                double curY = Canvas.GetTop(dart);
                Canvas.SetLeft(dart, curX + (pts[winnerIdx].X - 18 - curX) * t);
                Canvas.SetTop(dart, curY + (pts[winnerIdx].Y - 18 - curY) * t);
            }
            else
            {
                badges[winnerIdx].Background = new SolidColorBrush(Color.FromRgb(155, 63, 38));
                ((TextBlock)badges[winnerIdx].Child).Foreground = Brushes.White;
                FinishRandomGame(players[winnerIdx]);
            }
        };
        _randomGameTimer.Start();
    }

    // ==================== CLASSROOM FLOOR PLAN DRAG-AND-DROP DESIGNER ====================
    private StudentMachineItemViewModel? _draggingMachine;
    private Point _dragStartPoint;
    private int _dragOrigX;
    private int _dragOrigY;

    private void OnFloorPlanItemMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not StudentMachineItemViewModel vm) return;
        if (!_viewModel.IsFloorPlanEditMode)
        {
            vm.IsSelected = !vm.IsSelected;
            _viewModel.SelectedMachine = vm;
            return;
        }
        _draggingMachine = vm;
        _dragStartPoint = e.GetPosition(this);
        _dragOrigX = vm.FloorX;
        _dragOrigY = vm.FloorY;
        fe.CaptureMouse();
    }

    private void OnFloorPlanItemMouseMove(object sender, MouseEventArgs e)
    {
        if (_draggingMachine is null || e.LeftButton != MouseButtonState.Pressed) return;
        Point cur = e.GetPosition(this);
        int nx = Math.Max(8, _dragOrigX + (int)(cur.X - _dragStartPoint.X));
        int ny = Math.Max(8, _dragOrigY + (int)(cur.Y - _dragStartPoint.Y));
        // Snap lightly to 10px grid for clean alignment
        _draggingMachine.FloorX = (nx / 10) * 10;
        _draggingMachine.FloorY = (ny / 10) * 10;
    }

    private void OnFloorPlanItemMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_draggingMachine is null) return;
        _draggingMachine = null;
        if (sender is FrameworkElement fe) fe.ReleaseMouseCapture();
    }

    // ==================== INTERACTIVE WHITEBOARD HANDLERS ====================
    private void OnWhiteboardColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string hex)
        {
            TeacherWhiteboardCanvas.EditingMode = InkCanvasEditingMode.Ink;
            TeacherWhiteboardCanvas.DefaultDrawingAttributes.Color = (Color)ColorConverter.ConvertFromString(hex);
        }
    }

    private void OnWhiteboardSizeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string s && double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out double size))
        {
            TeacherWhiteboardCanvas.EditingMode = InkCanvasEditingMode.Ink;
            TeacherWhiteboardCanvas.DefaultDrawingAttributes.Width = size;
            TeacherWhiteboardCanvas.DefaultDrawingAttributes.Height = size;
        }
    }

    private void OnWhiteboardPenModeClick(object sender, RoutedEventArgs e)
    {
        TeacherWhiteboardCanvas.EditingMode = InkCanvasEditingMode.Ink;
    }

    private void OnWhiteboardEraseModeClick(object sender, RoutedEventArgs e)
    {
        TeacherWhiteboardCanvas.EditingMode = InkCanvasEditingMode.EraseByStroke;
    }

    private void OnWhiteboardClearClick(object sender, RoutedEventArgs e)
    {
        TeacherWhiteboardCanvas.Strokes.Clear();
    }

    private async void OnWhiteboardBroadcastClick(object sender, RoutedEventArgs e)
    {
        _viewModel.BroadcastSourceStudentDeviceId = null;
        await _viewModel.StartRandomGameBroadcastAsync();
        _viewModel.StatusBanner = "Đang trình chiếu Bảng trắng tương tác xuống lớp.";
    }

    private void InitBroadcastTrayIcon()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        var endShowItem = new System.Windows.Forms.ToolStripMenuItem("End Show (Dừng trình chiếu)");
        endShowItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            _viewModel.StopBroadcastCommand.Execute(null);
            if (_broadcastTrayIcon is not null && !_teacherInputHook.IsActive) _broadcastTrayIcon.Visible = false;
            Show();
            WindowState = WindowState.Maximized;
            Activate();
        });
        var stopMultiItem = new System.Windows.Forms.ToolStripMenuItem("Dừng Multi-Control (End Multi-Control)");
        stopMultiItem.Click += (_, _) => Dispatcher.Invoke(() => StopTeacherMultiControlAndRestore());
        var openAppItem = new System.Windows.Forms.ToolStripMenuItem("Mở TouchTech Lab");
        openAppItem.Click += (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            WindowState = WindowState.Maximized;
            Activate();
        });
        menu.Items.Add(endShowItem);
        menu.Items.Add(stopMultiItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(openAppItem);

        _broadcastTrayIcon = new System.Windows.Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "TouchTech Lab — Chuột phải để chọn End Show hoặc Dừng Multi-Control",
            ContextMenuStrip = menu,
            Visible = false
        };
        _broadcastTrayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(() =>
        {
            Show();
            WindowState = WindowState.Maximized;
            Activate();
        });
    }

    private void StopTeacherMultiControlAndRestore()
    {
        _teacherInputHook.Stop();
        _viewModel.EmergencyStopMultiControlCommand.Execute(null);
        if (_broadcastTrayIcon is not null && !_viewModel.IsBroadcasting)
        {
            _broadcastTrayIcon.Visible = false;
        }
        Show();
        WindowState = WindowState.Maximized;
        Activate();
    }

    private async void OnStartMultiControlTeacherClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.StartMultiControlFromTeacherCommand.ExecuteAsync(null);
        if (_viewModel.MultiControlState == TouchTechLab.Core.Enums.MultiControlSessionState.Running)
        {
            _teacherInputHook.Start();
            if (_broadcastTrayIcon is not null)
            {
                _broadcastTrayIcon.Visible = true;
                _broadcastTrayIcon.ShowBalloonTip(
                    3500,
                    "TouchTech Lab — Đang đồng bộ Multi-Control",
                    "Mọi thao tác chuột & phím trên máy Giáo viên đang đồng bộ xuống cả lớp. Nhấn phím Pause/Break hoặc chuột phải khay hệ thống chọn 'Dừng Multi-Control' để dừng.",
                    System.Windows.Forms.ToolTipIcon.Info);
            }
            WindowState = WindowState.Minimized;
        }
    }

    private async void OnStartMultiControlSampleStudentClick(object sender, RoutedEventArgs e)
    {
        var sample = _viewModel.SelectedMachine
            ?? _viewModel.Machines.FirstOrDefault(m => m.IsSelected && m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline)
            ?? _viewModel.Machines.FirstOrDefault(m => m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline);

        if (sample is null)
        {
            MessageBox.Show(this, "Vui lòng chọn trước 1 máy học sinh đang trực tuyến làm máy mẫu.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _viewModel.SelectedMachine = sample;
        await _viewModel.StartMultiControlFromSelectedStudentCommand.ExecuteAsync(null);

        // Mở ngay cửa sổ điều khiển máy mẫu — mọi thao tác chuột/phím sẽ đồng thời nhân bản tới tất cả máy con còn lại
        var viewer = new ClientViewWindow(sample, _viewModel, isMultiControlMirror: true) { Owner = this };
        viewer.Show();
    }

    private void OnEmergencyStopMultiControlClick(object sender, RoutedEventArgs e)
    {
        StopTeacherMultiControlAndRestore();
    }

    private void OnConfirmedClearDriveDClick(object sender, RoutedEventArgs e)
    {
        var dlg = new ConfirmDialog(
            "Xác nhận làm rỗng ổ đĩa D:",
            $"Bạn có chắc chắn muốn XÓA TOÀN BỘ tệp và thư mục học sinh trên ổ đĩa D:?\n{_viewModel.GetTargetScopeDescription()}\n(Hệ thống sẽ bỏ qua các thư mục hệ điều hành như System Volume Information và Recycle Bin.)",
            "Làm rỗng ổ D: ngay",
            isDanger: true) { Owner = this };

        if (dlg.ShowDialog() == true)
        {
            _viewModel.ClearDriveDCommand.Execute(null);
        }
    }

    private async void OnBroadcastTeacherScreenClick(object sender, RoutedEventArgs e)
    {
        await _viewModel.BroadcastTeacherScreenCommand.ExecuteAsync(null);
        if (_viewModel.IsBroadcasting && _broadcastTrayIcon is not null)
        {
            _broadcastTrayIcon.Visible = true;
            _broadcastTrayIcon.ShowBalloonTip(
                3000,
                "TouchTech Lab — Đang trình chiếu",
                "Chuột phải vào biểu tượng khay hệ thống và chọn 'End Show' để dừng trình chiếu.",
                System.Windows.Forms.ToolTipIcon.Info);
            WindowState = WindowState.Minimized;
        }
    }

    private async void OnBroadcastSampleStudentClick(object sender, RoutedEventArgs e)
    {
        var sample = _viewModel.SelectedMachine
            ?? _viewModel.Machines.FirstOrDefault(m => m.IsSelected && m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline)
            ?? _viewModel.Machines.FirstOrDefault(m => m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline);

        if (sample is null)
        {
            System.Windows.MessageBox.Show(this, "Vui lòng chọn trước 1 máy học sinh đang trực tuyến để chiếu mẫu.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _viewModel.SelectedMachine = sample;
        await _viewModel.BroadcastSelectedStudentScreenCommand.ExecuteAsync(null);

        // Mở ngay cửa sổ màn hình máy HS mẫu để GV thao tác cho cả lớp xem; đóng cửa sổ sẽ tự dừng trình chiếu
        var viewer = new ClientViewWindow(sample, _viewModel) { Owner = this };
        viewer.Title = $"TouchTech Lab — Chiếu mẫu {sample.MachineName} (Đóng cửa sổ để dừng trình chiếu)";
        viewer.Closed += (_, _) =>
        {
            if (_viewModel.IsBroadcasting)
            {
                _viewModel.StopBroadcastCommand.Execute(null);
            }
        };
        viewer.Show();
    }

    private async void OnCreateFolderClick(object sender, RoutedEventArgs e)
    {
        var dlg = new CreateFolderDialog(_viewModel.GetTargetScopeDescription(), _viewModel.LinkedFolderName)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            await _viewModel.CreateFolderOnStudentsAsync(dlg.FolderName, dlg.LocationKey);
        }
    }

    private async void OnCollectWorkClick(object sender, RoutedEventArgs e)
    {
        var dlg = new CollectWorkDialog(_viewModel.GetTargetScopeDescription(), _viewModel.LastCreatedSharedFolderPath)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            await _viewModel.CollectWorkCustomAsync(dlg.SourceDirectory, dlg.SearchPattern);
        }
    }

    private async void OnEditTeacherProfileClick(object sender, RoutedEventArgs e)
    {
        var dlg = new TeacherProfileDialog(
            _viewModel.CurrentTeacherEmail,
            _viewModel.CurrentUserDisplay,
            _viewModel.TeacherRoomName,
            _viewModel.CurrentSchoolName,
            _viewModel.CurrentProvince,
            _viewModel.GoogleOAuthClientId,
            _viewModel.GoogleOAuthClientSecret)
        {
            Owner = this
        };
        if (dlg.ShowDialog() == true)
        {
            await _viewModel.RegisterOrUpdateGoogleTeacherAsync(
                dlg.GoogleEmail,
                dlg.GoogleSubjectId,
                dlg.DisplayName,
                dlg.RoomName,
                dlg.SchoolName,
                dlg.Province);
        }
    }

    private void OnQuickSendFileFromPopupClick(object sender, RoutedEventArgs e)
    {
        var dlg = new SendFileDialog((files, dest, onProgress) =>
            _viewModel.SendMultipleFilesAsync(files, dest, onProgress))
        {
            Owner = this
        };
        dlg.ShowDialog();
    }

    private async Task RunTeacherBroadcastPumpLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_viewModel.IsBroadcasting || _viewModel.CurrentSession is null)
                {
                    await Task.Delay(200, ct).ConfigureAwait(false);
                    continue;
                }

                string? sourceStudentId = _viewModel.BroadcastSourceStudentDeviceId;
                List<string> targets = new();
                byte[]? jpegBytes = null;
                int width = 1920;
                int height = 1080;

                // Lấy snapshot danh sách máy an toàn trên UI thread để tránh lỗi đa luồng ObservableCollection
                await Dispatcher.InvokeAsync(() =>
                {
                    if (!string.IsNullOrWhiteSpace(sourceStudentId))
                    {
                        var sourceVm = _viewModel.Machines.FirstOrDefault(m => m.DeviceId == sourceStudentId);
                        jpegBytes = sourceVm?.LatestThumbnailBytes;
                        targets = _viewModel.Machines
                            .Where(m => m.DeviceId != sourceStudentId && m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline)
                            .Select(m => m.DeviceId).ToList();
                        if (targets.Count == 0 && sourceVm is not null)
                        {
                            targets.Add(sourceVm.DeviceId);
                        }
                    }
                    else
                    {
                        targets = _viewModel.Machines
                            .Where(m => m.Status != TouchTechLab.Core.Enums.MachineStatus.Offline)
                            .Select(m => m.DeviceId).ToList();
                    }
                });

                if (string.IsNullOrWhiteSpace(sourceStudentId) && targets.Count > 0)
                {
                    // Chế độ Chiếu Giáo viên / Bảng trắng / Random học sinh: chụp màn hình Full HD 1920x1080
                    var captured = _teacherScreenCapturer.CaptureDisplay(0, 1920, 1080, 78);
                    jpegBytes = captured.ImageBytes;
                    width = captured.EncodedWidth;
                    height = captured.EncodedHeight;
                }

                if (jpegBytes is { Length: > 0 } && targets.Count > 0)
                {
                    var dto = new TouchTechLab.Protocol.BroadcastFrameDto(
                        "live",
                        Interlocked.Increment(ref _broadcastSeq),
                        width,
                        height,
                        "jpeg",
                        Convert.ToBase64String(jpegBytes));
                    _viewModel.Server.FanOutBroadcastFrame(_viewModel.CurrentSession, targets, dto);
                }

                int fps = int.TryParse(_viewModel.BroadcastFps, out int parsedFps) ? Math.Clamp(parsedFps, 5, 20) : 10;
                await Task.Delay(Math.Max(50, 1000 / fps), ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { break; }
            catch
            {
                try { await Task.Delay(300, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }
}
