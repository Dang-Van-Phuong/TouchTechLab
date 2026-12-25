using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TouchTechLab.Teacher.ViewModels;

namespace TouchTechLab.Teacher.Wpf;

public partial class MainWindow : Window
{
    private readonly TeacherMainViewModel _viewModel;

    public MainWindow(TeacherMainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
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
}
