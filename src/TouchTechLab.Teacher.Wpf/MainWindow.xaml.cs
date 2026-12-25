using System.Windows;
using TouchTechLab.Teacher.ViewModels;

namespace TouchTechLab.Teacher.Wpf;

public partial class MainWindow : Window
{
    public MainWindow(TeacherMainViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
