namespace DeskManager.Core.Domain;

public static class TaskOrdering
{
    private const decimal RankInterval = 1024m;

    public static IReadOnlyList<DeskTask> Sort(IEnumerable<DeskTask> tasks, SortMode mode)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        if (!Enum.IsDefined(mode))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Sort mode must be valid.");
        }

        return mode == SortMode.Automatic
            ? tasks.OrderBy(task => task.Urgency)
                .ThenByDescending(task => task.DeadlineUtc.HasValue)
                .ThenBy(task => task.DeadlineUtc)
                .ThenBy(task => task.CreatedAtUtc)
                .ThenBy(task => task.Id)
                .ToArray()
            : tasks.OrderBy(task => task.ManualRank ?? decimal.MaxValue)
                .ThenBy(task => task.Id)
                .ToArray();
    }

    public static IReadOnlyList<DeskTask> InitializeCustomRanks(IEnumerable<DeskTask> tasks)
    {
        var ordered = Sort(tasks, SortMode.Automatic);
        for (var index = 0; index < ordered.Count; index++)
        {
            ordered[index].SetManualRank((index + 1) * RankInterval);
        }

        return ordered;
    }

    public static decimal RankBetween(decimal? previous, decimal? next)
    {
        if (previous is null && next is null)
        {
            return RankInterval;
        }

        if (previous is null)
        {
            return next!.Value - RankInterval;
        }

        if (next is null)
        {
            return previous.Value + RankInterval;
        }

        if (previous >= next)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Previous rank must be less than next rank.");
        }

        return previous.Value + ((next.Value - previous.Value) / 2m);
    }

    public static IReadOnlyList<DeskTask> ApplyOrder(
        IEnumerable<DeskTask> tasks,
        IReadOnlyList<Guid> orderedTaskIds,
        SortMode mode)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(orderedTaskIds);
        if (mode != SortMode.Custom)
        {
            throw new DomainRuleException(
                DomainErrorCodes.ManualReorderRequiresCustomMode,
                "Manual reordering requires custom sort mode.");
        }

        var taskList = tasks.ToArray();
        if (orderedTaskIds.Count != taskList.Length
            || orderedTaskIds.Distinct().Count() != orderedTaskIds.Count
            || taskList.Select(task => task.Id).ToHashSet().SetEquals(orderedTaskIds) is false)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Ordered task IDs must contain every task exactly once.");
        }

        var byId = taskList.ToDictionary(task => task.Id);
        for (var index = 0; index < orderedTaskIds.Count; index++)
        {
            byId[orderedTaskIds[index]].SetManualRank((index + 1) * RankInterval);
        }

        return orderedTaskIds.Select(id => byId[id]).ToArray();
    }
}
