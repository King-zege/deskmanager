using DeskManager.Core.Domain;

namespace DeskManager.Core.Persistence;

public interface ITaskRepository
{
    Task InsertAsync(DeskTask task, IReadOnlyList<TaskChangeEvent> changeEvents, CancellationToken cancellationToken);

    Task UpdateAsync(
        DeskTask task,
        long expectedVersion,
        IReadOnlyList<TaskChangeEvent> changeEvents,
        CancellationToken cancellationToken);

    Task SaveManualOrderAsync(
        IReadOnlyList<Guid> orderedTaskIds,
        IReadOnlyList<TaskChangeEvent> changeEvents,
        CancellationToken cancellationToken);

    Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TaskSummary>> ListActiveAsync(SortMode sortMode, CancellationToken cancellationToken);
}
