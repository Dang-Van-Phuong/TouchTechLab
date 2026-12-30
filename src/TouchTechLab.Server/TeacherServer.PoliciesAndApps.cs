using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Security;

namespace TouchTechLab.Server;

public sealed partial class TeacherServer
{
    private void PersistDevicePolicyTransform(IEnumerable<string> deviceIds, Func<PolicySnapshot, long, PolicySnapshot> transform)
    {
        long epoch = NextPolicyEpoch();
        foreach (string id in deviceIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var found = _db.GetDeviceWithPolicy(id);
            if (found is null) continue;
            var updated = transform(found.Value.Policy, epoch) with
            {
                PolicyEpoch = epoch,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _db.UpdateDevicePolicy(id, updated);
        }
    }

    // --- Internet Policy (Always preserves LAN) ---
    public Task<List<CommandExecutionResult>> ApplyInternetPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        InternetPolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageInternet, "Cập nhật chính sách Internet");
        var safePolicy = policy with { PreserveTeacherLanConnection = true };
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { Internet = safePolicy });
        LogAudit(session, "ApplyInternetPolicy", $"{ids.Count} máy", true, $"Mode={safePolicy.Mode}, PreserveLAN=true");
        return DispatchCommandAsync(ids, MessageType.ApplyInternetPolicy, safePolicy, ct: ct);
    }

    // --- Application Policy ---
    public Task<List<CommandExecutionResult>> ApplyApplicationPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        ApplicationPolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageApplications, "Cập nhật chính sách ứng dụng");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { Applications = policy });
        LogAudit(session, "ApplyApplicationPolicy", $"{ids.Count} máy", true, $"Mode={policy.Mode}, BlockPortable={policy.BlockPortableApps}");
        return DispatchCommandAsync(ids, MessageType.ApplyApplicationPolicy, policy, ct: ct);
    }

    public Task<List<CommandExecutionResult>> QueryProcessesAsync(AuthenticatedSession session, IEnumerable<string> deviceIds, CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageApplications, "Xem ứng dụng đang chạy");
        return DispatchCommandAsync(deviceIds, MessageType.QueryProcessesRequest, new { }, ct: ct);
    }

    public Task<List<CommandExecutionResult>> QueryInstalledSoftwareAsync(AuthenticatedSession session, IEnumerable<string> deviceIds, CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageApplications, "Xem phần mềm đã cài đặt");
        return DispatchCommandAsync(deviceIds, MessageType.QueryInstalledSoftwareRequest, new { }, ct: ct);
    }

    // --- Drive C & Drive D Install Restriction Policy (Mandatory) ---
    public Task<List<CommandExecutionResult>> ApplyInstallRestrictionPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        InstallRestrictionPolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageInstallRestrictions, "Chính sách chặn cài đặt ổ C & D");
        // Guarantee student document write access is ALWAYS preserved
        var safePolicy = policy with { PreserveDocumentWriteAccess = true };
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { InstallRestriction = safePolicy });
        LogAudit(session, "ApplyInstallRestrictionPolicy", $"{ids.Count} máy", true,
            $"Mode={safePolicy.Mode}, Enforcement={safePolicy.EnforcementMode}, Exceptions={safePolicy.Exceptions.Count}");
        return DispatchCommandAsync(ids, MessageType.ApplyInstallRestrictionPolicy, safePolicy, ct: ct);
    }

    public Task<List<CommandExecutionResult>> RollbackInstallRestrictionPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageInstallRestrictions, "Khôi phục chính sách chặn cài đặt ổ C/D");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        LogAudit(session, "RollbackInstallRestrictionPolicy", $"{ids.Count} máy", true, "Khôi phục chính sách trước đó");
        return DispatchCommandAsync(ids, MessageType.RollbackInstallRestrictionPolicy, new { }, ct: ct);
    }

    // --- Drive Freeze (Đóng băng ổ C / ổ D) ---
    public Task<List<CommandExecutionResult>> ApplyDriveFreezePolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        DriveFreezePolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageDriveFreeze, "Cấu hình đóng băng ổ đĩa C/D");
        var safeExclusions = TouchTechLab.Core.Policies.DriveFreezeCommandBuilder.GetEffectiveExclusions(policy).ToList();
        var safePolicy = policy with
        {
            ExclusionPaths = safeExclusions,
            PendingRebootRequired = policy.Backend == DriveFreezeBackend.UnifiedWriteFilter
        };
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { DriveFreeze = safePolicy });
        LogAudit(session, "ApplyDriveFreezePolicy", $"{ids.Count} máy", true,
            $"Mode={safePolicy.Mode}, Backend={safePolicy.Backend}, Thaw={safePolicy.ThawForMaintenance}, Exclusions={safeExclusions.Count}");
        return DispatchCommandAsync(ids, MessageType.ApplyDriveFreezePolicy, safePolicy, ct: ct);
    }

    public Task<List<CommandExecutionResult>> ClearDriveDAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageDriveFreeze, "Làm rỗng ổ đĩa D: máy học sinh");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        LogAudit(session, "ClearDriveD", $"{ids.Count} máy", true, "Xóa sạch dữ liệu người dùng trên ổ D:");
        return DispatchCommandAsync(ids, MessageType.ClearDriveD, new { }, ct: ct);
    }

    // --- Tamper Protection & Admin Exit Password (Chống tắt ứng dụng / Task Manager) ---
    public Task<List<CommandExecutionResult>> ApplyTamperProtectionPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        bool enabled,
        bool blockTaskManager,
        bool protectServiceStop,
        bool autoRelaunchTray,
        string? adminExitPlaintextPassword,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageTamperProtection, "Cấu hình chống tắt ứng dụng & mật khẩu thoát Admin");

        if (enabled && string.IsNullOrWhiteSpace(adminExitPlaintextPassword))
        {
            throw new InvalidOperationException("Vui lòng nhập mật khẩu quản trị viên dùng để thoát ứng dụng khi bật chế độ chống tắt.");
        }

        string? passwordHash = !string.IsNullOrWhiteSpace(adminExitPlaintextPassword)
            ? PasswordHasher.HashPassword(adminExitPlaintextPassword)
            : null;

        var policy = new TamperProtectionPolicy
        {
            Enabled = enabled,
            BlockTaskManager = enabled && blockTaskManager,
            ProtectServiceStop = enabled && protectServiceStop,
            AutoRelaunchTray = enabled && autoRelaunchTray,
            AdminExitPasswordHash = passwordHash,
            UpdatedAtUtc = DateTime.UtcNow
        };

        SaveDefaultTamperPolicy(policy);

        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { TamperProtection = policy });
        LogAudit(session, "ApplyTamperProtectionPolicy", $"{ids.Count} máy", true,
            $"Enabled={policy.Enabled}, BlockTaskMgr={policy.BlockTaskManager}, ProtectService={policy.ProtectServiceStop}, AutoRelaunch={policy.AutoRelaunchTray}");
        return DispatchCommandAsync(ids, MessageType.ApplyTamperProtectionPolicy, policy, ct: ct);
    }

    // --- Wallpaper Manager ---
    public WallpaperLibraryItem AddWallpaperToLibrary(
        AuthenticatedSession session,
        string sourceFilePath,
        string displayName,
        WallpaperFitStyle defaultFit = WallpaperFitStyle.Fill)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageWallpaper, "Thêm hình nền vào thư viện");
        string ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        if (ext is not (".jpg" or ".jpeg" or ".png"))
        {
            throw new InvalidOperationException("Chỉ hỗ trợ định dạng hình ảnh JPG, JPEG và PNG.");
        }

        string id = Guid.NewGuid().ToString("N");
        string destName = $"{id}{ext}";
        string destPath = Path.Combine(_options.WallpapersDirectory, destName);
        File.Copy(sourceFilePath, destPath, overwrite: true);

        string sha256 = PackageIntegrity.ComputeFileSha256(destPath);
        long size = new FileInfo(destPath).Length;
        var item = new WallpaperLibraryItem(id, displayName, Path.GetFileName(sourceFilePath), destPath, sha256, size, defaultFit, DateTime.UtcNow);
        _db.UpsertWallpaper(item);
        return item;
    }

    public Task<List<CommandExecutionResult>> ApplyWallpaperAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        WallpaperPolicy policy,
        string? imageFilePath = null,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageWallpaper, "Cài đặt hình nền hàng loạt");
        string? imageBase64 = null;
        var finalPolicy = policy;

        if (!policy.RestorePrevious && !string.IsNullOrWhiteSpace(imageFilePath))
        {
            string ext = Path.GetExtension(imageFilePath).ToLowerInvariant();
            if (ext is not (".jpg" or ".jpeg" or ".png"))
            {
                throw new InvalidOperationException("Chỉ hỗ trợ tệp hình nền JPG, JPEG, PNG.");
            }
            byte[] bytes = File.ReadAllBytes(imageFilePath);
            imageBase64 = Convert.ToBase64String(bytes);
            finalPolicy = policy with
            {
                FileName = Path.GetFileName(imageFilePath),
                Sha256 = PackageIntegrity.ComputeBytesSha256(bytes)
            };
        }

        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { Wallpaper = finalPolicy });
        LogAudit(session, "ApplyWallpaper", $"{ids.Count} máy", true,
            $"Fit={finalPolicy.FitStyle}, Lock={finalPolicy.LockWallpaperChanges}, Restore={finalPolicy.RestorePrevious}");

        return DispatchCommandAsync(ids, MessageType.ApplyWallpaperPolicy, new WallpaperApplyDto(finalPolicy, imageBase64), ct: ct);
    }

    // --- Browser Manager ---
    public Task<List<CommandExecutionResult>> ApplyBrowserPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        BrowserPolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageBrowser, "Cấu hình trình duyệt hàng loạt");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { Browser = policy });
        LogAudit(session, "ApplyBrowserPolicy", $"{ids.Count} máy", true,
            $"Homepage={policy.HomepageUrl}, Startups={policy.StartupUrls.Count}, Lock={policy.LockBrowserSettings}");
        return DispatchCommandAsync(ids, MessageType.ApplyBrowserPolicy, policy, ct: ct);
    }

    // --- Device Control Manager (NEVER blocks USB keyboards/mice) ---
    public Task<List<CommandExecutionResult>> ApplyDeviceControlPolicyAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        DeviceControlPolicy policy,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageDevicesHardware, "Quản lý thiết bị ngoại vi");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        PersistDevicePolicyTransform(ids, (p, _) => p with { Devices = policy });
        LogAudit(session, "ApplyDeviceControlPolicy", $"{ids.Count} máy", true,
            $"BlockUSB={policy.BlockUsbStorage}, BlockPrinter={policy.BlockPrinters}, BlockWebcam={policy.BlockWebcam}, MuteAudio={policy.MuteAudio}");
        return DispatchCommandAsync(ids, MessageType.ApplyDeviceControlPolicy, policy, ct: ct);
    }

    // --- Lab Mode Profiles ---
    public async Task<List<CommandExecutionResult>> ApplyLabModeAsync(
        AuthenticatedSession session,
        string labId,
        LabModeProfile profile,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageLabModes, $"Áp dụng chế độ phòng máy: {profile.Name}");
        var lab = _db.GetLabs().FirstOrDefault(l => l.LabId == labId);
        if (lab is not null)
        {
            _db.UpsertLab(lab with { ActiveMode = profile.Kind });
        }

        var devices = _db.GetAllDevicesWithPolicies(labId);
        var ids = devices.Select(d => d.Device.DeviceId).ToList();
        long epoch = NextPolicyEpoch();

        var results = new List<CommandExecutionResult>();
        foreach (var (dev, existingPolicy) in devices)
        {
            var newSnap = existingPolicy with
            {
                PolicyEpoch = epoch,
                Internet = profile.Internet with { PreserveTeacherLanConnection = true },
                Applications = profile.Applications,
                InstallRestriction = profile.InstallRestriction with { PreserveDocumentWriteAccess = true },
                Devices = profile.Devices,
                UpdatedAtUtc = DateTime.UtcNow
            };
            _db.UpdateDevicePolicy(dev.DeviceId, newSnap);
            if (_clients.TryGetValue(dev.DeviceId, out var conn) && conn.IsConnected)
            {
                var ack = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.SyncFullPolicySnapshot, newSnap, NextCorrelationId()),
                    TimeSpan.FromSeconds(10),
                    ct).ConfigureAwait(false);
                results.Add(new CommandExecutionResult(dev.DeviceId, dev.MachineName, ack.Succeeded, ack.Message, DateTime.UtcNow));
            }
            else
            {
                results.Add(new CommandExecutionResult(dev.DeviceId, dev.MachineName, false, "Ngoại tuyến (sẽ đồng bộ khi kết nối lại).", DateTime.UtcNow));
            }
        }

        LogAudit(session, "ApplyLabMode", $"{labId} ({ids.Count} máy)", true, $"Profile={profile.Name}");
        return results;
    }

    // --- Approved Software Deployment (Batched waves + SHA-256 + RSA-PSS signature) ---
    public ApprovedSoftwarePackage RegisterApprovedPackage(
        AuthenticatedSession session,
        string name,
        string version,
        string installerFilePath,
        string installerType,
        string silentInstallArgs,
        string silentUninstallArgs)
    {
        RbacPolicy.EnsurePermission(session, Permission.DeploySoftware, "Phê duyệt bộ cài phần mềm");
        if (!File.Exists(installerFilePath))
        {
            throw new FileNotFoundException("Không tìm thấy tệp bộ cài.", installerFilePath);
        }

        string pkgId = Guid.NewGuid().ToString("N");
        string destPath = Path.Combine(_options.PackagesDirectory, $"{pkgId}_{Path.GetFileName(installerFilePath)}");
        File.Copy(installerFilePath, destPath, overwrite: true);

        byte[] bytes = File.ReadAllBytes(destPath);
        string sha256 = PackageIntegrity.ComputeBytesSha256(bytes);
        string sig = LabCertificateAuthority.SignDataWithCertificate(_serverCert, System.Text.Encoding.UTF8.GetBytes($"{pkgId}|{version}|{sha256}"));

        var pkg = new ApprovedSoftwarePackage
        {
            PackageId = pkgId,
            Name = name,
            Version = version,
            InstallerFileName = Path.GetFileName(installerFilePath),
            InstallerType = installerType.ToUpperInvariant(),
            SilentInstallArgs = silentInstallArgs,
            SilentUninstallArgs = silentUninstallArgs,
            Sha256 = sha256,
            SignatureBase64 = sig,
            SizeBytes = bytes.LongLength,
            StoragePath = destPath,
            ApprovedBy = session.Username,
            ApprovedAtUtc = DateTime.UtcNow
        };
        _db.UpsertApprovedPackage(pkg);
        LogAudit(session, "ApproveSoftwarePackage", $"{name} {version}", true, $"SHA256={sha256}");
        return pkg;
    }

    public async Task<SoftwareDeploymentJob> DeploySoftwareInBatchesAsync(
        AuthenticatedSession session,
        ApprovedSoftwarePackage package,
        IEnumerable<string> deviceIds,
        string operation = "Install",
        int batchSize = 10,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.DeploySoftware, $"Triển khai phần mềm ({operation})");
        if (!File.Exists(package.StoragePath) || !PackageIntegrity.VerifyFileSha256(package.StoragePath, package.Sha256))
        {
            throw new InvalidOperationException("Kiểm tra tính toàn vẹn SHA-256 của bộ cài thất bại.");
        }

        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var job = new SoftwareDeploymentJob
        {
            PackageId = package.PackageId,
            PackageName = $"{package.Name} {package.Version}",
            Operation = operation,
            BatchSize = Math.Max(1, batchSize)
        };

        foreach (string id in ids)
        {
            job.DeviceStatuses[id] = new SoftwareDeploymentDeviceStatus(id, id, "Pending", 0, "Chờ đến lượt triển khai", DateTime.UtcNow);
        }
        _deploymentJobs[job.JobId] = job;

        byte[] fileBytes = await File.ReadAllBytesAsync(package.StoragePath, ct).ConfigureAwait(false);
        const int chunkSize = 128 * 1024;

        for (int i = 0; i < ids.Count; i += job.BatchSize)
        {
            var wave = ids.Skip(i).Take(job.BatchSize).ToList();
            var waveTasks = wave.Select(async deviceId =>
            {
                if (!_clients.TryGetValue(deviceId, out var conn) || !conn.IsConnected)
                {
                    job.DeviceStatuses[deviceId] = new SoftwareDeploymentDeviceStatus(deviceId, deviceId, "Failed", 0, "Máy ngoại tuyến", DateTime.UtcNow);
                    return;
                }

                job.DeviceStatuses[deviceId] = new SoftwareDeploymentDeviceStatus(deviceId, conn.MachineName, "Downloading", 10, "Đang truyền bộ cài đã phê duyệt", DateTime.UtcNow);
                var startAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.SoftwareDeployStart, new SoftwareDeployStartDto(job.JobId, package, operation), NextCorrelationId()),
                    TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                if (!startAck.Succeeded)
                {
                    job.DeviceStatuses[deviceId] = new SoftwareDeploymentDeviceStatus(deviceId, conn.MachineName, "Failed", 0, startAck.Message, DateTime.UtcNow);
                    return;
                }

                int chunkIdx = 0;
                for (int offset = 0; offset < fileBytes.Length; offset += chunkSize)
                {
                    int len = Math.Min(chunkSize, fileBytes.Length - offset);
                    bool isLast = offset + len >= fileBytes.Length;
                    string b64 = Convert.ToBase64String(fileBytes, offset, len);
                    conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.SoftwareDeployChunk, new SoftwareDeployChunkDto(job.JobId, chunkIdx++, b64, isLast), NextCorrelationId()));
                }

                var execAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.SoftwareDeployExecute, new { JobId = job.JobId }, NextCorrelationId()),
                    TimeSpan.FromSeconds(60), ct).ConfigureAwait(false);

                job.DeviceStatuses[deviceId] = new SoftwareDeploymentDeviceStatus(
                    deviceId, conn.MachineName,
                    execAck.Succeeded ? "Succeeded" : "Failed",
                    execAck.Succeeded ? 100 : 0,
                    execAck.Message,
                    DateTime.UtcNow);
            });

            await Task.WhenAll(waveTasks).ConfigureAwait(false);
        }

        LogAudit(session, $"SoftwareDeploy_{operation}", $"{ids.Count} máy", true, $"Package={package.Name} {package.Version}, BatchSize={job.BatchSize}");
        return job;
    }

    public SoftwareDeploymentJob? GetDeploymentJob(string jobId) =>
        _deploymentJobs.TryGetValue(jobId, out var j) ? j : null;

    // --- Auto Update (Signed, Integrity-checked, Manual trigger so never interrupts class) ---
    public UpdatePackageManifest PublishUpdatePackage(
        AuthenticatedSession session,
        string component,
        string version,
        string archiveFilePath,
        string releaseNotes)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageUpdates, "Phát hành gói cập nhật");
        byte[] bytes = File.ReadAllBytes(archiveFilePath);
        string sha256 = PackageIntegrity.ComputeBytesSha256(bytes);
        string destPath = Path.Combine(_options.UpdatesDirectory, $"{component}_{version}_{Path.GetFileName(archiveFilePath)}");
        File.Copy(archiveFilePath, destPath, overwrite: true);

        string sig = LabCertificateAuthority.SignDataWithCertificate(_serverCert, System.Text.Encoding.UTF8.GetBytes($"{component}|{version}|{sha256}"));
        var manifest = new UpdatePackageManifest
        {
            Component = component,
            Version = version,
            PackageFileName = Path.GetFileName(destPath),
            Sha256 = sha256,
            SignatureBase64 = sig,
            SizeBytes = bytes.LongLength,
            ReleaseNotes = releaseNotes,
            PublishedAtUtc = DateTime.UtcNow
        };
        LogAudit(session, "PublishUpdate", $"{component} {version}", true, $"SHA256={sha256}");
        return manifest;
    }

    public async Task<List<CommandExecutionResult>> DistributeAgentUpdateAsync(
        AuthenticatedSession session,
        UpdatePackageManifest manifest,
        IEnumerable<string> deviceIds,
        int batchSize = 10,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.ManageUpdates, "Phân phối cập nhật Student Agent");
        string fullPath = Path.Combine(_options.UpdatesDirectory, manifest.PackageFileName);
        if (!File.Exists(fullPath) || !PackageIntegrity.VerifyFileSha256(fullPath, manifest.Sha256))
        {
            throw new InvalidOperationException("Gói cập nhật không hợp lệ hoặc sai mã SHA-256.");
        }

        byte[] bytes = await File.ReadAllBytesAsync(fullPath, ct).ConfigureAwait(false);
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var results = new List<CommandExecutionResult>();
        const int chunkSize = 128 * 1024;

        for (int i = 0; i < ids.Count; i += Math.Max(1, batchSize))
        {
            var wave = ids.Skip(i).Take(Math.Max(1, batchSize)).ToList();
            var tasks = wave.Select(async id =>
            {
                if (!_clients.TryGetValue(id, out var conn) || !conn.IsConnected)
                {
                    return new CommandExecutionResult(id, id, false, "Máy ngoại tuyến.", DateTime.UtcNow);
                }

                var offerAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.AutoUpdateOffer, new AutoUpdateOfferDto(manifest, RequireManualRestart: false), NextCorrelationId()),
                    TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                if (!offerAck.Succeeded)
                {
                    return new CommandExecutionResult(id, conn.MachineName, false, offerAck.Message, DateTime.UtcNow);
                }

                int idx = 0;
                for (int offset = 0; offset < bytes.Length; offset += chunkSize)
                {
                    int len = Math.Min(chunkSize, bytes.Length - offset);
                    bool isLast = offset + len >= bytes.Length;
                    conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.AutoUpdateChunk,
                        new AutoUpdateChunkDto(manifest.Version, idx++, Convert.ToBase64String(bytes, offset, len), isLast),
                        NextCorrelationId()));
                }

                var applyAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.AutoUpdateApply, new { Version = manifest.Version }, NextCorrelationId()),
                    TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

                return new CommandExecutionResult(id, conn.MachineName, applyAck.Succeeded, applyAck.Message, DateTime.UtcNow);
            });

            results.AddRange(await Task.WhenAll(tasks).ConfigureAwait(false));
        }

        LogAudit(session, "DistributeUpdate", $"{ids.Count} máy", true, $"Version={manifest.Version}");
        return results;
    }
}
