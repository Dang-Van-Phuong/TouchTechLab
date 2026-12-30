using System.Windows;
using TouchTechLab.Security;

namespace TouchTechLab.Teacher.Wpf.Dialogs;

public partial class TeacherProfileDialog : Window
{
    private static readonly string[] VietnamProvinces =
    {
        "TP. Hồ Chí Minh", "Hà Nội", "Đà Nẵng", "Hải Phòng", "Cần Thơ", "Huế",
        "An Giang", "Bà Rịa - Vũng Tàu", "Bắc Giang", "Bắc Kạn", "Bạc Liêu", "Bắc Ninh",
        "Bến Tre", "Bình Định", "Bình Dương", "Bình Phước", "Bình Thuận", "Cà Mau",
        "Cao Bằng", "Đắk Lắk", "Đắk Nông", "Điện Biên", "Đồng Nai", "Đồng Tháp",
        "Gia Lai", "Hà Giang", "Hà Nam", "Hà Tĩnh", "Hải Dương", "Hậu Giang",
        "Hòa Bình", "Hưng Yên", "Khánh Hòa", "Kiên Giang", "Kon Tum", "Lai Châu",
        "Lâm Đồng", "Lạng Sơn", "Lào Cai", "Long An", "Nam Định", "Nghệ An",
        "Ninh Bình", "Ninh Thuận", "Phú Thọ", "Phú Yên", "Quảng Bình", "Quảng Nam",
        "Quảng Ngãi", "Quảng Ninh", "Quảng Trị", "Sóc Trăng", "Sơn La", "Tây Ninh",
        "Thái Bình", "Thái Nguyên", "Thanh Hóa", "Tiền Giang", "Trà Vinh", "Tuyên Quang",
        "Vĩnh Long", "Vĩnh Phúc", "Yên Bái"
    };

    private readonly string _googleClientId;
    private readonly string _googleClientSecret;
    private readonly GoogleAuthService _googleAuth = new();

    public string GoogleEmail { get; private set; } = string.Empty;
    public string GoogleSubjectId { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public string RoomName { get; private set; } = "PHONG-MAY-01";
    public string SchoolName { get; private set; } = string.Empty;
    public string Province { get; private set; } = string.Empty;

    public TeacherProfileDialog(
        string currentEmail,
        string currentDisplayName,
        string currentRoomName,
        string currentSchoolName,
        string currentProvince,
        string googleClientId,
        string googleClientSecret)
    {
        InitializeComponent();
        _googleClientId = googleClientId;
        _googleClientSecret = googleClientSecret;

        foreach (string p in VietnamProvinces)
        {
            ProvinceComboBox.Items.Add(p);
        }

        GoogleEmailBox.Text = currentEmail;
        DisplayNameBox.Text = currentDisplayName;
        RoomNameBox.Text = string.IsNullOrWhiteSpace(currentRoomName) ? "PHONG-MAY-01" : currentRoomName;
        SchoolNameBox.Text = currentSchoolName;
        ProvinceComboBox.Text = currentProvince;

        if (string.IsNullOrWhiteSpace(_googleClientId))
        {
            GoogleAuthHintText.Text = "Nhập Email Google bên dưới để đăng ký nhanh (hoặc cấu hình OAuth Client ID trong Quản trị để mở trình duyệt Google).";
        }
    }

    private async void OnGoogleSignInClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_googleClientId))
        {
            StatusText.Text = "Chưa cấu hình Google OAuth Client ID — bạn có thể nhập trực tiếp Email Google (@gmail.com) vào ô bên dưới rồi bấm Lưu để đăng ký ngay.";
            StatusText.Visibility = Visibility.Visible;
            GoogleEmailBox.Focus();
            return;
        }

        GoogleSignInButton.IsEnabled = false;
        StatusText.Text = "Đang mở trình duyệt để đăng nhập tài khoản Google...";
        StatusText.Visibility = Visibility.Visible;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            var info = await _googleAuth.SignInWithGoogleAsync(_googleClientId, _googleClientSecret, cts.Token);
            GoogleSubjectId = info.SubjectId;
            GoogleEmailBox.Text = info.Email;
            if (!string.IsNullOrWhiteSpace(info.DisplayName))
            {
                DisplayNameBox.Text = info.DisplayName;
            }
            StatusText.Text = $"Đã xác thực Google: {info.Email}. Vui lòng cập nhật Tên phòng, Tên trường và Tỉnh/Thành phố rồi bấm Lưu.";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Không thể đăng nhập Google OAuth: {ex.Message}";
        }
        finally
        {
            GoogleSignInButton.IsEnabled = true;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        string email = (GoogleEmailBox.Text ?? string.Empty).Trim();
        string name = (DisplayNameBox.Text ?? string.Empty).Trim();
        string room = (RoomNameBox.Text ?? string.Empty).Trim();
        string school = (SchoolNameBox.Text ?? string.Empty).Trim();
        string province = (ProvinceComboBox.Text ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            MessageBox.Show(this, "Vui lòng nhập địa chỉ Email Google hợp lệ (ví dụ: giaovien@gmail.com).", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            MessageBox.Show(this, "Vui lòng nhập Họ và tên Giáo viên.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(room))
        {
            MessageBox.Show(this, "Vui lòng nhập Tên phòng máy phụ trách.", "TouchTech Lab", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        GoogleEmail = email;
        DisplayName = name;
        RoomName = room;
        SchoolName = school;
        Province = province;

        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
