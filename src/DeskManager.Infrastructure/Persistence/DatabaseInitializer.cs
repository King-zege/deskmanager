using DeskManager.Core.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Persistence;

public sealed class DatabaseInitializer(DeskManagerDbContextFactory contextFactory) : IDatabaseInitializer
{
    public async Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = contextFactory.CreateDbContext();
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=ON;", cancellationToken).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken).ConfigureAwait(false);
            return new DatabaseInitializationResult(false, null);
        }
        catch (Exception exception) when (exception is SqliteException or InvalidOperationException)
        {
            return new DatabaseInitializationResult(true, "MigrationFailed");
        }
    }
}
