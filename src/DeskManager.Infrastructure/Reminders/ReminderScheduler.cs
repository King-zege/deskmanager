using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Reminders;
using DeskManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Reminders;

public sealed class ReminderScheduler(
    DeskManagerDbContextFactory contextFactory,
    INotificationPlatform notificationPlatform,
    IClock clock) : IReminderScheduler
{
    public async Task ReconcileTaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var task = await context.Tasks.AsNoTracking().SingleOrDefaultAsync(candidate => candidate.Id == taskId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Task {taskId:D} was not found.");
        var reminders = await context.Reminders.Where(reminder => reminder.TaskId == taskId).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        if (task.Lifecycle == TaskLifecycle.Archived || task.DeadlineUtc is null)
        {
            try
            {
                await notificationPlatform.CancelTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
                foreach (var reminder in reminders)
                {
                    reminder.DeliveryState = ReminderDeliveryState.Cancelled;
                    reminder.LastReconciledAtUtc = clock.UtcNow;
                    reminder.FailureCategory = null;
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                foreach (var reminder in reminders)
                {
                    reminder.DeliveryState = ReminderDeliveryState.SchedulingFailed;
                    reminder.LastReconciledAtUtc = clock.UtcNow;
                    reminder.FailureCategory = "NotificationSchedulingFailed";
                }
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        try
        {
            await notificationPlatform.CancelTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            foreach (var reminder in reminders)
            {
                reminder.DeliveryState = ReminderDeliveryState.SchedulingFailed;
                reminder.LastReconciledAtUtc = clock.UtcNow;
                reminder.FailureCategory = "NotificationSchedulingFailed";
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        foreach (var reminder in reminders)
        {
            if (reminder.ScheduledAtUtc <= clock.UtcNow)
            {
                if (reminder.DeliveryState is ReminderDeliveryState.Pending or ReminderDeliveryState.Scheduled or ReminderDeliveryState.SchedulingFailed)
                {
                    reminder.DeliveryState = ReminderDeliveryState.Missed;
                }

                reminder.LastReconciledAtUtc = clock.UtcNow;
                continue;
            }

            try
            {
                await notificationPlatform.ScheduleAsync(
                    SqliteReminderService.Map(reminder), task.Title, task.DeadlineUtc.Value, cancellationToken).ConfigureAwait(false);
                reminder.DeliveryState = ReminderDeliveryState.Scheduled;
                reminder.FailureCategory = null;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                reminder.DeliveryState = ReminderDeliveryState.SchedulingFailed;
                reminder.FailureCategory = "NotificationSchedulingFailed";
            }

            reminder.LastReconciledAtUtc = clock.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task ReconcileAllAsync(CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var taskIds = await context.Tasks.AsNoTracking()
            .Select(task => task.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        foreach (var taskId in taskIds)
        {
            await ReconcileTaskAsync(taskId, cancellationToken).ConfigureAwait(false);
        }

        var missed = await FindMissedAsync(cancellationToken).ConfigureAwait(false);
        if (missed.Count > 0)
        {
            try
            {
                if (await notificationPlatform.AreNotificationsEnabledAsync(cancellationToken).ConfigureAwait(false))
                {
                    await notificationPlatform.ShowMissedSummaryAsync(missed, cancellationToken).ConfigureAwait(false);
                    await MarkMissedSummarizedAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Missed records remain pending so a later reconciliation can retry the summary.
            }
        }
    }

    public async Task<IReadOnlyList<MissedReminder>> FindMissedAsync(CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var rows = await context.Reminders.AsNoTracking()
            .Where(reminder => reminder.DeliveryState == ReminderDeliveryState.Missed)
            .Join(context.Tasks.AsNoTracking(), reminder => reminder.TaskId, task => task.Id, (reminder, task) => new { reminder, task })
            .Select(item => new { item.task.Id, item.task.Title, item.task.DeadlineUtc })
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return rows
            .GroupBy(item => new { item.Id, item.Title, item.DeadlineUtc })
            .Select(group => new MissedReminder(group.Key.Id, group.Key.Title, group.Key.DeadlineUtc!.Value, group.Count()))
            .OrderBy(item => item.TaskId)
            .ToArray();
    }

    private async Task MarkMissedSummarizedAsync(CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var missed = await context.Reminders.Where(reminder => reminder.DeliveryState == ReminderDeliveryState.Missed)
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        foreach (var reminder in missed)
        {
            reminder.DeliveryState = ReminderDeliveryState.Delivered;
            reminder.LastReconciledAtUtc = clock.UtcNow;
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
