using CommunityToolkit.Mvvm.ComponentModel;

namespace TouchTechLab.Teacher.ViewModels;

public sealed partial class ExamPaperProblemViewModel : ObservableObject
{
    [ObservableProperty] private int _index = 1;
    [ObservableProperty] private string _title = "BIẾN ĐỔI";
    [ObservableProperty] private string _submitFile = "BIENDOI.*";
    [ObservableProperty] private string _inputFile = "BIENDOI.INP";
    [ObservableProperty] private string _outputFile = "BIENDOI.OUT";
    [ObservableProperty] private string _timeLimit = "1 giây";
    [ObservableProperty] private string _memoryLimit = "1024 MB";
    [ObservableProperty] private string _points = "6";
    [ObservableProperty] private string _statement = "Cho dãy số nguyên A gồm N phần tử A1, A2, ..., AN.\nYêu cầu: Thực hiện biến đổi dãy A theo các yêu cầu sau:";

    public string FormattedHeading => $"Bài {Index}. {Title} ({Points},0 điểm)";

    partial void OnIndexChanged(int value) => OnPropertyChanged(nameof(FormattedHeading));
    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(FormattedHeading));
    partial void OnPointsChanged(string value) => OnPropertyChanged(nameof(FormattedHeading));
}
