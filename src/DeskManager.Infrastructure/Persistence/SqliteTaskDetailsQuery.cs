using DeskManager.Core.Persistence;
using DeskManager.Core.Windows;

namespace DeskManager.Infrastructure.Persistence;

public sealed class SqliteTaskDetailsQuery(ITaskRepository repository) : ITaskDetailsQuery
{
    public Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken) =>
        repository.GetAsync(taskId, cancellationToken);
}
