using DeskManager.Core.Domain;

namespace DeskManager.Core.Reminders;

public sealed record TaskReminder(
    Guid Id,
    Guid TaskId,
    TimeSpan Offset,
    DateTimeOffset ScheduledAtUtc,
    string Tag,
    string Group,
    ReminderDeliveryState DeliveryState,
    DateTimeOffset? LastReconciledAtUtc,
    string? FailureCategory);

public sealed record MissedReminder(Guid TaskId, string TaskTitle, DateTimeOffset DeadlineUtc, int MissedCount);

public interface IReminderScheduler
{
    Task ReconcileTaskAsync(Guid taskId, CancellationToken cancellationToken);
    Task ReconcileAllAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<MissedReminder>> FindMissedAsync(CancellationToken cancellationToken);
}

public interface IReminderService
{
    Task<IReadOnlyList<TaskReminder>> SetOffsetsAsync(Guid taskId, IReadOnlyList<TimeSpan> offsets, CancellationToken cancellationToken);
    Task<IReadOnlyList<TaskReminder>> ListAsync(Guid taskId, CancellationToken cancellationToken);
}

public interface INotificationPlatform
{
    Task ScheduleAsync(TaskReminder reminder, string taskTitle, DateTimeOffset deadlineUtc, CancellationToken cancellationToken);
    Task CancelTaskAsync(Guid taskId, CancellationToken cancellationToken);
    Task<IReadOnlySet<string>> GetScheduledTagsAsync(CancellationToken cancellationToken);
    Task<bool> AreNotificationsEnabledAsync(CancellationToken cancellationToken);
    Task ShowMissedSummaryAsync(IReadOnlyList<MissedReminder> reminders, CancellationToken cancellationToken);
}

public static class ReminderRules
{
    public static IReadOnlyList<TaskReminder> Create(
        Guid taskId,
        DateTimeOffset? deadlineUtc,
        IEnumerable<TimeSpan> offsets)
    {
        if (taskId == Guid.Empty || deadlineUtc is null)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Reminders require a valid task with a deadline.");
        }

        var unique = offsets.Distinct().OrderByDescending(offset => offset).ToArray();
        if (unique.Any(offset => offset < TimeSpan.Zero))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Reminder offsets cannot be negative.");
        }

        return unique.Select(offset =>
        {
            var id = Guid.NewGuid();
            return new TaskReminder(
                id,
                taskId,
                offset,
                deadlineUtc.Value.ToUniversalTime() - offset,
                id.ToString("N"),
                taskId.ToString("N"),
                ReminderDeliveryState.Pending,
                null,
                null);
        }).ToArray();
    }
}
