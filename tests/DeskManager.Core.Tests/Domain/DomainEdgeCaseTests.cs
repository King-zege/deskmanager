using DeskManager.Core.Domain;

namespace DeskManager.Core.Tests.Domain;

public sealed class DomainEdgeCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR020_EmptyTaskId_Rejects()
    {
        Assert.Throws<DomainRuleException>(() => CreateTask(Guid.Empty));
    }

    [Fact]
    public void FR022_UnknownUrgency_Rejects()
    {
        Assert.Throws<DomainRuleException>(() =>
            new DeskTask(Guid.NewGuid(), "任务", null, null, null, null, (Urgency)99, Now));
    }

    [Fact]
    public void FR021_OptionalWhitespaceFields_NormalizeToNull()
    {
        var task = new DeskTask(Guid.NewGuid(), "任务", " 说明 ", "\t", null, null, Urgency.Normal, Now);

        Assert.Equal("说明", task.Description);
        Assert.Null(task.NotesMarkdown);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void FR024_EmptyTimelineNodeOrTaskId_Rejects(bool emptyNodeId, bool emptyTaskId)
    {
        Assert.Throws<DomainRuleException>(() => new TimelineNode(
            emptyNodeId ? Guid.Empty : Guid.NewGuid(),
            emptyTaskId ? Guid.Empty : Guid.NewGuid(),
            "节点",
            null,
            null,
            null,
            null,
            null,
            NodeStatus.Pending,
            0,
            Now));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void FR024_InvalidTimelineNodeStatusOrPosition_Rejects(bool invalidStatus, bool negativePosition, bool emptyTitle)
    {
        Assert.Throws<DomainRuleException>(() => new TimelineNode(
            Guid.NewGuid(),
            Guid.NewGuid(),
            emptyTitle ? " " : "节点",
            null,
            null,
            null,
            null,
            null,
            invalidStatus ? (NodeStatus)99 : NodeStatus.Pending,
            negativePosition ? -1 : 0,
            Now));
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, false, "UTC")]
    [InlineData(false, true, null)]
    [InlineData(false, false, "DueOnly")]
    public void FR024_NodeTimeAndTimeZoneMismatch_Rejects(bool hasStart, bool hasDue, string? zone)
    {
        var startZone = hasStart ? zone : (zone == "UTC" ? zone : null);
        var dueZone = hasDue ? zone : (zone == "DueOnly" ? zone : null);

        Assert.Throws<DomainRuleException>(() => new TimelineNode(
            Guid.NewGuid(), Guid.NewGuid(), "节点", null,
            hasStart ? Now : null, startZone,
            hasDue ? Now.AddHours(1) : null, dueZone,
            NodeStatus.Pending, 0, Now));
    }

    [Fact]
    public void FR024_NodeWithOnlyDueTime_IsValid()
    {
        var node = new TimelineNode(
            Guid.NewGuid(), Guid.NewGuid(), "节点", " ", null, null, Now, "UTC", NodeStatus.Pending, 0, Now);

        Assert.Null(node.Description);
        Assert.Equal(Now, node.DueAtUtc);
    }

    [Fact]
    public void FR024_InternalPositionUpdate_ValidatesAndStoresUtcTimestamp()
    {
        var node = CreateNode(Guid.NewGuid(), 0);

        Assert.Throws<DomainRuleException>(() => node.SetPosition(-1, Now));
        node.SetPosition(2, Now.AddMinutes(1));

        Assert.Equal(2, node.Position);
        Assert.Equal(Now.AddMinutes(1), node.UpdatedAtUtc);
    }

    [Fact]
    public void FR026_UnknownNodeStatusChange_Rejects()
    {
        var task = CreateTask(Guid.NewGuid());
        var node = CreateNode(task.Id, 0);
        task.AddTimelineNode(node, Now);

        Assert.Throws<DomainRuleException>(() => task.ChangeNodeStatus(node.Id, (NodeStatus)99, Now, Guid.NewGuid()));
    }

    [Fact]
    public void FR024_NodeAssociationAndUniqueness_AreEnforced()
    {
        var task = CreateTask(Guid.NewGuid());
        var node = CreateNode(task.Id, 0);
        task.AddTimelineNode(node, Now);

        Assert.Throws<DomainRuleException>(() => task.AddTimelineNode(CreateNode(Guid.NewGuid(), 1), Now));
        Assert.Throws<DomainRuleException>(() => task.AddTimelineNode(
            new TimelineNode(node.Id, task.Id, "重复 ID", null, null, null, null, null, NodeStatus.Pending, 2, Now), Now));
        Assert.Throws<DomainRuleException>(() => task.AddTimelineNode(CreateNode(task.Id, 0), Now));
    }

    [Fact]
    public void FR025_NodeInsideDeadline_ReturnsNoWarning()
    {
        var task = new DeskTask(Guid.NewGuid(), "任务", null, null, Now.AddHours(2), "UTC", Urgency.Normal, Now);

        var warnings = task.AddTimelineNode(CreateNode(task.Id, 0), Now);

        Assert.Empty(warnings);
    }

    [Fact]
    public void FR026_MissingNodeStatusChange_Rejects()
    {
        var task = CreateTask(Guid.NewGuid());

        Assert.Throws<DomainRuleException>(() => task.ChangeNodeStatus(Guid.NewGuid(), NodeStatus.Completed, Now, Guid.NewGuid()));
    }

    [Fact]
    public void FR071_AllNodesComplete_DoesNotRequireConfirmation()
    {
        var task = CreateTask(Guid.NewGuid());
        var node = CreateNode(task.Id, 0);
        task.AddTimelineNode(node, Now);
        task.ChangeNodeStatus(node.Id, NodeStatus.Completed, Now, Guid.NewGuid());

        task.Complete(false, Now, Guid.NewGuid());

        Assert.Equal(TaskLifecycle.Archived, task.Lifecycle);
    }

    [Fact]
    public void FR070_ArchivedTaskMutationsAndActiveReactivation_Reject()
    {
        var active = CreateTask(Guid.NewGuid());
        Assert.Throws<DomainRuleException>(() => active.Reactivate(Now, Guid.NewGuid()));

        var node = CreateNode(active.Id, 0);
        active.AddTimelineNode(node, Now);
        active.Cancel(Now, Guid.NewGuid());

        Assert.Throws<DomainRuleException>(() => active.AddTimelineNode(CreateNode(active.Id, 1), Now));
        Assert.Throws<DomainRuleException>(() => active.ChangeNodeStatus(node.Id, NodeStatus.Completed, Now, Guid.NewGuid()));
        Assert.Throws<DomainRuleException>(() => active.Complete(true, Now, Guid.NewGuid()));
        Assert.Throws<DomainRuleException>(() => active.Cancel(Now, Guid.NewGuid()));
    }

    private static DeskTask CreateTask(Guid id) =>
        new(id, "任务", null, null, null, null, Urgency.Normal, Now);

    private static TimelineNode CreateNode(Guid taskId, int position) =>
        new(Guid.NewGuid(), taskId, $"节点 {position}", null, null, null, null, null, NodeStatus.Pending, position, Now);
}
