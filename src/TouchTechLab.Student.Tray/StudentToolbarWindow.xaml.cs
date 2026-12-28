using System.Windows;

namespace TouchTechLab.Student.Tray;

public partial class StudentToolbarWindow : Window
{
    private readonly Action _onHelpClicked;
    private readonly Action _onOpenMainClicked;
    private bool _compact;

    public StudentToolbarWindow(Action onHelpClicked, Action onOpenMainClicked)
    {
        InitializeComponent();
        _onHelpClicked = onHelpClicked;
        _onOpenMainClicked = onOpenMainClicked;
        Loaded += (_, _) =>
        {
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
        };
    }

    public void UpdateLessonInfo(string lessonTitle, string timerText)
    {
        LessonInfoText.Text = string.IsNullOrWhiteSpace(timerText)
            ? lessonTitle
            : $"{lessonTitle}  •  {timerText}";
    }

    private void OnHelpClick(object sender, RoutedEventArgs e) => _onHelpClicked();
    private void OnOpenMainClick(object sender, RoutedEventArgs e) => _onOpenMainClicked();

    private void OnMinimizeBarClick(object sender, RoutedEventArgs e)
    {
        _compact = !_compact;
        if (_compact)
        {
            Width = 340;
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
        }
        else
        {
            Left = 0;
            Width = SystemParameters.PrimaryScreenWidth;
        }
    }
}
