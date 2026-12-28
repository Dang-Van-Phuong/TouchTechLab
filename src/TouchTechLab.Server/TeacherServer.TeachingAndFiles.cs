using System.Security.Cryptography;
using TouchTechLab.Core.Enums;
using TouchTechLab.Core.Models;
using TouchTechLab.Protocol;
using TouchTechLab.Security;

namespace TouchTechLab.Server;

internal sealed class IncomingFileTransferState
{
    public FileTransferOfferDto Offer { get; init; } = null!;
    public string TempFilePath { get; init; } = string.Empty;
    public string FinalFilePath { get; init; } = string.Empty;
    public FileStream Stream { get; init; } = null!;
}

public sealed partial class TeacherServer
{
    // --- File Distribution & Homework Collection ---
    public async Task<List<CommandExecutionResult>> SendFilesToStudentsAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        IReadOnlyList<(string LocalFilePath, string RelativePath)> files,
        string destinationDirectoryOnStudent,
        bool createDirectoryIfMissing = true,
        CancellationToken ct = default,
        Action<int, string>? onProgress = null)
    {
        RbacPolicy.EnsurePermission(session, Permission.DistributeCollectFiles, "Gửi tệp/thư mục xuống máy học sinh");
        var ids = deviceIds.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var results = new List<CommandExecutionResult>();
        const int chunkSize = 128 * 1024;

        long totalBytesAll = 0;
        var loadedFiles = new List<(string RelativePath, byte[] Data, string Sha256)>();
        foreach (var (localPath, relativePath) in files)
        {
            byte[] data = await File.ReadAllBytesAsync(localPath, ct).ConfigureAwait(false);
            string sha256 = PackageIntegrity.ComputeBytesSha256(data);
            loadedFiles.Add((relativePath, data, sha256));
            totalBytesAll += Math.Max(1, data.LongLength) * Math.Max(1, ids.Count);
        }

        long sentBytesAll = 0;
        onProgress?.Invoke(0, $"Đang chuẩn bị gửi {loadedFiles.Count} tệp tới {ids.Count} máy...");

        foreach (var (relativePath, data, sha256) in loadedFiles)
        {
            var tasks = ids.Select(async deviceId =>
            {
                if (!_clients.TryGetValue(deviceId, out var conn) || !conn.IsConnected)
                {
                    long done = Interlocked.Add(ref sentBytesAll, Math.Max(1, data.LongLength));
                    int pct = (int)Math.Clamp(done * 100 / Math.Max(1, totalBytesAll), 0, 99);
                    onProgress?.Invoke(pct, $"Đang gửi '{relativePath}' ({pct}%)...");
                    return new CommandExecutionResult(deviceId, deviceId, false, "Máy ngoại tuyến.", DateTime.UtcNow);
                }

                string transferId = Guid.NewGuid().ToString("N");
                var offer = new FileTransferOfferDto(
                    transferId, "SendToStudent", relativePath, destinationDirectoryOnStudent,
                    createDirectoryIfMissing, data.LongLength, sha256);

                var offerAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.FileTransferOffer, offer, NextCorrelationId()),
                    TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
                if (!offerAck.Succeeded)
                {
                    Interlocked.Add(ref sentBytesAll, Math.Max(1, data.LongLength));
                    return new CommandExecutionResult(deviceId, conn.MachineName, false, offerAck.Message, DateTime.UtcNow);
                }

                int idx = 0;
                for (int offset = 0; offset < data.Length; offset += chunkSize)
                {
                    int len = Math.Min(chunkSize, data.Length - offset);
                    bool isLast = offset + len >= data.Length;
                    conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.FileTransferChunk,
                        new FileTransferChunkDto(transferId, idx++, Convert.ToBase64String(data, offset, len), isLast),
                        NextCorrelationId()));

                    long done = Interlocked.Add(ref sentBytesAll, len);
                    int pct = (int)Math.Clamp(done * 100 / Math.Max(1, totalBytesAll), 1, 99);
                    onProgress?.Invoke(pct, $"Đang gửi '{relativePath}' — {pct}% ({ids.Count} máy)");
                }
                if (data.Length == 0)
                {
                    conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.FileTransferChunk,
                        new FileTransferChunkDto(transferId, 0, string.Empty, true),
                        NextCorrelationId()));
                    Interlocked.Add(ref sentBytesAll, 1);
                }

                var doneAck = await conn.SendCommandAndWaitAckAsync(
                    ProtocolFrame.FromJson(MessageType.FileTransferComplete, new FileTransferCompleteDto(transferId, deviceId, true, sha256, "Verify"), NextCorrelationId()),
                    TimeSpan.FromSeconds(20), ct).ConfigureAwait(false);

                _db.RecordFileTransfer(new FileTransferRecord(
                    transferId, "SendToStudent", deviceId, conn.MachineName,
                    conn.LatestTelemetry?.LoggedInUser ?? string.Empty,
                    relativePath, destinationDirectoryOnStudent, data.LongLength, sha256,
                    doneAck.Succeeded, doneAck.Message, DateTime.UtcNow));

                return new CommandExecutionResult(deviceId, conn.MachineName, doneAck.Succeeded, doneAck.Message, DateTime.UtcNow);
            });

            results.AddRange(await Task.WhenAll(tasks).ConfigureAwait(false));
        }

        int okCount = results.Count(r => r.Succeeded);
        onProgress?.Invoke(100, $"Hoàn tất gửi tệp: {okCount}/{results.Count} thành công (100%).");
        LogAudit(session, "SendFiles", $"{ids.Count} máy, {files.Count} tệp", true, $"Dest={destinationDirectoryOnStudent}");
        return results;
    }

    public Task<List<CommandExecutionResult>> SendFolderToStudentsAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string localFolderPath,
        string destinationDirectoryOnStudent,
        CancellationToken ct = default)
    {
        if (!Directory.Exists(localFolderPath))
        {
            throw new DirectoryNotFoundException($"Không tìm thấy thư mục: {localFolderPath}");
        }

        var files = Directory.GetFiles(localFolderPath, "*", SearchOption.AllDirectories)
            .Select(f => (f, Path.GetRelativePath(localFolderPath, f)))
            .ToList();

        return SendFilesToStudentsAsync(session, deviceIds, files, destinationDirectoryOnStudent, true, ct);
    }

    public Task<List<CommandExecutionResult>> CollectHomeworkAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        string sourceDirectoryOnStudent,
        string searchPattern = "*",
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.DistributeCollectFiles, "Thu bài tập từ máy học sinh");
        var req = new CollectFilesRequestDto(Guid.NewGuid().ToString("N"), sourceDirectoryOnStudent, searchPattern);
        LogAudit(session, "CollectHomework", $"{deviceIds.Count()} máy", true, $"Source={sourceDirectoryOnStudent}");
        return DispatchCommandAsync(deviceIds, MessageType.CollectFilesRequest, req, ct: ct);
    }

    private void HandleIncomingFileOffer(ConnectedStudentClient client, FileTransferOfferDto offer)
    {
        string safeMachine = SanitizeFileName(client.MachineName);
        string safeStudent = SanitizeFileName(string.IsNullOrWhiteSpace(offer.StudentName)
            ? (client.LatestTelemetry?.LoggedInUser ?? "HocSinh")
            : offer.StudentName);

        string targetFolder = Path.Combine(_options.CollectedHomeworkDirectory, $"{safeMachine}_{safeStudent}");
        string safeRel = offer.RelativePath.Replace("..", "_").TrimStart('/', '\\');
        string finalPath = Path.Combine(targetFolder, safeRel);
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);

        string tempPath = finalPath + ".part";
        var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None);
        _incomingFiles[offer.TransferId] = new IncomingFileTransferState
        {
            Offer = offer,
            TempFilePath = tempPath,
            FinalFilePath = finalPath,
            Stream = fs
        };
    }

    private async Task HandleIncomingFileChunkAsync(ConnectedStudentClient client, FileTransferChunkDto chunk, CancellationToken ct)
    {
        if (!_incomingFiles.TryGetValue(chunk.TransferId, out var state)) return;
        if (!string.IsNullOrEmpty(chunk.DataBase64))
        {
            byte[] bytes = Convert.FromBase64String(chunk.DataBase64);
            await state.Stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        }

        if (chunk.IsLastChunk)
        {
            _incomingFiles.TryRemove(chunk.TransferId, out _);
            await state.Stream.DisposeAsync().ConfigureAwait(false);

            string actualSha = PackageIntegrity.ComputeFileSha256(state.TempFilePath);
            bool ok = string.Equals(actualSha, state.Offer.Sha256, StringComparison.OrdinalIgnoreCase);
            if (ok)
            {
                File.Move(state.TempFilePath, state.FinalFilePath, overwrite: true);
            }
            else
            {
                try { File.Delete(state.TempFilePath); } catch { }
            }

            _db.RecordFileTransfer(new FileTransferRecord(
                state.Offer.TransferId,
                state.Offer.Direction,
                client.DeviceId,
                client.MachineName,
                state.Offer.StudentName ?? client.LatestTelemetry?.LoggedInUser ?? "HocSinh",
                state.Offer.RelativePath,
                state.FinalFilePath,
                state.Offer.TotalSizeBytes,
                actualSha,
                ok,
                ok ? "Thu/nộp bài thành công (SHA-256 hợp lệ)." : "Sai mã kiểm tra SHA-256.",
                DateTime.UtcNow));
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        return new string(chars).Trim();
    }

    // --- Teaching Support ---
    public Task<List<CommandExecutionResult>> RequestAttendanceAsync(AuthenticatedSession session, string labId, string prompt = "Vui lòng điểm danh đầu giờ học", CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Điểm danh học sinh");
        var ids = GetDevices(labId).Where(d => d.Status != MachineStatus.Offline).Select(d => d.DeviceId).ToList();
        return DispatchCommandAsync(ids, MessageType.AttendanceRequest, new AttendanceRequestDto(Guid.NewGuid().ToString("N"), labId, prompt), ct: ct);
    }

    public StudentDevice? PickRandomOnlineStudent(AuthenticatedSession session, string labId)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Chọn ngẫu nhiên học sinh");
        var online = GetDevices(labId).Where(d => d.Status == MachineStatus.Online || d.Status == MachineStatus.Locked).ToList();
        if (online.Count == 0) return null;
        int idx = RandomNumberGenerator.GetInt32(online.Count);
        return online[idx];
    }

    public async Task<List<MachineGroup>> CreateBalancedGroupsAsync(
        AuthenticatedSession session,
        string labId,
        int groupCount,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Chia nhóm học sinh");
        var devices = GetDevices(labId);
        int actualGroups = Math.Clamp(groupCount, 1, Math.Max(1, devices.Count));
        var groups = new List<MachineGroup>();

        for (int g = 0; g < actualGroups; g++)
        {
            groups.Add(new MachineGroup
            {
                LabId = labId,
                Name = $"Nhóm {g + 1}"
            });
        }

        for (int i = 0; i < devices.Count; i++)
        {
            var grp = groups[i % actualGroups];
            grp.DeviceIds.Add(devices[i].DeviceId);
        }

        var finalized = new List<MachineGroup>();
        foreach (var grp in groups)
        {
            var withLeader = grp with { LeaderDeviceId = grp.DeviceIds.FirstOrDefault() };
            _db.UpsertGroup(withLeader);
            finalized.Add(withLeader);

            var memberNames = withLeader.DeviceIds
                .Select(id => devices.FirstOrDefault(d => d.DeviceId == id)?.MachineName ?? id)
                .ToList();

            foreach (string id in withLeader.DeviceIds)
            {
                if (_clients.TryGetValue(id, out var conn) && conn.IsConnected)
                {
                    var dto = new GroupAssignmentDto(labId, withLeader.Name, id == withLeader.LeaderDeviceId, memberNames);
                    conn.TryEnqueue(ProtocolFrame.FromJson(MessageType.GroupAssignmentPacket, dto, NextCorrelationId()));
                }
            }
        }
        await Task.CompletedTask;
        return finalized;
    }

    public Task<List<CommandExecutionResult>> SendChatMessageAsync(
        AuthenticatedSession session,
        string labId,
        IEnumerable<string> deviceIds,
        string content,
        bool isAnnouncement = false,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Gửi tin nhắn / Thông báo");
        var msg = new ChatMessage(Guid.NewGuid().ToString("N"), labId, session.UserId, session.DisplayName, null, content, isAnnouncement, DateTime.UtcNow);
        var list = _chatHistory.GetOrAdd(labId, _ => new List<ChatMessage>());
        lock (list) list.Add(msg);
        ChatMessageReceived?.Invoke(msg);
        return DispatchCommandAsync(deviceIds, MessageType.ChatMessagePacket, msg, ct: ct);
    }

    public Task<List<CommandExecutionResult>> DispatchPollAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        PollDefinition poll,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Tạo khảo sát / bình chọn");
        _polls[poll.PollId] = poll;
        return DispatchCommandAsync(deviceIds, MessageType.PollDispatch, poll, ct: ct);
    }

    public IReadOnlyList<PollResponse> GetPollResponses(string pollId)
    {
        if (!_pollResponses.TryGetValue(pollId, out var list)) return Array.Empty<PollResponse>();
        lock (list) return list.ToList();
    }

    public Task<List<CommandExecutionResult>> AwardStudentAsync(
        AuthenticatedSession session,
        string deviceId,
        string studentName,
        int points,
        string reason,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Khen thưởng học sinh");
        var reward = new StudentReward(Guid.NewGuid().ToString("N"), deviceId, studentName, points, reason, session.DisplayName, DateTime.UtcNow);
        var list = _rewards.GetOrAdd(deviceId, _ => new List<StudentReward>());
        lock (list) list.Add(reward);
        return DispatchCommandAsync(new[] { deviceId }, MessageType.RewardNotification, reward, ct: ct);
    }

    public void SaveLessonPlan(AuthenticatedSession session, LessonPlanItem plan)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Quản lý kế hoạch bài học");
        var list = _lessonPlans.GetOrAdd(plan.LabId, _ => new List<LessonPlanItem>());
        lock (list)
        {
            list.RemoveAll(x => x.LessonId == plan.LessonId);
            list.Add(plan);
        }
    }

    public IReadOnlyList<LessonPlanItem> GetLessonPlans(string labId)
    {
        if (!_lessonPlans.TryGetValue(labId, out var list)) return Array.Empty<LessonPlanItem>();
        lock (list) return list.ToList();
    }

    public IReadOnlyList<HelpRequest> GetHelpRequests() => _helpRequests.Values.OrderByDescending(h => h.CreatedAtUtc).ToList();

    public void ResolveHelpRequest(AuthenticatedSession session, string requestId)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Xử lý yêu cầu trợ giúp");
        if (_helpRequests.TryGetValue(requestId, out var req))
        {
            _helpRequests[requestId] = req with { IsResolved = true, ResolvedAtUtc = DateTime.UtcNow };
        }
    }

    // --- Quizzes, Auto-Grading & Excel Export ---
    public Task<List<CommandExecutionResult>> DispatchQuizAsync(
        AuthenticatedSession session,
        IEnumerable<string> deviceIds,
        QuizDefinition quiz,
        CancellationToken ct = default)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Phát bài kiểm tra trắc nghiệm");
        _db.SaveQuiz(quiz);
        // Strip correct answers before sending to students!
        var studentQuiz = quiz with
        {
            Questions = quiz.Questions.Select(q => q with { CorrectChoiceIndex = -1 }).ToList()
        };
        return DispatchCommandAsync(deviceIds, MessageType.QuizDispatch, studentQuiz, ct: ct);
    }

    public QuizSubmission GradeAndStoreQuizSubmission(QuizSubmission raw)
    {
        var quiz = _db.GetQuizzes().FirstOrDefault(q => q.QuizId == raw.QuizId);
        double score = 0;
        double maxScore = 0;
        if (quiz is not null)
        {
            foreach (var q in quiz.Questions)
            {
                maxScore += q.Points;
                if (raw.Answers.TryGetValue(q.QuestionId, out int chosen) && chosen == q.CorrectChoiceIndex)
                {
                    score += q.Points;
                }
            }
        }

        var graded = raw with
        {
            Score = Math.Round(score, 2),
            MaxScore = Math.Round(maxScore, 2),
            SubmittedAtUtc = DateTime.UtcNow
        };
        _db.SaveQuizSubmission(graded);
        return graded;
    }

    public void ExportQuizReportToExcel(AuthenticatedSession session, string quizId, string outputXlsxPath)
    {
        RbacPolicy.EnsurePermission(session, Permission.TeachingTools, "Xuất báo cáo Excel điểm kiểm tra");
        var quiz = _db.GetQuizzes().FirstOrDefault(q => q.QuizId == quizId)
            ?? throw new KeyNotFoundException($"Không tìm thấy bài kiểm tra '{quizId}'.");
        var subs = _db.GetQuizSubmissions(quizId);
        ExcelReportExporter.ExportQuizResults(outputXlsxPath, quiz, subs);
        LogAudit(session, "ExportQuizExcel", quiz.Title, true, $"Path={outputXlsxPath}, Count={subs.Count}");
    }

    public void BackupConfiguration(AuthenticatedSession session, string backupPath)
    {
        RbacPolicy.EnsurePermission(session, Permission.BackupRestore, "Sao lưu cấu hình hệ thống");
        _db.BackupTo(backupPath);
        LogAudit(session, "BackupDatabase", backupPath, true, "Sao lưu SQLite thành công");
    }

    public void RestoreConfiguration(AuthenticatedSession session, string backupPath)
    {
        RbacPolicy.EnsurePermission(session, Permission.BackupRestore, "Phục hồi cấu hình hệ thống");
        _db.RestoreFrom(backupPath);
        LogAudit(session, "RestoreDatabase", backupPath, true, "Phục hồi SQLite thành công");
    }
}
