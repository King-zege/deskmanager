using DeskManager.Core.Persistence;
using DeskManager.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using DeskManager.Infrastructure.Resources;
using DeskManager.Core.Application;

namespace DeskManager.Infrastructure.Tests.Persistence;

public sealed class MigrationTests
{
    [Fact]
    public async Task Database_EmptyDatabase_UpgradesToLatestMigrationWithRequiredPragmas()
    {
        await using var database = new SqliteTestDatabase();

        var result = await new DatabaseInitializer(database.ContextFactory).InitializeAsync(CancellationToken.None);

        Assert.False(result.IsReadOnly);
        await using var connection = new SqliteConnection($"Data Source={database.DatabasePath};Foreign Keys=True;Pooling=False");
        await connection.OpenAsync();
        Assert.Equal(1L, await ScalarAsync(connection, "PRAGMA foreign_keys;"));
        Assert.Equal("wal", await ScalarTextAsync(connection, "PRAGMA journal_mode;"));
        Assert.Equal(4L, await ScalarAsync(connection, "SELECT COUNT(*) FROM __EFMigrationsHistory;"));
    }

    [Fact]
    public async Task Database_InitialSchema_UpgradesWithoutLosingExistingTasks()
    {
        await using var database = new SqliteTestDatabase();
        await using (var context = database.ContextFactory.CreateDbContext())
        {
            await context.GetService<IMigrator>().MigrateAsync("20260801154439_InitialTaskPersistence");
        }

        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        await repository.InsertAsync(task, [TestData.CreateEvent(task.Id)], CancellationToken.None);

        var result = await new DatabaseInitializer(database.ContextFactory).InitializeAsync(CancellationToken.None);

        Assert.False(result.IsReadOnly);
        Assert.NotNull(await repository.GetAsync(task.Id, CancellationToken.None));
        await using var connection = new SqliteConnection($"Data Source={database.DatabasePath};Pooling=False");
        await connection.OpenAsync();
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Resources';"));
        Assert.Equal(4L, await ScalarAsync(connection, "SELECT COUNT(*) FROM __EFMigrationsHistory;"));
    }

    [Fact]
    public async Task Database_ResourceSchema_UpgradesToPlanningSchemaWithoutLosingManagedResource()
    {
        await using var database = new SqliteTestDatabase();
        await using (var context = database.ContextFactory.CreateDbContext())
        {
            await context.GetService<IMigrator>().MigrateAsync("20260802125213_AddResourcesRemindersAndSettings");
        }

        var task = TestData.CreateTask();
        await new SqliteTaskRepository(database.ContextFactory).InsertAsync(task, [], CancellationToken.None);
        var selected = Path.Combine(database.RootPath, "managed.txt");
        await File.WriteAllTextAsync(selected, "migration fixture");
        var resource = await new SqliteResourceService(database.ContextFactory, new ManagedFileStore(database.LibraryPath), new FixedClock())
            .AddFileAsync(task.Id, selected, "managed.txt", true, CancellationToken.None);

        var result = await new DatabaseInitializer(database.ContextFactory).InitializeAsync(CancellationToken.None);

        Assert.False(result.IsReadOnly);
        await using var latest = database.ContextFactory.CreateDbContext();
        Assert.True(await latest.Resources.AnyAsync(item => item.Id == resource.Id));
        await using var connection = new SqliteConnection($"Data Source={database.DatabasePath};Pooling=False");
        await connection.OpenAsync();
        Assert.Equal(1L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='PlanningSessions';"));
    }

    [Fact]
    public async Task Database_InitialMigration_DownIsRollbackCapable()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        await using var context = database.ContextFactory.CreateDbContext();
        var migrator = context.GetService<IMigrator>();

        await migrator.MigrateAsync(Migration.InitialDatabase);

        await using var connection = new SqliteConnection($"Data Source={database.DatabasePath};Pooling=False");
        await connection.OpenAsync();
        Assert.Equal(0L, await ScalarAsync(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='Tasks';"));
    }

    [Fact]
    public async Task Database_MigrationFailure_EntersReadOnlyProtectionWhileExistingDataRemainsQueryable()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        await repository.InsertAsync(task, [TestData.CreateEvent(task.Id)], CancellationToken.None);

        await using (var connection = new SqliteConnection($"Data Source={database.DatabasePath};Foreign Keys=True;Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM __EFMigrationsHistory;";
            await command.ExecuteNonQueryAsync();
        }

        var initialization = await new DatabaseInitializer(database.ContextFactory).InitializeAsync(CancellationToken.None);
        var protectedRepository = new SqliteTaskRepository(database.ContextFactory, initialization.IsReadOnly);

        Assert.True(initialization.IsReadOnly);
        Assert.Equal("MigrationFailed", initialization.ErrorCode);
        Assert.NotNull(await protectedRepository.GetAsync(task.Id, CancellationToken.None));
        await Assert.ThrowsAsync<ReadOnlyProtectionException>(() =>
            protectedRepository.InsertAsync(TestData.CreateTask(), [], CancellationToken.None));
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<string> ScalarTextAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => TestData.Now;
    }
}
