using DeskManager.Core.Domain;

namespace DeskManager.Core.Tests.Domain;

public sealed class TaskOrderingTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR030_AutomaticSort_UsesAllStableKeysInSpecifiedOrder()
    {
        var oldestId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var newestId = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var tasks = new[]
        {
            Create(newestId, Urgency.High, Now.AddDays(2), Now),
            Create(Guid.NewGuid(), Urgency.Critical, null, Now),
            Create(oldestId, Urgency.High, Now.AddDays(2), Now),
            Create(Guid.NewGuid(), Urgency.Low, Now.AddDays(1), Now),
            Create(Guid.NewGuid(), Urgency.High, Now.AddDays(1), Now.AddHours(1)),
            Create(Guid.NewGuid(), Urgency.High, null, Now.AddHours(-1)),
        };

        var result = TaskOrdering.Sort(tasks, SortMode.Automatic);

        Assert.Equal(Urgency.Critical, result[0].Urgency);
        Assert.Equal(Now.AddDays(1), result[1].DeadlineUtc);
        Assert.Equal(oldestId, result[2].Id);
        Assert.Equal(newestId, result[3].Id);
        Assert.Null(result[4].DeadlineUtc);
        Assert.Equal(Urgency.Low, result[5].Urgency);
    }

    [Fact]
    public void FR031_SwitchToCustom_InitializesRanksFromCurrentAutomaticOrder()
    {
        var low = Create(Guid.NewGuid(), Urgency.Low, null, Now);
        var critical = Create(Guid.NewGuid(), Urgency.Critical, null, Now);

        var initialized = TaskOrdering.InitializeCustomRanks([low, critical]);

        Assert.Equal([critical.Id, low.Id], initialized.Select(task => task.Id));
        Assert.True(critical.ManualRank < low.ManualRank);
    }

    [Fact]
    public void FR031_CustomSort_UsesTaskIdAsStableTieBreaker()
    {
        var first = Create(Guid.Parse("00000000-0000-0000-0000-000000000001"), Urgency.Low, null, Now);
        var second = Create(Guid.Parse("00000000-0000-0000-0000-000000000002"), Urgency.Critical, null, Now);

        TaskOrdering.ApplyOrder([first, second], [first.Id, second.Id], SortMode.Custom);
        first.SetManualRank(second.ManualRank!.Value);
        var result = TaskOrdering.Sort([second, first], SortMode.Custom);

        Assert.Equal([first.Id, second.Id], result.Select(task => task.Id));
    }

    [Fact]
    public void FR033_AutomaticModeManualReorder_RejectsWithoutMutatingRanks()
    {
        var first = Create(Guid.NewGuid(), Urgency.Normal, null, Now);
        var second = Create(Guid.NewGuid(), Urgency.Normal, null, Now);

        var error = Assert.Throws<DomainRuleException>(() =>
            TaskOrdering.ApplyOrder([first, second], [second.Id, first.Id], SortMode.Automatic));

        Assert.Equal(DomainErrorCodes.ManualReorderRequiresCustomMode, error.Code);
        Assert.Null(first.ManualRank);
        Assert.Null(second.ManualRank);
    }

    [Fact]
    public void FR031_RepeatedMidpointInsertions_PreserveStrictOrdering()
    {
        decimal previous = 0m;
        decimal next = 1024m;

        for (var index = 0; index < 20; index++)
        {
            var inserted = TaskOrdering.RankBetween(previous, next);
            Assert.InRange(inserted, previous + decimal.One / 1_000_000m, next - decimal.One / 1_000_000m);
            next = inserted;
        }
    }

    private static DeskTask Create(Guid id, Urgency urgency, DateTimeOffset? deadline, DateTimeOffset createdAt) =>
        new(id, id.ToString(), null, null, deadline, deadline is null ? null : "UTC", urgency, createdAt);
}
