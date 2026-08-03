using DeskManager.Core.Domain;

namespace DeskManager.Core.Tests.Domain;

public sealed class TaskStateTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(NodeStatus.Pending, NodeStatus.InProgress)]
    [InlineData(NodeStatus.Pending, NodeStatus.Completed)]
    [InlineData(NodeStatus.InProgress, NodeStatus.Pending)]
    [InlineData(NodeStatus.InProgress, NodeStatus.Completed)]
    [InlineData(NodeStatus.Completed, NodeStatus.Pending)]
    [InlineData(NodeStatus.Completed, NodeStatus.InProgress)]
    public void FR026_NodeStatusTransitions_AreBidirectionalAndAudited(NodeStatus original, NodeStatus target)
    {
        var task = CreateTask();
        var node = CreateNode(task.Id, original);
        task.AddTimelineNode(node, Now);

        var change = task.ChangeNodeStatus(node.Id, target, Now.AddMinutes(1), Guid.NewGuid());

        Assert.Equal(target, node.Status);
        Assert.Equal(original.ToString(), change.SafeChanges["PreviousStatus"]);
        Assert.Equal(target.ToString(), change.SafeChanges["CurrentStatus"]);
    }

    [Fact]
    public void FR071_CompleteWithIncompleteNodesWithoutConfirmation_ListsNodesAndDoesNotArchive()
    {
        var task = CreateTask();
        var node = CreateNode(task.Id, NodeStatus.Pending);
        task.AddTimelineNode(node, Now);

        var error = Assert.Throws<DomainRuleException>(() => task.Complete(false, Now.AddMinutes(1), Guid.NewGuid()));

        Assert.Equal(DomainErrorCodes.IncompleteNodesConfirmationRequired, error.Code);
        Assert.Contains(node.Id, error.RelatedIds);
        Assert.Equal(TaskLifecycle.Active, task.Lifecycle);
    }

    [Fact]
    public void FR070_FR071_ConfirmedCompletion_ArchivesWithoutChangingNodeStatus()
    {
        var task = CreateTask();
        var node = CreateNode(task.Id, NodeStatus.Pending);
        task.AddTimelineNode(node, Now);

        var change = task.Complete(true, Now.AddMinutes(1), Guid.NewGuid());

        Assert.Equal(TaskLifecycle.Archived, task.Lifecycle);
        Assert.Equal(ArchiveOutcome.Completed, task.ArchiveOutcome);
        Assert.Equal(NodeStatus.Pending, node.Status);
        Assert.Equal("TaskCompleted", change.EventType);
    }

    [Fact]
    public void FR072_Cancel_ArchivesAndPreservesNodes()
    {
        var task = CreateTask();
        var node = CreateNode(task.Id, NodeStatus.InProgress);
        task.AddTimelineNode(node, Now);

        task.Cancel(Now.AddMinutes(1), Guid.NewGuid());

        Assert.Equal(ArchiveOutcome.Cancelled, task.ArchiveOutcome);
        Assert.Equal(NodeStatus.InProgress, node.Status);
    }

    [Fact]
    public void FR074_Reactivate_ClearsCurrentArchiveFieldsAndProducesHistoryEvent()
    {
        var task = CreateTask();
        task.Cancel(Now.AddMinutes(1), Guid.NewGuid());

        var change = task.Reactivate(Now.AddMinutes(2), Guid.NewGuid());

        Assert.Equal(TaskLifecycle.Active, task.Lifecycle);
        Assert.Null(task.ArchiveOutcome);
        Assert.Null(task.ArchivedAtUtc);
        Assert.Equal("TaskReactivated", change.EventType);
        Assert.Equal("Cancelled", change.SafeChanges["Previous"]);
    }

    private static DeskTask CreateTask() =>
        new(Guid.NewGuid(), "任务", null, null, null, null, Urgency.Normal, Now);

    private static TimelineNode CreateNode(Guid taskId, NodeStatus status) =>
        new(Guid.NewGuid(), taskId, "节点", null, null, null, null, null, status, 0, Now);
}
