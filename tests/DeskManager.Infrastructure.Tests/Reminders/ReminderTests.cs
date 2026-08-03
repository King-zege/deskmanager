using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Reminders;
using DeskManager.Infrastructure.Persistence;
using DeskManager.Infrastructure.Reminders;
using DeskManager.Infrastructure.Tests.Persistence;

namespace DeskManager.Infrastructure.Tests.Reminders;

public sealed class ReminderTests
{
    [Fact]
    public void Rules_DeduplicateAndCalculateFromDeadline()
    {
        var deadline = new DateTimeOffset(2026, 8, 3, 12, 0, 0, TimeSpan.Zero);
        var reminders = ReminderRules.Create(Guid.NewGuid(), deadline, [TimeSpan.FromHours(1), TimeSpan.FromDays(1), TimeSpan.FromHours(1)]);

        Assert.Equal(2, reminders.Count);
        Assert.Equal(TimeSpan.FromDays(1), reminders[0].Offset);
        Assert.Equal(deadline - TimeSpan.FromDays(1), reminders[0].ScheduledAtUtc);
    }

    [Fact]
    public void Rules_RejectMissingDeadlineAndNegativeOffset()
    {
        Assert.Throws<DomainRuleException>(() => ReminderRules.Create(Guid.NewGuid(), null, []));
        Assert.Throws<DomainRuleException>(() => ReminderRules.Create(Guid.NewGuid(), DateTimeOffset.UtcNow, [TimeSpan.FromMinutes(-1)]));
    }

    [Fact]
    public async Task Scheduler_MarksFailureAndRetriesSuccessfully()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var task = TestData.CreateTask();
        await new SqliteTaskRepository(database.ContextFactory).InsertAsync(task, [], CancellationToken.None);
        var service = new SqliteReminderService(database.ContextFactory);
        await service.SetOffsetsAsync(task.Id, [TimeSpan.FromHours(1)], CancellationToken.None);
        var platform = new FakeNotificationPlatform { FailScheduling = true };
        var scheduler = new ReminderScheduler(database.ContextFactory, platform, new FixedClock(TestData.Now));

        await scheduler.ReconcileTaskAsync(task.Id, CancellationToken.None);
        Assert.Equal(ReminderDeliveryState.SchedulingFailed, Assert.Single(await service.ListAsync(task.Id, CancellationToken.None)).DeliveryState);

        platform.FailScheduling = false;
        await scheduler.ReconcileTaskAsync(task.Id, CancellationToken.None);
        Assert.Equal(ReminderDeliveryState.Scheduled, Assert.Single(await service.ListAsync(task.Id, CancellationToken.None)).DeliveryState);
        Assert.Equal(2, platform.ScheduleAttempts);
    }

    [Fact]
    public async Task Scheduler_GroupsMissedRemindersAndDoesNotRepeatSuccessfulSummary()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var task = TestData.CreateTask();
        await new SqliteTaskRepository(database.ContextFactory).InsertAsync(task, [], CancellationToken.None);
        await new SqliteReminderService(database.ContextFactory).SetOffsetsAsync(
            task.Id, [TimeSpan.FromDays(2), TimeSpan.FromDays(3)], CancellationToken.None);
        var platform = new FakeNotificationPlatform();
        var scheduler = new ReminderScheduler(database.ContextFactory, platform, new FixedClock(TestData.Now));

        await scheduler.ReconcileAllAsync(CancellationToken.None);
        await scheduler.ReconcileAllAsync(CancellationToken.None);

        var summary = Assert.Single(platform.Summaries);
        Assert.Equal(2, Assert.Single(summary).MissedCount);
    }

    private sealed class FixedClock(DateTimeOffset value) : IClock
    {
        public DateTimeOffset UtcNow => value;
    }

    private sealed class FakeNotificationPlatform : INotificationPlatform
    {
        public bool FailScheduling { get; set; }
        public int ScheduleAttempts { get; private set; }
        public List<IReadOnlyList<MissedReminder>> Summaries { get; } = [];

        public Task ScheduleAsync(TaskReminder reminder, string taskTitle, DateTimeOffset deadlineUtc, CancellationToken cancellationToken)
        {
            ScheduleAttempts++;
            return FailScheduling ? Task.FromException(new InvalidOperationException("synthetic")) : Task.CompletedTask;
        }

        public Task CancelTaskAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IReadOnlySet<string>> GetScheduledTagsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());
        public Task<bool> AreNotificationsEnabledAsync(CancellationToken cancellationToken) => Task.FromResult(true);
        public Task ShowMissedSummaryAsync(IReadOnlyList<MissedReminder> reminders, CancellationToken cancellationToken)
        {
            Summaries.Add(reminders);
            return Task.CompletedTask;
        }
    }
}
