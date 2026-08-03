using DeskManager.Core.Domain;

namespace DeskManager.Infrastructure.Tests.Persistence;

internal static class TestData
{
    public static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    public static DeskTask CreateTask(Urgency urgency = Urgency.Normal) =>
        new(Guid.NewGuid(), "合成任务", "说明", "# 备注", Now.AddDays(1), "UTC", urgency, Now);

    public static TimelineNode CreateNode(Guid taskId, int position, NodeStatus status) =>
        new(Guid.NewGuid(), taskId, $"节点 {position}", null, null, null, null, null, status, position, Now);

    public static TaskChangeEvent CreateEvent(Guid taskId) => new(
        Guid.NewGuid(),
        taskId,
        "TaskCreated",
        Now,
        ChangeSource.User,
        new Dictionary<string, string?> { ["TitleChanged"] = "true" },
        Guid.NewGuid());
}
