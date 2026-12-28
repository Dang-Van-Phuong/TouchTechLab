using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace TouchTechLab.Student.Tray;

public partial class BroadcastViewerWindow : Window
{
    public bool AllowClose { get; set; }

    public BroadcastViewerWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
            Topmost = true;
            Activate();
        };
    }

    public void SetTitleText(string title)
    {
        BroadcastTitleText.Text = string.IsNullOrWhiteSpace(title)
            ? "Đang xem trình chiếu từ Giáo viên"
            : title;
    }

    public void UpdateFrame(byte[] jpegBytes)
    {
        if (jpegBytes.Length == 0) return;
        try
        {
            using var ms = new MemoryStream(jpegBytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            BroadcastImage.Source = bmp;
        }
        catch { }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
