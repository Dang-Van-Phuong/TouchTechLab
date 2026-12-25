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
        await _server.StartAsync();

        var vm = new TeacherMainViewModel(_server, action => Dispatcher.Invoke(action));
        vm.Login("admin", "TouchTech@2026");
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
