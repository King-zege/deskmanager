using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;

namespace DeskManager.Core.Application;

public sealed record TimelineNodeInput(
    Guid Id,
    string Title,
    string? Description,
    DateTimeOffset? PlannedStart,
    string? PlannedStartTimeZoneId,
    DateTimeOffset? DueAt,
    string? DueAtTimeZoneId,
    NodeStatus Status,
    int Position);

public sealed record ConfirmedTaskDraft(
    string Title,
    string? Description,
    string? NotesMarkdown,
    DateTimeOffset? Deadline,
    string? DeadlineTimeZoneId,
    Urgency Urgency,
    IReadOnlyList<TimelineNodeInput> TimelineNodes);

public sealed record TaskUpdate(
    Guid TaskId,
    long ExpectedVersion,
    string Title,
    string? Description,
    string? NotesMarkdown,
    DateTimeOffset? Deadline,
    string? DeadlineTimeZoneId,
    Urgency Urgency,
    IReadOnlyList<TimelineNodeInput> TimelineNodes);

public interface ITaskService
{
    Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken);
    Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken);
    Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken);
    Task CancelAsync(Guid taskId, CancellationToken cancellationToken);
    Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken);
    Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed record ArchiveQuery(
    string? Text,
    ArchiveOutcome? Outcome,
    Urgency? Urgency,
    DateTimeOffset? ArchivedFromUtc,
    DateTimeOffset? ArchivedToUtc,
    int Offset,
    int Limit);

public sealed record ArchivedTaskSummary(
    Guid Id,
    string Title,
    ArchiveOutcome Outcome,
    Urgency Urgency,
    DateTimeOffset ArchivedAtUtc);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount);

public interface IArchiveService
{
    Task<PagedResult<ArchivedTaskSummary>> SearchAsync(ArchiveQuery query, CancellationToken cancellationToken);
    Task<TaskDetails> GetAsync(Guid taskId, CancellationToken cancellationToken);
}

public interface IActiveTaskQuery
{
    Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken);
}
