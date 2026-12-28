using System.Windows;

namespace TouchTechLab.Student.Tray;

public partial class StudentToolbarWindow : Window
{
    private readonly Action _onHelpClicked;
    private readonly Action _onOpenMainClicked;

    public StudentToolbarWindow(Action onHelpClicked, Action onOpenMainClicked)
    {
        InitializeComponent();
        _onHelpClicked = onHelpClicked;
        _onOpenMainClicked = onOpenMainClicked;
        Loaded += (_, _) =>
        {
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
            Top = 8;
        };
    }

    public void UpdateLessonInfo(string lessonTitle, string timerText)
    {
        LessonInfoText.Text = string.IsNullOrWhiteSpace(timerText)
            ? lessonTitle
            : $"{lessonTitle} • {timerText}";
    }

    private void OnHelpClick(object sender, RoutedEventArgs e) => _onHelpClicked();
    private void OnOpenMainClick(object sender, RoutedEventArgs e) => _onOpenMainClicked();
}
