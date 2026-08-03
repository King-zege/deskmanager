using DeskManager.Core.Domain;
using DeskManager.Core.Reminders;
using DeskManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Reminders;

public sealed class SqliteReminderService(
    DeskManagerDbContextFactory contextFactory,
    IReminderScheduler? reminderScheduler = null) : IReminderService
{
    public async Task<IReadOnlyList<TaskReminder>> SetOffsetsAsync(
        Guid taskId,
        IReadOnlyList<TimeSpan> offsets,
        CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var task = await context.Tasks.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Task {taskId:D} was not found.");
        var reminders = ReminderRules.Create(taskId, task.DeadlineUtc, offsets);
        context.Reminders.RemoveRange(context.Reminders.Where(reminder => reminder.TaskId == taskId));
        context.Reminders.AddRange(reminders.Select(Map));
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        if (reminderScheduler is not null)
        {
            await reminderScheduler.ReconcileTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        }

        return reminders;
    }

    public async Task<IReadOnlyList<TaskReminder>> ListAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var reminders = await context.Reminders.AsNoTracking()
            .Where(reminder => reminder.TaskId == taskId)
            .OrderByDescending(reminder => reminder.OffsetTicks)
            .ThenBy(reminder => reminder.Id)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return reminders.Select(Map).ToArray();
    }

    internal static TaskReminder Map(ReminderEntity reminder) => new(
        reminder.Id,
        reminder.TaskId,
        TimeSpan.FromTicks(reminder.OffsetTicks),
        reminder.ScheduledAtUtc,
        reminder.Tag,
        reminder.Group,
        reminder.DeliveryState,
        reminder.LastReconciledAtUtc,
        reminder.FailureCategory);

    internal static ReminderEntity Map(TaskReminder reminder) => new()
    {
        Id = reminder.Id,
        TaskId = reminder.TaskId,
        OffsetTicks = reminder.Offset.Ticks,
        ScheduledAtUtc = reminder.ScheduledAtUtc,
        Tag = reminder.Tag,
        Group = reminder.Group,
        DeliveryState = reminder.DeliveryState,
        LastReconciledAtUtc = reminder.LastReconciledAtUtc,
        FailureCategory = reminder.FailureCategory,
    };
}
