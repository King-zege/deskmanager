namespace DeskManager.Core.Persistence;

public abstract class PersistenceException : Exception
{
    protected PersistenceException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    public string Code { get; }
}

public sealed class ConcurrencyConflictException : PersistenceException
{
    public ConcurrencyConflictException(Guid taskId, Exception? innerException = null)
        : base("ConcurrencyConflict", $"Task {taskId:D} was modified by another operation.", innerException)
    {
        TaskId = taskId;
    }

    public Guid TaskId { get; }
}

public sealed class ReadOnlyProtectionException : PersistenceException
{
    public ReadOnlyProtectionException()
        : base("DatabaseReadOnly", "The database is in read-only protection mode.")
    {
    }
}

public sealed record DatabaseInitializationResult(bool IsReadOnly, string? ErrorCode);

public interface IDatabaseInitializer
{
    Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken);
}
