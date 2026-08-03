using DeskManager.Core.Domain;

namespace DeskManager.Infrastructure.Backup;

internal sealed record TaskBackupDto(
    Guid Id, string Title, string? Description, string? NotesMarkdown, DateTimeOffset? DeadlineUtc,
    string? DeadlineTimeZoneId, Urgency Urgency, TaskLifecycle Lifecycle, ArchiveOutcome? ArchiveOutcome,
    DateTimeOffset? ArchivedAtUtc, decimal? ManualRank, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, long Version);

internal sealed record NodeBackupDto(
    Guid Id, Guid TaskId, string Title, string? Description, DateTimeOffset? PlannedStartUtc,
    string? PlannedStartTimeZoneId, DateTimeOffset? DueAtUtc, string? DueAtTimeZoneId,
    NodeStatus Status, int Position, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

internal sealed record ResourceBackupDto(
    Guid Id, Guid TaskId, ResourceKind Kind, string DisplayName, string? Url, string? OriginalPath,
    string? ManagedRelativePath, string? MimeType, long? SizeBytes, string? Sha256,
    DateTimeOffset? LastKnownModifiedAtUtc, ResourceAvailability Availability,
    DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc);

internal sealed record ReminderBackupDto(
    Guid Id, Guid TaskId, long OffsetTicks, DateTimeOffset ScheduledAtUtc, string Tag, string Group,
    ReminderDeliveryState DeliveryState, DateTimeOffset? LastReconciledAtUtc, string? FailureCategory);

internal sealed record ChangeEventBackupDto(
    Guid Id, Guid TaskId, string EventType, DateTimeOffset OccurredAtUtc, ChangeSource Source,
    string SafeChangesJson, Guid CorrelationId);

internal sealed record PlanningDraftNodeBackupDto(
    Guid Id, string TempId, string? ModelTitle, string? ModelDescription, DateTimeOffset? ModelPlannedStartUtc,
    DateTimeOffset? ModelDueAtUtc, string FinalTitle, string? FinalDescription, DateTimeOffset? FinalPlannedStartUtc,
    string? FinalPlannedStartTimeZoneId, DateTimeOffset? FinalDueAtUtc, string? FinalDueAtTimeZoneId,
    int Position, DraftDecision Decision);

internal sealed record PlanningHistoryBackupDto(
    Guid Id, string ProviderHost, string ModelId, string UserInput, PlanningStatus Status,
    DateTimeOffset StartedAtUtc, DateTimeOffset? FinishedAtUtc, int RepairAttempts, string? ErrorCategory,
    DateTimeOffset? ConfirmedAtUtc, string? ProposalTitle, string? ProposalSummary, Urgency? ProposalUrgency,
    DateTimeOffset? ProposalDeadlineUtc, string ProposalWarningsJson, string? FinalTitle, string? FinalDescription,
    string? FinalNotesMarkdown, DateTimeOffset? FinalDeadlineUtc, string? FinalDeadlineTimeZoneId,
    Urgency? FinalUrgency, IReadOnlyList<PlanningDraftNodeBackupDto> Nodes, IReadOnlyList<Guid> ApprovedResourceIds);
