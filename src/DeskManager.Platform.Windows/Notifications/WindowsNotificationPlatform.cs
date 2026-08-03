using DeskManager.Core.Reminders;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace DeskManager.Platform.Windows.Notifications;

public sealed class WindowsNotificationPlatform : INotificationPlatform
{
    public Task ScheduleAsync(
        TaskReminder reminder,
        string taskTitle,
        DateTimeOffset deadlineUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var notifier = ToastNotificationManager.CreateToastNotifier();
        foreach (var existing in notifier.GetScheduledToastNotifications()
                     .Where(notification => notification.Tag == reminder.Tag))
        {
            notifier.RemoveFromSchedule(existing);
        }

        if (reminder.ScheduledAtUtc <= DateTimeOffset.Now)
        {
            return Task.CompletedTask;
        }

        var payload = new AppNotificationBuilder()
            .AddArgument("task", reminder.TaskId.ToString("D"))
            .AddText(taskTitle)
            .AddText($"截止时间：{deadlineUtc.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture)}")
            .BuildNotification().Payload;
        var xml = new XmlDocument();
        xml.LoadXml(payload);
        var notification = new ScheduledToastNotification(xml, reminder.ScheduledAtUtc)
        {
            Tag = reminder.Tag,
            Group = reminder.Group,
        };
        notifier.AddToSchedule(notification);
        return Task.CompletedTask;
    }

    public Task CancelTaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var notifier = ToastNotificationManager.CreateToastNotifier();
        var group = taskId.ToString("N");
        foreach (var notification in notifier.GetScheduledToastNotifications().Where(item => item.Group == group))
        {
            notifier.RemoveFromSchedule(notification);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<string>> GetScheduledTagsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlySet<string> tags = ToastNotificationManager.CreateToastNotifier().GetScheduledToastNotifications()
            .Select(notification => notification.Tag).Where(tag => !string.IsNullOrEmpty(tag)).ToHashSet(StringComparer.Ordinal);
        return Task.FromResult(tags);
    }

    public Task<bool> AreNotificationsEnabledAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(ToastNotificationManager.CreateToastNotifier().Setting == NotificationSetting.Enabled);
    }

    public Task ShowMissedSummaryAsync(IReadOnlyList<MissedReminder> reminders, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var count = reminders.Sum(reminder => reminder.MissedCount);
        var payload = new AppNotificationBuilder()
            .AddText("DeskManager")
            .AddText($"错过了 {count} 个提醒，打开应用查看。")
            .BuildNotification().Payload;
        var xml = new XmlDocument();
        xml.LoadXml(payload);
        ToastNotificationManager.CreateToastNotifier().Show(new ToastNotification(xml));
        return Task.CompletedTask;
    }
}
