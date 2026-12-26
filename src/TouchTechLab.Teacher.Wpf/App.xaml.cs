using System.IO;
using System.Windows;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Persistence;
using TouchTechLab.Security;
using TouchTechLab.Server;
using TouchTechLab.Teacher.ViewModels;

namespace TouchTechLab.Teacher.Wpf;

public partial class App : Application
{
    private LabDatabase? _db;
    private TeacherServer? _server;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        string dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "TouchTechLab", "Teacher");
        string crashLogPath = Path.Combine(dataDir, "startup_error.log");

        DispatcherUnhandledException += (_, exArgs) =>
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                File.AppendAllText(crashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] UI Error: {exArgs.Exception}\n\n");
            }
            catch { }
            MessageBox.Show($"Lỗi giao diện TouchTech Lab:\n{exArgs.Exception.Message}\n\nChi tiết: {crashLogPath}",
                "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Error);
            exArgs.Handled = true;
        };

        try
        {
            Directory.CreateDirectory(dataDir);

            _db = new LabDatabase(Path.Combine(dataDir, "touchtechlab.db"));
            if (_db.FindUserByUsername("admin") is null)
            {
                _db.UpsertUser(new UserAccount
                {
                    Username = "admin",
                    DisplayName = "Quản trị viên TouchTech Lab",
                    Role = UserRole.SuperAdmin,
                    PasswordHash = PasswordHasher.HashPassword("TouchTech@2026")
                });
            }

            _server = new TeacherServer(new ServerOptions
            {
                TcpPort = 48700,
                DiscoveryUdpPort = 48701,
                DataDirectory = dataDir
            }, _db);

            string? serverStartWarning = null;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    await _server.StartAsync();
                    serverStartWarning = null;
                    break;
                }
                catch (Exception srvEx)
                {
                    serverStartWarning = srvEx.Message;
                    if (attempt == 1)
                    {
                        await Task.Delay(1200);
                    }
                }
            }

            var vm = new TeacherMainViewModel(_server, action => Dispatcher.Invoke(action));
            vm.Login("admin", "TouchTech@2026");
            if (!string.IsNullOrEmpty(serverStartWarning))
            {
                vm.StatusBanner = $"Cảnh báo cổng LAN 48700 đang bận ({serverStartWarning}). Hãy đóng bản cũ nếu đang chạy.";
            }

            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(TeacherMainViewModel.IsDarkMode))
                {
                    ApplyTheme(vm.IsDarkMode);
                }
            };

            var mainWindow = new MainWindow(vm);
            MainWindow = mainWindow;
            mainWindow.Show();
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                File.WriteAllText(crashLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Startup Error:\n{ex}\n");
            }
            catch { }

            MessageBox.Show($"Không thể khởi chạy TouchTech Lab:\n{ex.Message}\n\nNhật ký lỗi: {crashLogPath}",
                "TouchTech Lab — Lỗi khởi động", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    public void ApplyTheme(bool darkMode)
    {
        var themeDict = new ResourceDictionary
        {
            Source = new Uri(darkMode ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative)
        };
        var dsDict = new ResourceDictionary
        {
            Source = new Uri("Themes/DesignSystem.xaml", UriKind.Relative)
        };
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(themeDict);
        Resources.MergedDictionaries.Add(dsDict);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_server is not null) await _server.DisposeAsync();
        _db?.Dispose();
        base.OnExit(e);
    }
}
