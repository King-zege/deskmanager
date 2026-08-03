using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Persistence;

public sealed class SqliteArchiveService(
    DeskManagerDbContextFactory contextFactory,
    ITaskRepository taskRepository) : IArchiveService
{
    public async Task<PagedResult<ArchivedTaskSummary>> SearchAsync(
        ArchiveQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Offset < 0 || query.Limit is < 1 or > 200 || query.ArchivedFromUtc > query.ArchivedToUtc)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Archive query paging and date range must be valid.");
        }

        await using var context = contextFactory.CreateDbContext();
        var tasks = context.Tasks.AsNoTracking().Where(task => task.Lifecycle == TaskLifecycle.Archived);
        if (!string.IsNullOrWhiteSpace(query.Text))
        {
            var text = query.Text.Trim();
            tasks = tasks.Where(task => task.Title.Contains(text) || (task.Description != null && task.Description.Contains(text)));
        }

        if (query.Outcome is not null)
        {
            tasks = tasks.Where(task => task.ArchiveOutcome == query.Outcome);
        }

        if (query.Urgency is not null)
        {
            tasks = tasks.Where(task => task.Urgency == query.Urgency);
        }

        if (query.ArchivedFromUtc is not null)
        {
            tasks = tasks.Where(task => task.ArchivedAtUtc >= query.ArchivedFromUtc);
        }

        if (query.ArchivedToUtc is not null)
        {
            tasks = tasks.Where(task => task.ArchivedAtUtc <= query.ArchivedToUtc);
        }

        var total = await tasks.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await tasks
            .OrderByDescending(task => task.ArchivedAtUtc)
            .ThenBy(task => task.Id)
            .Skip(query.Offset)
            .Take(query.Limit)
            .Select(task => new ArchivedTaskSummary(
                task.Id,
                task.Title,
                task.ArchiveOutcome!.Value,
                task.Urgency,
                task.ArchivedAtUtc!.Value))
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return new PagedResult<ArchivedTaskSummary>(items, total);
    }

    public async Task<TaskDetails> GetAsync(Guid taskId, CancellationToken cancellationToken)
    {
        var task = await taskRepository.GetAsync(taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Task {taskId:D} was not found.");
        if (task.Lifecycle != TaskLifecycle.Archived)
        {
            throw new DomainRuleException(DomainErrorCodes.InvalidStateTransition, "Task is not archived.");
        }

        return task;
    }
}
