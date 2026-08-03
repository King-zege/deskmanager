using DeskManager.Core.Domain;

namespace DeskManager.Infrastructure.Persistence;

internal sealed class TaskEntity
{
    public Guid Id { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public string? NotesMarkdown { get; set; }
    public DateTimeOffset? DeadlineUtc { get; set; }
    public string? DeadlineTimeZoneId { get; set; }
    public Urgency Urgency { get; set; }
    public TaskLifecycle Lifecycle { get; set; }
    public ArchiveOutcome? ArchiveOutcome { get; set; }
    public DateTimeOffset? ArchivedAtUtc { get; set; }
    public decimal? ManualRank { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long Version { get; set; }
    public List<TimelineNodeEntity> TimelineNodes { get; } = [];
    public List<TaskChangeEventEntity> ChangeEvents { get; } = [];
}

internal sealed class TimelineNodeEntity
{
    public Guid Id { get; set; }
    public Guid TaskId { get; set; }
    public required string Title { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset? PlannedStartUtc { get; set; }
    public string? PlannedStartTimeZoneId { get; set; }
    public DateTimeOffset? DueAtUtc { get; set; }
    public string? DueAtTimeZoneId { get; set; }
    public NodeStatus Status { get; set; }
    public int Position { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public TaskEntity? Task { get; set; }
}

internal sealed class TaskChangeEventEntity
{
    public Guid Id { get; set; }
    public Guid TaskId { get; set; }
    public required string EventType { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public ChangeSource Source { get; set; }
    public required string SafeChangesJson { get; set; }
    public Guid CorrelationId { get; set; }
    public TaskEntity? Task { get; set; }
}

internal sealed class ResourceEntity
{
    public Guid Id { get; set; }
    public Guid TaskId { get; set; }
    public ResourceKind Kind { get; set; }
    public required string DisplayName { get; set; }
    public string? Url { get; set; }
    public string? OriginalPath { get; set; }
    public string? ManagedRelativePath { get; set; }
    public string? MimeType { get; set; }
    public long? SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public DateTimeOffset? LastKnownModifiedAtUtc { get; set; }
    public ResourceAvailability Availability { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public TaskEntity? Task { get; set; }
}

internal sealed class ReminderEntity
{
    public Guid Id { get; set; }
    public Guid TaskId { get; set; }
    public long OffsetTicks { get; set; }
    public DateTimeOffset ScheduledAtUtc { get; set; }
    public required string Tag { get; set; }
    public required string Group { get; set; }
    public ReminderDeliveryState DeliveryState { get; set; }
    public DateTimeOffset? LastReconciledAtUtc { get; set; }
    public string? FailureCategory { get; set; }
    public TaskEntity? Task { get; set; }
}

internal sealed class AppSettingsEntity
{
    public int Id { get; set; }
    public SortMode SortMode { get; set; }
    public bool? StartupEnabled { get; set; }
    public required string DefaultReminderOffsetsJson { get; set; }
    public string? ProviderBaseUrl { get; set; }
    public string? ModelId { get; set; }
    public string? CredentialResourceIdentifier { get; set; }
    public int ProviderTimeoutSeconds { get; set; } = 60;
    public bool ProviderDevelopmentMode { get; set; }
    public bool FirstRunCompleted { get; set; }
    public bool IslandPaused { get; set; }
}

internal sealed class PlanningSessionEntity
{
    public Guid Id { get; set; }
    public required string ProviderHost { get; set; }
    public required string ModelId { get; set; }
    public required string UserInput { get; set; }
    public PlanningStatus Status { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? FinishedAtUtc { get; set; }
    public int RepairAttempts { get; set; }
    public string? ErrorCategory { get; set; }
    public DateTimeOffset? ConfirmedAtUtc { get; set; }
    public string? ProposalTitle { get; set; }
    public string? ProposalSummary { get; set; }
    public Urgency? ProposalUrgency { get; set; }
    public DateTimeOffset? ProposalDeadlineUtc { get; set; }
    public required string ProposalWarningsJson { get; set; }
    public string? FinalTitle { get; set; }
    public string? FinalDescription { get; set; }
    public string? FinalNotesMarkdown { get; set; }
    public DateTimeOffset? FinalDeadlineUtc { get; set; }
    public string? FinalDeadlineTimeZoneId { get; set; }
    public Urgency? FinalUrgency { get; set; }
}

internal sealed class PlanningDraftNodeEntity
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public required string TempId { get; set; }
    public string? ModelTitle { get; set; }
    public string? ModelDescription { get; set; }
    public DateTimeOffset? ModelPlannedStartUtc { get; set; }
    public DateTimeOffset? ModelDueAtUtc { get; set; }
    public required string FinalTitle { get; set; }
    public string? FinalDescription { get; set; }
    public DateTimeOffset? FinalPlannedStartUtc { get; set; }
    public string? FinalPlannedStartTimeZoneId { get; set; }
    public DateTimeOffset? FinalDueAtUtc { get; set; }
    public string? FinalDueAtTimeZoneId { get; set; }
    public int Position { get; set; }
    public DraftDecision Decision { get; set; }
}

internal sealed class PlanningResourceApprovalEntity
{
    public Guid SessionId { get; set; }
    public Guid ResourceId { get; set; }
}
