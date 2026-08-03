using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;

namespace DeskManager.Core.Tests.Application;

public sealed class TaskApplicationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 2, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FR003_FR040_ManualCreateWithoutPlanner_CreatesValidatedTaskAndAudit()
    {
        var repository = new FakeTaskRepository();
        var service = new TaskApplicationService(repository, new FixedClock());

        var result = await service.CreateAsync(
            new ConfirmedTaskDraft(" 手动任务 ", null, null, null, null, Urgency.Normal, []), CancellationToken.None);

        Assert.Equal("手动任务", result.Title);
        Assert.Equal("TaskCreated", Assert.Single(repository.Events).EventType);
    }

    [Fact]
    public async Task FR071_IncompleteCompletionWithoutConfirmation_DoesNotPersistMutation()
    {
        var repository = new FakeTaskRepository();
        var service = new TaskApplicationService(repository, new FixedClock());
        var created = await service.CreateAsync(
            new ConfirmedTaskDraft("任务", null, null, null, null, Urgency.Normal,
            [new TimelineNodeInput(Guid.NewGuid(), "节点", null, null, null, null, null, NodeStatus.Pending, 0)]),
            CancellationToken.None);

        await Assert.ThrowsAsync<DomainRuleException>(() => service.CompleteAsync(created.Id, false, CancellationToken.None));

        Assert.Equal(TaskLifecycle.Active, (await repository.GetAsync(created.Id, CancellationToken.None))!.Lifecycle);
    }

    [Fact]
    public async Task FR070_FR074_CancelThenReactivate_PreservesHistoricalEvents()
    {
        var repository = new FakeTaskRepository();
        var service = new TaskApplicationService(repository, new FixedClock());
        var created = await service.CreateAsync(
            new ConfirmedTaskDraft("任务", null, null, null, null, Urgency.Normal, []), CancellationToken.None);

        await service.CancelAsync(created.Id, CancellationToken.None);
        await service.ReactivateAsync(created.Id, CancellationToken.None);

        Assert.Equal(TaskLifecycle.Active, (await repository.GetAsync(created.Id, CancellationToken.None))!.Lifecycle);
        Assert.Contains(repository.Events, change => change.EventType == "TaskCancelled");
        Assert.Contains(repository.Events, change => change.EventType == "TaskReactivated");
    }

    [Fact]
    public async Task FR020_UpdateWithStaleVersion_RejectsBeforeWrite()
    {
        var repository = new FakeTaskRepository();
        var service = new TaskApplicationService(repository, new FixedClock());
        var created = await service.CreateAsync(
            new ConfirmedTaskDraft("任务", null, null, null, null, Urgency.Normal, []), CancellationToken.None);

        var update = new TaskUpdate(created.Id, created.Version - 1, "修改", null, null, null, null, Urgency.High, []);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => service.UpdateAsync(update, CancellationToken.None));
        Assert.Equal("任务", (await repository.GetAsync(created.Id, CancellationToken.None))!.Title);
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeTaskRepository : ITaskRepository
    {
        private readonly Dictionary<Guid, TaskDetails> _tasks = [];

        public List<TaskChangeEvent> Events { get; } = [];

        public Task InsertAsync(DeskTask task, IReadOnlyList<TaskChangeEvent> changeEvents, CancellationToken cancellationToken)
        {
            _tasks.Add(task.Id, Map(task));
            Events.AddRange(changeEvents);
            return Task.CompletedTask;
        }

        public Task UpdateAsync(DeskTask task, long expectedVersion, IReadOnlyList<TaskChangeEvent> changeEvents, CancellationToken cancellationToken)
        {
            if (!_tasks.TryGetValue(task.Id, out var current) || current.Version != expectedVersion)
            {
                throw new ConcurrencyConflictException(task.Id);
            }

            _tasks[task.Id] = Map(task);
            Events.AddRange(changeEvents);
            return Task.CompletedTask;
        }

        public Task SaveManualOrderAsync(IReadOnlyList<Guid> orderedTaskIds, IReadOnlyList<TaskChangeEvent> changeEvents, CancellationToken cancellationToken)
        {
            Events.AddRange(changeEvents);
            return Task.CompletedTask;
        }

        public Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken) =>
            Task.FromResult(_tasks.GetValueOrDefault(taskId));

        public Task<IReadOnlyList<TaskSummary>> ListActiveAsync(SortMode sortMode, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskSummary>>([]);

        private static TaskDetails Map(DeskTask task) => new(
            task.Id, task.Title, task.Description, task.NotesMarkdown, task.DeadlineUtc, task.DeadlineTimeZoneId,
            task.Urgency, task.Lifecycle, task.ArchiveOutcome, task.ArchivedAtUtc, task.ManualRank,
            task.CreatedAtUtc, task.UpdatedAtUtc, task.Version,
            task.TimelineNodes.Select(node => new TimelineNodeDetails(
                node.Id, node.TaskId, node.Title, node.Description, node.PlannedStartUtc, node.PlannedStartTimeZoneId,
                node.DueAtUtc, node.DueAtTimeZoneId, node.Status, node.Position, node.CreatedAtUtc, node.UpdatedAtUtc)).ToArray());
    }
}
