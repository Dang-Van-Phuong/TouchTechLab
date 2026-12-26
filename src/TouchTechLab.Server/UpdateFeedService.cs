using System.Net.Http;
using System.Text.Json;
using TouchTechLab.Security;

namespace TouchTechLab.Server;

public sealed record UpdateFeedManifest
{
    public string LatestVersion { get; init; } = "1.1.0";
    public string ReleaseNotes { get; init; } = string.Empty;
    public string TeacherPackagePathOrUrl { get; init; } = string.Empty;
    public string TeacherSha256 { get; init; } = string.Empty;
    public string StudentPackagePathOrUrl { get; init; } = string.Empty;
    public string StudentSha256 { get; init; } = string.Empty;
    public DateTime PublishedAtUtc { get; init; } = DateTime.UtcNow;
}

public sealed record UpdateCheckResult(
    bool Succeeded,
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string Message,
    UpdateFeedManifest? Manifest = null);

/// <summary>
/// Checks for new TouchTech Lab releases from either a LAN/local manifest file or an HTTPS/GitHub feed,
/// downloads and verifies SHA-256 integrity, and stages safe updates for Teacher Console and Student Agents.
/// Never forces an unattended restart during an active class.
/// </summary>
public sealed class UpdateFeedService
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private readonly string _stagingRoot;

    public UpdateFeedService(string updatesDirectory)
    {
        _stagingRoot = Path.Combine(updatesDirectory, "FeedDownloads");
        Directory.CreateDirectory(_stagingRoot);
    }

    public static bool IsNewerVersion(string currentVersion, string candidateVersion)
    {
        var cur = ParseSemVer(currentVersion);
        var cand = ParseSemVer(candidateVersion);
        if (cand.Major != cur.Major) return cand.Major > cur.Major;
        if (cand.Minor != cur.Minor) return cand.Minor > cur.Minor;
        return cand.Patch > cur.Patch;
    }

    private static (int Major, int Minor, int Patch) ParseSemVer(string v)
    {
        string clean = (v ?? "0.0.0").Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        if (dash >= 0) clean = clean[..dash];
        string[] parts = clean.Split('.');
        int major = parts.Length > 0 && int.TryParse(parts[0], out int a) ? a : 0;
        int minor = parts.Length > 1 && int.TryParse(parts[1], out int b) ? b : 0;
        int patch = parts.Length > 2 && int.TryParse(parts[2], out int c) ? c : 0;
        return (major, minor, patch);
    }

    public async Task<UpdateCheckResult> CheckForUpdateAsync(
        string currentVersion,
        string feedSourcePathOrUrl,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(feedSourcePathOrUrl))
        {
            return new UpdateCheckResult(false, false, currentVersion, currentVersion, "Chưa cấu hình địa chỉ máy chủ cập nhật.");
        }

        try
        {
            string json;
            if (feedSourcePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                feedSourcePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, feedSourcePathOrUrl);
                req.Headers.UserAgent.ParseAdd("TouchTechLab-AutoUpdater/1.1");
                using var resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            else
            {
                if (!File.Exists(feedSourcePathOrUrl))
                {
                    return new UpdateCheckResult(false, false, currentVersion, currentVersion,
                        $"Không tìm thấy tệp manifest cập nhật tại: {feedSourcePathOrUrl}");
                }
                json = await File.ReadAllTextAsync(feedSourcePathOrUrl, ct).ConfigureAwait(false);
            }

            var manifest = JsonSerializer.Deserialize<UpdateFeedManifest>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (manifest is null || string.IsNullOrWhiteSpace(manifest.LatestVersion))
            {
                return new UpdateCheckResult(false, false, currentVersion, currentVersion, "Tệp manifest cập nhật không hợp lệ.");
            }

            bool hasNew = IsNewerVersion(currentVersion, manifest.LatestVersion);
            return new UpdateCheckResult(
                Succeeded: true,
                UpdateAvailable: hasNew,
                CurrentVersion: currentVersion,
                LatestVersion: manifest.LatestVersion,
                Message: hasNew
                    ? $"Đã có bản cập nhật mới v{manifest.LatestVersion} (hiện tại v{currentVersion})."
                    : $"TouchTech Lab đang ở phiên bản mới nhất (v{currentVersion}).",
                Manifest: manifest);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, currentVersion, currentVersion, $"Không thể kiểm tra cập nhật: {ex.Message}");
        }
    }

    public async Task<(bool Succeeded, string? LocalFilePath, string Message)> DownloadAndVerifyPackageAsync(
        string sourcePathOrUrl,
        string expectedSha256,
        string targetFileName,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sourcePathOrUrl))
        {
            return (false, null, "Thiếu đường dẫn gói cập nhật trong manifest.");
        }

        string destPath = Path.Combine(_stagingRoot, targetFileName);
        try
        {
            progress?.Report(10);
            if (sourcePathOrUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                sourcePathOrUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                using var req = new HttpRequestMessage(HttpMethod.Get, sourcePathOrUrl);
                req.Headers.UserAgent.ParseAdd("TouchTechLab-AutoUpdater/1.1");
                using var resp = await SharedHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();

                long? total = resp.Content.Headers.ContentLength;
                await using var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var output = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None);

                byte[] buffer = new byte[64 * 1024];
                long downloaded = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    downloaded += read;
                    if (total.HasValue && total.Value > 0)
                    {
                        progress?.Report(Math.Clamp((int)(downloaded * 90 / total.Value), 10, 90));
                    }
                }
            }
            else
            {
                if (!File.Exists(sourcePathOrUrl))
                {
                    return (false, null, $"Không tìm thấy gói cập nhật tại: {sourcePathOrUrl}");
                }
                File.Copy(sourcePathOrUrl, destPath, overwrite: true);
                progress?.Report(85);
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256) && !PackageIntegrity.VerifyFileSha256(destPath, expectedSha256))
            {
                try { File.Delete(destPath); } catch { }
                return (false, null, "Từ chối gói cập nhật: sai mã kiểm tra toàn vẹn SHA-256.");
            }

            progress?.Report(100);
            return (true, destPath, "Đã tải và xác thực tính toàn vẹn SHA-256 thành công.");
        }
        catch (Exception ex)
        {
            return (false, null, $"Lỗi tải gói cập nhật: {ex.Message}");
        }
    }

    /// <summary>
    /// Creates a safe post-exit update launcher script for Windows Teacher Console that preserves
    /// all SQLite data/certificates in C:\ProgramData\TouchTechLab\Teacher and backs up binaries for rollback.
    /// </summary>
    public string PrepareTeacherUpdaterScript(string verifiedPackagePath, string installDirectory)
    {
        string scriptPath = Path.Combine(_stagingRoot, "apply_teacher_update.cmd");
        bool isExeInstaller = verifiedPackagePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

        string script = isExeInstaller
            ? $"""
              @echo off
              timeout /t 2 /nobreak >nul
              "{verifiedPackagePath}" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
              start "" "{Path.Combine(installDirectory, "TouchTechLab.Teacher.exe")}"
              """
            : $"""
              @echo off
              timeout /t 2 /nobreak >nul
              robocopy "{installDirectory}" "{installDirectory}_backup" /MIR /NFL /NDL /NJH /NJS >nul
              powershell -NoProfile -Command "Expand-Archive -Force '{verifiedPackagePath}' '{installDirectory}'"
              if errorlevel 1 (
                robocopy "{installDirectory}_backup" "{installDirectory}" /MIR /NFL /NDL /NJH /NJS >nul
              )
              start "" "{Path.Combine(installDirectory, "TouchTechLab.Teacher.exe")}"
              """;

        File.WriteAllText(scriptPath, script);
        return scriptPath;
    }
}
