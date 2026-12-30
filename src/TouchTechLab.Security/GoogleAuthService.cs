using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TouchTechLab.Core.Models;

namespace TouchTechLab.Security;

public sealed record GoogleUserInfo(string SubjectId, string Email, string DisplayName);

/// <summary>
/// RFC 7636 PKCE + Loopback OAuth 2.0 Google Sign-In for TouchTech Lab Teacher Desktop,
/// plus optional Cloud Registry sync (Firebase Realtime DB / REST JSON) for multi-school Admin tracking.
/// </summary>
public sealed class GoogleAuthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public async Task<GoogleUserInfo> SignInWithGoogleAsync(
        string clientId,
        string? clientSecret = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new InvalidOperationException("Chưa cấu hình Google OAuth Client ID.");
        }

        int port = GetFreeLoopbackPort();
        string redirectUri = $"http://127.0.0.1:{port}/callback/";
        string state = GenerateRandomBase64Url(16);
        string codeVerifier = GenerateRandomBase64Url(32);
        string codeChallenge = Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));

        string authUrl =
            "https://accounts.google.com/o/oauth2/v2/auth" +
            $"?client_id={Uri.EscapeDataString(clientId.Trim())}" +
            $"&redirect_uri={Uri.EscapeDataString(redirectUri)}" +
            "&response_type=code" +
            "&scope=openid%20email%20profile" +
            $"&state={Uri.EscapeDataString(state)}" +
            $"&code_challenge={Uri.EscapeDataString(codeChallenge)}" +
            "&code_challenge_method=S256" +
            "&prompt=select_account";

        using var listener = new HttpListener();
        listener.Prefixes.Add(redirectUri);
        listener.Start();

        Process.Start(new ProcessStartInfo { FileName = authUrl, UseShellExecute = true });

        var ctxTask = listener.GetContextAsync();
        using var reg = ct.Register(() => { try { listener.Stop(); } catch { } });
        var ctx = await ctxTask.ConfigureAwait(false);

        string? code = ctx.Request.QueryString["code"];
        string? returnedState = ctx.Request.QueryString["state"];
        string? error = ctx.Request.QueryString["error"];

        string html = string.IsNullOrEmpty(error) && !string.IsNullOrEmpty(code)
            ? "<html><meta charset='utf-8'><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px;background:#F8F7F2;color:#292524'><h2 style='color:#9B3F26'>Đăng nhập Google thành công!</h2><p>Bạn có thể đóng tab trình duyệt này và quay lại phần mềm <b>TouchTech Lab</b>.</p></body></html>"
            : $"<html><meta charset='utf-8'><body style='font-family:Segoe UI,sans-serif;text-align:center;padding:48px;background:#F8F7F2;color:#DC2626'><h2>Đăng nhập thất bại</h2><p>{WebUtility.HtmlEncode(error ?? "Thiếu mã xác thực")}</p></body></html>";
        byte[] respBytes = Encoding.UTF8.GetBytes(html);
        ctx.Response.ContentType = "text/html; charset=utf-8";
        ctx.Response.ContentLength64 = respBytes.Length;
        await ctx.Response.OutputStream.WriteAsync(respBytes, ct).ConfigureAwait(false);
        ctx.Response.Close();
        listener.Stop();

        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code) || returnedState != state)
        {
            throw new InvalidOperationException($"Xác thực Google không thành công ({error ?? "state mismatch"}).");
        }

        var tokenForm = new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = clientId.Trim(),
            ["redirect_uri"] = redirectUri,
            ["code_verifier"] = codeVerifier,
            ["grant_type"] = "authorization_code"
        };
        if (!string.IsNullOrWhiteSpace(clientSecret))
        {
            tokenForm["client_secret"] = clientSecret.Trim();
        }

        using var tokenResp = await Http.PostAsync("https://oauth2.googleapis.com/token", new FormUrlEncodedContent(tokenForm), ct).ConfigureAwait(false);
        string tokenJson = await tokenResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!tokenResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Lỗi đổi mã Google OAuth ({(int)tokenResp.StatusCode}): {tokenJson}");
        }

        using var tokenDoc = JsonDocument.Parse(tokenJson);
        string accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString() ?? string.Empty;

        using var userReq = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/oauth2/v3/userinfo");
        userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var userResp = await Http.SendAsync(userReq, ct).ConfigureAwait(false);
        string userJson = await userResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        userResp.EnsureSuccessStatusCode();

        using var userDoc = JsonDocument.Parse(userJson);
        string sub = userDoc.RootElement.TryGetProperty("sub", out var sp) ? (sp.GetString() ?? "") : "";
        string email = userDoc.RootElement.TryGetProperty("email", out var ep) ? (ep.GetString() ?? "") : "";
        string name = userDoc.RootElement.TryGetProperty("name", out var np) ? (np.GetString() ?? email) : email;
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new InvalidOperationException("Không lấy được địa chỉ email từ tài khoản Google.");
        }

        return new GoogleUserInfo(sub, email, name);
    }

    public async Task SyncTeacherToCloudAsync(string cloudBaseUrl, UserAccount account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(cloudBaseUrl)) return;
        try
        {
            string url = $"{cloudBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(account.UserId)}.json";
            var payload = new
            {
                account.UserId,
                account.Username,
                account.DisplayName,
                account.GoogleEmail,
                account.AssignedRoomName,
                account.SchoolName,
                account.Province,
                account.MaxManagedLabs,
                Role = account.Role.ToString(),
                account.IsActive,
                account.CreatedAtUtc,
                account.LastLoginAtUtc
            };
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            using var _ = await Http.PutAsync(url, content, ct).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task<List<UserAccount>> FetchCloudTeachersAsync(string cloudBaseUrl, CancellationToken ct = default)
    {
        var list = new List<UserAccount>();
        if (string.IsNullOrWhiteSpace(cloudBaseUrl)) return list;
        try
        {
            string url = $"{cloudBaseUrl.TrimEnd('/')}.json";
            string json = await Http.GetStringAsync(url, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json) || json.Trim() == "null") return list;

            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return list;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                var el = prop.Value;
                if (el.ValueKind != JsonValueKind.Object) continue;
                string GetStr(string name) => el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";
                list.Add(new UserAccount
                {
                    UserId = string.IsNullOrWhiteSpace(GetStr("UserId")) ? prop.Name : GetStr("UserId"),
                    Username = GetStr("Username"),
                    DisplayName = GetStr("DisplayName"),
                    GoogleEmail = GetStr("GoogleEmail"),
                    AssignedRoomName = string.IsNullOrWhiteSpace(GetStr("AssignedRoomName")) ? "PHONG-MAY-01" : GetStr("AssignedRoomName"),
                    SchoolName = GetStr("SchoolName"),
                    Province = GetStr("Province"),
                    MaxManagedLabs = el.TryGetProperty("MaxManagedLabs", out var ml) && ml.TryGetInt32(out int mli) ? Math.Max(1, mli) : 1,
                    IsActive = !el.TryGetProperty("IsActive", out var ia) || ia.GetBoolean(),
                    CreatedAtUtc = el.TryGetProperty("CreatedAtUtc", out var ca) && DateTime.TryParse(ca.GetString(), out var dt) ? dt.ToUniversalTime() : DateTime.UtcNow
                });
            }
        }
        catch { }
        return list;
    }

    private static int GetFreeLoopbackPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }

    private static string GenerateRandomBase64Url(int bytes) => Base64UrlEncode(RandomNumberGenerator.GetBytes(bytes));

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
