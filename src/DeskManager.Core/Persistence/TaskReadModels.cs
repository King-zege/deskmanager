using DeskManager.Core.Domain;

namespace DeskManager.Core.Persistence;

public sealed record TimelineNodeDetails(
    Guid Id,
    Guid TaskId,
    string Title,
    string? Description,
    DateTimeOffset? PlannedStartUtc,
    string? PlannedStartTimeZoneId,
    DateTimeOffset? DueAtUtc,
    string? DueAtTimeZoneId,
    NodeStatus Status,
    int Position,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record TaskDetails(
    Guid Id,
    string Title,
    string? Description,
    string? NotesMarkdown,
    DateTimeOffset? DeadlineUtc,
    string? DeadlineTimeZoneId,
    Urgency Urgency,
    TaskLifecycle Lifecycle,
    ArchiveOutcome? ArchiveOutcome,
    DateTimeOffset? ArchivedAtUtc,
    decimal? ManualRank,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    long Version,
    IReadOnlyList<TimelineNodeDetails> TimelineNodes);

public sealed record TaskSummary(
    Guid Id,
    string Title,
    DateTimeOffset? DeadlineUtc,
    Urgency Urgency,
    decimal? ManualRank,
    DateTimeOffset CreatedAtUtc,
    int CompletedNodes,
    int TotalNodes,
    string? NextIncompleteNodeTitle);
