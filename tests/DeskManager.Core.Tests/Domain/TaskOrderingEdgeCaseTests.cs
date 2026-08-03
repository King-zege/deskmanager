using DeskManager.Core.Domain;

namespace DeskManager.Core.Tests.Domain;

public sealed class TaskOrderingEdgeCaseTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void FR030_NullInputAndUnknownSortMode_Reject()
    {
        Assert.Throws<ArgumentNullException>(() => TaskOrdering.Sort(null!, SortMode.Automatic));
        Assert.Throws<DomainRuleException>(() => TaskOrdering.Sort([], (SortMode)99));
    }

    [Fact]
    public void FR031_CustomSort_PlacesMissingRanksLastThenUsesId()
    {
        var ranked = Create(Guid.Parse("00000000-0000-0000-0000-000000000003"));
        var firstUnranked = Create(Guid.Parse("00000000-0000-0000-0000-000000000001"));
        var secondUnranked = Create(Guid.Parse("00000000-0000-0000-0000-000000000002"));
        ranked.SetManualRank(10m);

        var result = TaskOrdering.Sort([secondUnranked, ranked, firstUnranked], SortMode.Custom);

        Assert.Equal([ranked.Id, firstUnranked.Id, secondUnranked.Id], result.Select(task => task.Id));
    }

    public static TheoryData<decimal?, decimal?, decimal> RankBoundaries => new()
    {
        { null, null, 1024m },
        { null, 2048m, 1024m },
        { 2048m, null, 3072m },
        { 1024m, 2048m, 1536m },
    };

    [Theory]
    [MemberData(nameof(RankBoundaries))]
    public void FR031_RankBetween_HandlesListBoundaries(decimal? previous, decimal? next, decimal expected)
    {
        Assert.Equal(expected, TaskOrdering.RankBetween(previous, next));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void FR031_RankBetweenNonIncreasingNeighbors_Rejects(decimal previous, decimal next)
    {
        Assert.Throws<DomainRuleException>(() => TaskOrdering.RankBetween(previous, next));
    }

    [Fact]
    public void FR031_ApplyOrderNullInputs_Reject()
    {
        Assert.Throws<ArgumentNullException>(() => TaskOrdering.ApplyOrder(null!, [], SortMode.Custom));
        Assert.Throws<ArgumentNullException>(() => TaskOrdering.ApplyOrder([], null!, SortMode.Custom));
    }

    [Fact]
    public void FR031_ApplyOrderInvalidSets_RejectWithoutMutation()
    {
        var first = Create(Guid.NewGuid());
        var second = Create(Guid.NewGuid());

        Assert.Throws<DomainRuleException>(() => TaskOrdering.ApplyOrder([first, second], [first.Id], SortMode.Custom));
        Assert.Throws<DomainRuleException>(() => TaskOrdering.ApplyOrder([first, second], [first.Id, first.Id], SortMode.Custom));
        Assert.Throws<DomainRuleException>(() => TaskOrdering.ApplyOrder([first, second], [first.Id, Guid.NewGuid()], SortMode.Custom));
        Assert.Null(first.ManualRank);
        Assert.Null(second.ManualRank);
    }

    [Fact]
    public void FR031_ApplyOrderValidSet_AssignsNormalizedRanksAndReturnsRequestedOrder()
    {
        var first = Create(Guid.NewGuid());
        var second = Create(Guid.NewGuid());

        var result = TaskOrdering.ApplyOrder([first, second], [second.Id, first.Id], SortMode.Custom);

        Assert.Equal([second.Id, first.Id], result.Select(task => task.Id));
        Assert.Equal(1024m, second.ManualRank);
        Assert.Equal(2048m, first.ManualRank);
    }

    private static DeskTask Create(Guid id) =>
        new(id, id.ToString(), null, null, null, null, Urgency.Normal, Now);
}
