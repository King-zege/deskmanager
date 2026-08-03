using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;

namespace DeskManager.Infrastructure.Persistence;

public sealed class SqliteActiveTaskQuery(ITaskRepository repository) : IActiveTaskQuery
{
    public Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken) =>
        repository.ListActiveAsync(sortMode, cancellationToken);
}
