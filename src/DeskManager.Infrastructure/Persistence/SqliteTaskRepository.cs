using System.Text.Json;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Persistence;

public sealed class SqliteTaskRepository(DeskManagerDbContextFactory contextFactory, bool isReadOnly = false) : ITaskRepository
{
    public async Task InsertAsync(
        DeskTask task,
        IReadOnlyList<TaskChangeEvent> changeEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(changeEvents);
        EnsureWritable();

        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        context.Tasks.Add(Map(task));
        context.TaskChangeEvents.AddRange(changeEvents.Select(Map));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateAsync(
        DeskTask task,
        long expectedVersion,
        IReadOnlyList<TaskChangeEvent> changeEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(changeEvents);
        EnsureWritable();

        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var entity = await context.Tasks
            .Include(candidate => candidate.TimelineNodes)
            .SingleOrDefaultAsync(candidate => candidate.Id == task.Id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Task {task.Id:D} was not found.");

        if (entity.Version != expectedVersion)
        {
            throw new ConcurrencyConflictException(task.Id);
        }

        Apply(task, entity);
        context.Entry(entity).Property(candidate => candidate.Version).OriginalValue = expectedVersion;
        context.TimelineNodes.RemoveRange(entity.TimelineNodes
            .Where(node => task.TimelineNodes.All(candidate => candidate.Id != node.Id)));
        context.TimelineNodes.AddRange(task.TimelineNodes
            .Where(node => entity.TimelineNodes.All(candidate => candidate.Id != node.Id))
            .Select(Map));
        context.TaskChangeEvents.AddRange(changeEvents.Select(Map));

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(task.Id, exception);
        }
    }

    public async Task SaveManualOrderAsync(
        IReadOnlyList<Guid> orderedTaskIds,
        IReadOnlyList<TaskChangeEvent> changeEvents,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedTaskIds);
        ArgumentNullException.ThrowIfNull(changeEvents);
        EnsureWritable();
        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var tasks = await context.Tasks
            .Where(task => task.Lifecycle == TaskLifecycle.Active)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        if (orderedTaskIds.Count != tasks.Length
            || orderedTaskIds.Distinct().Count() != orderedTaskIds.Count
            || !tasks.Select(task => task.Id).ToHashSet().SetEquals(orderedTaskIds))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Manual order must contain every active task exactly once.");
        }

        var byId = tasks.ToDictionary(task => task.Id);
        for (var index = 0; index < orderedTaskIds.Count; index++)
        {
            byId[orderedTaskIds[index]].ManualRank = (index + 1) * 1024m;
            byId[orderedTaskIds[index]].Version++;
        }

