namespace TouchTechLab.Core.Models;

public sealed record AttendanceRecord(
    string AttendanceId,
    string LabId,
    string DeviceId,
    string MachineName,
    string StudentName,
    string StudentCode,
    bool IsPresent,
    DateTime CheckedInAtUtc);

public sealed record ChatMessage(
    string MessageId,
    string LabId,
    string SenderId,
    string SenderName,
    string? TargetDeviceId,
    string Content,
    bool IsAnnouncement,
    DateTime SentAtUtc);

public sealed record HelpRequest(
    string RequestId,
    string DeviceId,
    string MachineName,
    string StudentName,
    string Message,
    bool IsResolved,
    DateTime CreatedAtUtc,
    DateTime? ResolvedAtUtc);

public sealed record PollDefinition(
    string PollId,
    string LabId,
    string Question,
    List<string> Options,
    bool IsSurvey,
    bool IsOpen,
    DateTime CreatedAtUtc);

public sealed record PollResponse(
    string PollId,
    string DeviceId,
    string StudentName,
    int SelectedOptionIndex,
    string? FreeTextAnswer,
    DateTime SubmittedAtUtc);

public sealed record StudentReward(
    string RewardId,
    string DeviceId,
    string StudentName,
    int Points,
    string Reason,
    string AwardedBy,
    DateTime AwardedAtUtc);

public sealed record LessonPlanItem(
    string LessonId,
    string LabId,
    string Title,
    string Objectives,
    List<string> Steps,
    List<string> ResourceFiles,
    DateTime UpdatedAtUtc);

public sealed record QuizQuestion(
    string QuestionId,
    string Prompt,
    List<string> Choices,
    int CorrectChoiceIndex,
    double Points);

public sealed record QuizDefinition(
    string QuizId,
    string LabId,
    string Title,
    string Description,
    List<QuizQuestion> Questions,
    DateTime CreatedAtUtc);

public sealed record QuizSubmission(
    string SubmissionId,
    string QuizId,
    string DeviceId,
    string MachineName,
    string StudentName,
    Dictionary<string, int> Answers,
    double Score,
    double MaxScore,
    DateTime SubmittedAtUtc);

public sealed record FileTransferRecord(
    string TransferId,
    string Direction, // "SendToStudent" | "CollectFromStudent" | "StudentSubmit"
    string DeviceId,
    string MachineName,
    string StudentName,
    string RelativePath,
    string DestinationPath,
    long SizeBytes,
    string Sha256,
    bool Succeeded,
    string Message,
    DateTime CompletedAtUtc);
