using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Reminders;

namespace DeskManager.Core.Application;

public sealed class TaskApplicationService(
    ITaskRepository repository,
    IClock clock,
    IReminderScheduler? reminderScheduler = null) : ITaskService
{
    public async Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var now = clock.UtcNow;
        var task = new DeskTask(
            Guid.NewGuid(), draft.Title, draft.Description, draft.NotesMarkdown,
            draft.Deadline, draft.DeadlineTimeZoneId, draft.Urgency, now);
        foreach (var input in draft.TimelineNodes.OrderBy(node => node.Position).ThenBy(node => node.Id))
        {
            task.AddTimelineNode(CreateNode(task.Id, input, now), now);
        }

        var created = new TaskChangeEvent(
            Guid.NewGuid(), task.Id, "TaskCreated", now.ToUniversalTime(), ChangeSource.User,
            new Dictionary<string, string?> { ["NodeCount"] = task.TimelineNodes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            Guid.NewGuid());
        await repository.InsertAsync(task, [created], cancellationToken).ConfigureAwait(false);
        if (reminderScheduler is not null)
        {
            await reminderScheduler.ReconcileTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
        }

        return await RequireTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
    }

    public async Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        var details = await RequireTaskAsync(update.TaskId, cancellationToken).ConfigureAwait(false);
        if (details.Version != update.ExpectedVersion)
        {
            throw new ConcurrencyConflictException(update.TaskId);
        }

        var task = Restore(details);
        var now = clock.UtcNow;
        var correlationId = Guid.NewGuid();
        var events = new List<TaskChangeEvent>
        {
            task.UpdateDetails(update.Title, update.Description, update.NotesMarkdown, update.Deadline,
                update.DeadlineTimeZoneId, update.Urgency, now, correlationId),
        };
        var inputIds = update.TimelineNodes.Select(node => node.Id).ToHashSet();
        foreach (var existing in task.TimelineNodes.Where(node => !inputIds.Contains(node.Id)).ToArray())
        {
            events.Add(task.RemoveTimelineNode(existing.Id, now, correlationId));
        }

        foreach (var input in update.TimelineNodes.OrderBy(node => node.Position).ThenBy(node => node.Id))
        {
            var existing = task.TimelineNodes.SingleOrDefault(node => node.Id == input.Id);
            if (existing is null)
            {
                var added = CreateNode(task.Id, input, now);
                task.AddTimelineNode(added, now);
                events.Add(new TaskChangeEvent(
                    Guid.NewGuid(), task.Id, "TimelineNodeAdded", now.ToUniversalTime(), ChangeSource.User,
                    new Dictionary<string, string?> { ["NodeId"] = added.Id.ToString("D") }, correlationId));
            }
            else
            {
                task.UpdateTimelineNode(input.Id, input.Title, input.Description, input.PlannedStart,
                    input.PlannedStartTimeZoneId, input.DueAt, input.DueAtTimeZoneId, input.Position, now);
                if (existing.Status != input.Status)
                {
                    events.Add(task.ChangeNodeStatus(input.Id, input.Status, now, correlationId));
                }
            }
        }

        await repository.UpdateAsync(task, update.ExpectedVersion, events, cancellationToken).ConfigureAwait(false);
        if (reminderScheduler is not null)
        {
            await reminderScheduler.ReconcileTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
        }

        return await RequireTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
    }

    public Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken) =>
        MutateLifecycleAsync(taskId, (task, now, correlationId) => task.Complete(confirmIncompleteNodes, now, correlationId), cancellationToken);

    public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) =>
        MutateLifecycleAsync(taskId, (task, now, correlationId) => task.Cancel(now, correlationId), cancellationToken);

    public Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken) =>
        MutateLifecycleAsync(taskId, (task, now, correlationId) => task.Reactivate(now, correlationId), cancellationToken);

    public async Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedTaskIds);
        var now = clock.UtcNow;
        var correlationId = Guid.NewGuid();
        var events = orderedTaskIds.Select((id, index) => new TaskChangeEvent(
            Guid.NewGuid(), id, "TaskManualRankChanged", now.ToUniversalTime(), ChangeSource.User,
            new Dictionary<string, string?> { ["Position"] = index.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            correlationId)).ToArray();
        await repository.SaveManualOrderAsync(orderedTaskIds, events, cancellationToken).ConfigureAwait(false);
    }

    private async Task MutateLifecycleAsync(
        Guid taskId,
        Func<DeskTask, DateTimeOffset, Guid, TaskChangeEvent> mutation,
        CancellationToken cancellationToken)
    {
        var details = await RequireTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        var task = Restore(details);
        var changeEvent = mutation(task, clock.UtcNow, Guid.NewGuid());
        await repository.UpdateAsync(task, details.Version, [changeEvent], cancellationToken).ConfigureAwait(false);
        if (reminderScheduler is not null)
        {
            await reminderScheduler.ReconcileTaskAsync(task.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<TaskDetails> RequireTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
        await repository.GetAsync(taskId, cancellationToken).ConfigureAwait(false)
        ?? throw new KeyNotFoundException($"Task {taskId:D} was not found.");

    private static TimelineNode CreateNode(Guid taskId, TimelineNodeInput input, DateTimeOffset now) => new(
        input.Id == Guid.Empty ? Guid.NewGuid() : input.Id,
        taskId,
        input.Title,
        input.Description,
        input.PlannedStart,
        input.PlannedStartTimeZoneId,
        input.DueAt,
        input.DueAtTimeZoneId,
        input.Status,
        input.Position,
        now);

    private static DeskTask Restore(TaskDetails details) => DeskTask.Restore(
        details.Id,
        details.Title,
        details.Description,
        details.NotesMarkdown,
        details.DeadlineUtc,
        details.DeadlineTimeZoneId,
        details.Urgency,
        details.Lifecycle,
        details.ArchiveOutcome,
        details.ArchivedAtUtc,
        details.ManualRank,
        details.CreatedAtUtc,
        details.UpdatedAtUtc,
        details.Version,
        details.TimelineNodes.Select(node => TimelineNode.Restore(
            node.Id, node.TaskId, node.Title, node.Description, node.PlannedStartUtc, node.PlannedStartTimeZoneId,
            node.DueAtUtc, node.DueAtTimeZoneId, node.Status, node.Position, node.CreatedAtUtc, node.UpdatedAtUtc)));
}