        context.TaskChangeEvents.AddRange(changeEvents.Select(Map));

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        return await context.Tasks
            .AsNoTracking()
            .Where(task => task.Id == taskId)
            .Select(task => new TaskDetails(
                task.Id,
                task.Title,
                task.Description,
                task.NotesMarkdown,
                task.DeadlineUtc,
                task.DeadlineTimeZoneId,
                task.Urgency,
                task.Lifecycle,
                task.ArchiveOutcome,
                task.ArchivedAtUtc,
                task.ManualRank,
                task.CreatedAtUtc,
                task.UpdatedAtUtc,
                task.Version,
                task.TimelineNodes
                    .OrderBy(node => node.Position)
                    .ThenBy(node => node.Id)
                    .Select(node => new TimelineNodeDetails(
                        node.Id,
                        node.TaskId,
                        node.Title,
                        node.Description,
                        node.PlannedStartUtc,
                        node.PlannedStartTimeZoneId,
                        node.DueAtUtc,
                        node.DueAtTimeZoneId,
                        node.Status,
                        node.Position,
                        node.CreatedAtUtc,
                        node.UpdatedAtUtc))
                    .ToArray()))
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TaskSummary>> ListActiveAsync(SortMode sortMode, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var query = context.Tasks.AsNoTracking().Where(task => task.Lifecycle == TaskLifecycle.Active);
        query = sortMode switch
        {
            SortMode.Automatic => query
                .OrderBy(task => task.Urgency)
                .ThenByDescending(task => task.DeadlineUtc.HasValue)
                .ThenBy(task => task.DeadlineUtc)
                .ThenBy(task => task.CreatedAtUtc)
                .ThenBy(task => task.Id),
            SortMode.Custom => query
                .OrderBy(task => task.ManualRank ?? decimal.MaxValue)
                .ThenBy(task => task.Id),
            _ => throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Sort mode must be valid."),
        };

        return await query.Select(task => new TaskSummary(
                task.Id,
                task.Title,
                task.DeadlineUtc,
                task.Urgency,
                task.ManualRank,
                task.CreatedAtUtc,
                task.TimelineNodes.Count(node => node.Status == NodeStatus.Completed),
                task.TimelineNodes.Count,
                task.TimelineNodes
                    .Where(node => node.Status != NodeStatus.Completed)
                    .OrderBy(node => node.Position)
                    .ThenBy(node => node.Id)
                    .Select(node => node.Title)
                    .FirstOrDefault()))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static TaskEntity Map(DeskTask task)
    {
        var entity = new TaskEntity
        {
            Id = task.Id,
            Title = task.Title,
        };
        Apply(task, entity);
        entity.TimelineNodes.AddRange(task.TimelineNodes.Select(Map));
        return entity;
    }

    private static TimelineNodeEntity Map(TimelineNode node) => new()
    {
        Id = node.Id,
        TaskId = node.TaskId,
        Title = node.Title,
        Description = node.Description,
        PlannedStartUtc = node.PlannedStartUtc,
        PlannedStartTimeZoneId = node.PlannedStartTimeZoneId,
        DueAtUtc = node.DueAtUtc,
        DueAtTimeZoneId = node.DueAtTimeZoneId,
        Status = node.Status,
        Position = node.Position,
        CreatedAtUtc = node.CreatedAtUtc,
        UpdatedAtUtc = node.UpdatedAtUtc,
    };

    private static TaskChangeEventEntity Map(TaskChangeEvent changeEvent) => new()
    {
        Id = changeEvent.Id,
        TaskId = changeEvent.TaskId,
        EventType = changeEvent.EventType,
        OccurredAtUtc = changeEvent.OccurredAtUtc,
        Source = changeEvent.Source,
        SafeChangesJson = JsonSerializer.Serialize(changeEvent.SafeChanges),
        CorrelationId = changeEvent.CorrelationId,
    };

    private static void Apply(DeskTask task, TaskEntity entity)
    {
        entity.Title = task.Title;
        entity.Description = task.Description;
        entity.NotesMarkdown = task.NotesMarkdown;
        entity.DeadlineUtc = task.DeadlineUtc;
        entity.DeadlineTimeZoneId = task.DeadlineTimeZoneId;
        entity.Urgency = task.Urgency;
        entity.Lifecycle = task.Lifecycle;
        entity.ArchiveOutcome = task.ArchiveOutcome;
        entity.ArchivedAtUtc = task.ArchivedAtUtc;
        entity.ManualRank = task.ManualRank;
        entity.CreatedAtUtc = task.CreatedAtUtc;
        entity.UpdatedAtUtc = task.UpdatedAtUtc;
        entity.Version = task.Version;

        foreach (var node in task.TimelineNodes)
        {
            var nodeEntity = entity.TimelineNodes.SingleOrDefault(candidate => candidate.Id == node.Id);
            if (nodeEntity is not null)
            {
                nodeEntity.Title = node.Title;
                nodeEntity.Description = node.Description;
                nodeEntity.PlannedStartUtc = node.PlannedStartUtc;
                nodeEntity.PlannedStartTimeZoneId = node.PlannedStartTimeZoneId;
                nodeEntity.DueAtUtc = node.DueAtUtc;
                nodeEntity.DueAtTimeZoneId = node.DueAtTimeZoneId;
                nodeEntity.Status = node.Status;
                nodeEntity.Position = node.Position;
                nodeEntity.UpdatedAtUtc = node.UpdatedAtUtc;
            }
        }
    }

    private void EnsureWritable()
    {
        if (isReadOnly)
        {
            throw new ReadOnlyProtectionException();
        }
    }
}
