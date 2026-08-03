using DeskManager.Core.Domain;

namespace DeskManager.Core.Tests.Domain;

public sealed class DeskTaskValidationTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FR020_TitleEmptyAfterTrim_Rejects(string? title)
    {
        var error = Assert.Throws<DomainRuleException>(() => CreateTask(title));

        Assert.Equal(DomainErrorCodes.ValidationFailed, error.Code);
    }

    [Fact]
    public void FR020_TitleOneAndTwoHundredUnicodeCharacters_AcceptsAndTrims()
    {
        var one = CreateTask("  任  ");
        var twoHundredEmoji = CreateTask(string.Concat(Enumerable.Repeat("😀", 200)));

        Assert.Equal("任", one.Title);
        Assert.Equal(200, System.Globalization.StringInfo.ParseCombiningCharacters(twoHundredEmoji.Title).Length);
    }

    [Fact]
    public void FR020_CombiningSequence_CountsAsOneUserPerceivedCharacter()
    {
        var task = CreateTask(string.Concat(Enumerable.Repeat("e\u0301", 200)));

        Assert.Equal(200, System.Globalization.StringInfo.ParseCombiningCharacters(task.Title).Length);
    }

    [Fact]
    public void FR020_TitleTwoHundredAndOneUnicodeCharacters_Rejects()
    {
        var title = string.Concat(Enumerable.Repeat("😀", 201));

        Assert.Throws<DomainRuleException>(() => CreateTask(title));
    }

    [Fact]
    public void FR023_DeadlineWithOffset_StoresUtcAndOriginalTimeZoneId()
    {
        var deadline = new DateTimeOffset(2026, 8, 2, 9, 0, 0, TimeSpan.FromHours(8));

        var task = new DeskTask(Guid.NewGuid(), "任务", null, null, deadline, "China Standard Time", Urgency.Normal, Now);

        Assert.Equal(new DateTimeOffset(2026, 8, 2, 1, 0, 0, TimeSpan.Zero), task.DeadlineUtc);
        Assert.Equal("China Standard Time", task.DeadlineTimeZoneId);
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "China Standard Time")]
    public void FR023_DeadlineAndTimeZoneMismatch_Rejects(bool hasDeadline, string? timeZoneId)
    {
        DateTimeOffset? deadline = hasDeadline ? Now.AddDays(1) : null;

        Assert.Throws<DomainRuleException>(() =>
        {
            _ = new DeskTask(Guid.NewGuid(), "任务", null, null, deadline, timeZoneId, Urgency.Normal, Now);
        });
    }

    [Fact]
    public void FR025_NodeDueBeforeStart_Rejects()
    {
        var taskId = Guid.NewGuid();

        Assert.Throws<DomainRuleException>(() => new TimelineNode(
            Guid.NewGuid(), taskId, "节点", null, Now.AddHours(2), "UTC", Now.AddHours(1), "UTC", NodeStatus.Pending, 0, Now));
    }

    [Fact]
    public void FR025_NodeBeyondTaskDeadline_ReturnsConfirmableWarning()
    {
        var task = new DeskTask(Guid.NewGuid(), "任务", null, null, Now.AddHours(2), "UTC", Urgency.Normal, Now);
        var node = new TimelineNode(
            Guid.NewGuid(), task.Id, "节点", null, Now, "UTC", Now.AddHours(3), "UTC", NodeStatus.Pending, 0, Now);

        var warnings = task.AddTimelineNode(node, Now);

        Assert.Single(warnings);
        Assert.Same(node, task.TimelineNodes[0]);
    }

    [Fact]
    public void FR027_ProgressWithNoNodes_IsUnsplitRatherThanZeroPercent()
    {
        var task = CreateTask("任务");

        Assert.True(task.Progress.IsUnsplit);
        Assert.Null(task.Progress.Fraction);
    }

    [Fact]
    public void FR027_ProgressWithNodes_ComputesCompletedFractionAndNextNode()
    {
        var task = CreateTask("任务");
        task.AddTimelineNode(CreateNode(task.Id, 0, NodeStatus.Completed), Now);
        task.AddTimelineNode(CreateNode(task.Id, 1, NodeStatus.Pending), Now);

        Assert.Equal(0.5m, task.Progress.Fraction);
        Assert.Equal(1, task.NextIncompleteNode?.Position);
    }

    private static DeskTask CreateTask(string? title) =>
        new(Guid.NewGuid(), title, null, null, null, null, Urgency.Normal, Now);

    private static TimelineNode CreateNode(Guid taskId, int position, NodeStatus status) =>
        new(Guid.NewGuid(), taskId, $"节点 {position}", null, null, null, null, null, status, position, Now);
}
