using System.IO.Compression;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using TouchTechLab.Core.Models;
using TouchTechLab.Security;

namespace TouchTechLab.Agent.Core;

/// <summary>
/// Handles verified Auto-Update staging, SHA-256 + RSA-PSS signature checks,
/// configuration/data preservation, health checks, and automatic rollback on failure.
/// </summary>
public sealed class AutoUpdateManager
{
    private readonly string _installDir;
    private readonly string _stagingDir;
    private readonly string _backupDir;
    private readonly Func<string, bool>? _healthCheckCallback;

    public string CurrentVersion { get; private set; }

    public AutoUpdateManager(string installDir, string currentVersion, Func<string, bool>? healthCheckCallback = null)
    {
        _installDir = installDir;
        _stagingDir = Path.Combine(installDir, "_update_staging");
        _backupDir = Path.Combine(installDir, "_update_backup");
        CurrentVersion = currentVersion;
        _healthCheckCallback = healthCheckCallback;
        Directory.CreateDirectory(_installDir);
    }

    public (bool Succeeded, bool RolledBack, string Message) VerifyAndApply(
        UpdatePackageManifest manifest,
        string downloadedPackagePath,
        X509Certificate2? serverCertificate)
    {
        // 1. Verify SHA-256 integrity
        if (!PackageIntegrity.VerifyFileSha256(downloadedPackagePath, manifest.Sha256))
        {
            return (false, false, "Từ chối cập nhật: sai mã kiểm tra toàn vẹn SHA-256.");
        }

        // 2. Verify cryptographic signature if server cert is present
        if (serverCertificate is not null)
        {
            byte[] signedData = Encoding.UTF8.GetBytes($"{manifest.Component}|{manifest.Version}|{manifest.Sha256}");
            if (!LabCertificateAuthority.VerifyDataWithCertificate(serverCertificate, signedData, manifest.SignatureBase64))
            {
                return (false, false, "Từ chối cập nhật: chữ ký số của máy chủ không hợp lệ.");
            }
        }

        string appBinDir = Path.Combine(_installDir, "bin");
        Directory.CreateDirectory(appBinDir);

        // 3. Snapshot current stable binaries to backup directory (never touches data/config directory!)
        if (Directory.Exists(_backupDir)) Directory.Delete(_backupDir, recursive: true);
        CopyDirectory(appBinDir, _backupDir);

        string previousVersion = CurrentVersion;

        try
        {
            if (Directory.Exists(_stagingDir)) Directory.Delete(_stagingDir, recursive: true);
            Directory.CreateDirectory(_stagingDir);

            // Extract zip archive or copy payload
            if (downloadedPackagePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(downloadedPackagePath, _stagingDir, overwriteFiles: true);
            }
            else
            {
                File.Copy(downloadedPackagePath, Path.Combine(_stagingDir, Path.GetFileName(downloadedPackagePath)), overwrite: true);
            }

            CopyDirectory(_stagingDir, appBinDir);

            // 4. Post-apply health verification; rollback automatically if unhealthy
            bool healthy = _healthCheckCallback is null || _healthCheckCallback(appBinDir);
            if (!healthy)
            {
                Rollback(appBinDir);
                CurrentVersion = previousVersion;
                return (false, true, $"Bản cập nhật {manifest.Version} không vượt qua kiểm tra khởi chạy; đã tự động quay lại phiên bản ổn định {previousVersion}.");
            }

            CurrentVersion = manifest.Version;
            File.WriteAllText(Path.Combine(appBinDir, "version.txt"), manifest.Version);
            return (true, false, $"Cập nhật lên phiên bản {manifest.Version} thành công (giữ nguyên toàn bộ dữ liệu và cấu hình).");
        }
        catch (Exception ex)
        {
            Rollback(appBinDir);
            CurrentVersion = previousVersion;
            return (false, true, $"Lỗi trong quá trình cập nhật ({ex.Message}); đã quay lại phiên bản {previousVersion}.");
        }
    }

    private void Rollback(string appBinDir)
    {
        try
        {
            if (Directory.Exists(appBinDir)) Directory.Delete(appBinDir, recursive: true);
            if (Directory.Exists(_backupDir)) CopyDirectory(_backupDir, appBinDir);
        }
        catch { }
    }

    private static void CopyDirectory(string sourceDir, string targetDir)
    {
        Directory.CreateDirectory(targetDir);
        foreach (string file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string dest = Path.Combine(targetDir, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest, overwrite: true);
        }
    }
}
