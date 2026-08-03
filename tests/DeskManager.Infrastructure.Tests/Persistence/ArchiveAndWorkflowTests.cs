using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Infrastructure.Persistence;

namespace DeskManager.Infrastructure.Tests.Persistence;

public sealed class ArchiveAndWorkflowTests
{
    [Fact]
    public async Task FR073_ArchiveSearch_FiltersTextOutcomeUrgencyAndDateWithStablePaging()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var service = new TaskApplicationService(repository, new FixedClock());
        var completed = await service.CreateAsync(
            new ConfirmedTaskDraft("项目报告", null, null, null, null, Urgency.High, []), CancellationToken.None);
        var cancelled = await service.CreateAsync(
            new ConfirmedTaskDraft("生活事项", null, null, null, null, Urgency.Low, []), CancellationToken.None);
        var active = await service.CreateAsync(
            new ConfirmedTaskDraft("活跃事项", null, null, null, null, Urgency.Normal, []), CancellationToken.None);
        await service.CompleteAsync(completed.Id, false, CancellationToken.None);
        await service.CancelAsync(cancelled.Id, CancellationToken.None);
        var archive = new SqliteArchiveService(database.ContextFactory, repository);

        var result = await archive.SearchAsync(
            new ArchiveQuery("项目", ArchiveOutcome.Completed, Urgency.High, TestData.Now.AddDays(-1), TestData.Now.AddDays(1), 0, 20),
            CancellationToken.None);

        Assert.Equal(1, result.TotalCount);
        Assert.Equal(completed.Id, Assert.Single(result.Items).Id);
        Assert.Equal(completed.Id, (await archive.GetAsync(completed.Id, CancellationToken.None)).Id);
        await Assert.ThrowsAsync<DomainRuleException>(() => archive.GetAsync(active.Id, CancellationToken.None));
    }

    [Fact]
    public async Task FR031_ManualOrder_IsTransactionalAndPersistsAcrossRepositoryInstances()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var first = TestData.CreateTask(Urgency.Low);
        var second = TestData.CreateTask(Urgency.Critical);
        await repository.InsertAsync(first, [], CancellationToken.None);
        await repository.InsertAsync(second, [], CancellationToken.None);

        await repository.SaveManualOrderAsync([first.Id, second.Id], [], CancellationToken.None);
        var restartedRepository = new SqliteTaskRepository(database.ContextFactory);
        var ordered = await restartedRepository.ListActiveAsync(SortMode.Custom, CancellationToken.None);

        Assert.Equal([first.Id, second.Id], ordered.Select(task => task.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.SaveManualOrderAsync([first.Id], [], CancellationToken.None));
        Assert.Equal([first.Id, second.Id], (await restartedRepository.ListActiveAsync(SortMode.Custom, CancellationToken.None)).Select(task => task.Id));
    }

    [Fact]
    public async Task FR024_UpdateWorkflow_AddsEditsAndRemovesNodesInSingleWrite()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var service = new TaskApplicationService(repository, new FixedClock());
        var removedId = Guid.NewGuid();
        var retainedId = Guid.NewGuid();
        var created = await service.CreateAsync(
            new ConfirmedTaskDraft("原任务", null, null, null, null, Urgency.Normal,
            [
                new TimelineNodeInput(removedId, "删除", null, null, null, null, null, NodeStatus.Pending, 0),
                new TimelineNodeInput(retainedId, "保留", null, null, null, null, null, NodeStatus.Pending, 1),
            ]), CancellationToken.None);

        var updated = await service.UpdateAsync(new TaskUpdate(
            created.Id, created.Version, "修改任务", "说明", null, null, null, Urgency.High,
            [
                new TimelineNodeInput(retainedId, "已修改", null, null, null, null, null, NodeStatus.Completed, 0),
                new TimelineNodeInput(Guid.Empty, "新增", null, null, null, null, null, NodeStatus.Pending, 1),
            ]), CancellationToken.None);

        Assert.Equal("修改任务", updated.Title);
        Assert.Equal(2, updated.TimelineNodes.Count);
        Assert.DoesNotContain(updated.TimelineNodes, node => node.Id == removedId);
        Assert.Contains(updated.TimelineNodes, node => node.Id == retainedId && node.Status == NodeStatus.Completed && node.Title == "已修改");
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => TestData.Now;
    }
}
