using System.Diagnostics;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace DeskManager.Infrastructure.Tests.Persistence;

public sealed class RepositoryTests
{
    [Fact]
    public async Task FR020_FR024_InsertAndRead_TaskNodesAndAuditArePersistedTogether()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        var node = TestData.CreateNode(task.Id, 0, NodeStatus.Pending);
        task.AddTimelineNode(node, TestData.Now);

        await repository.InsertAsync(task, [TestData.CreateEvent(task.Id)], CancellationToken.None);
        var loaded = await repository.GetAsync(task.Id, CancellationToken.None);

        Assert.NotNull(loaded);
        Assert.Equal(task.Title, loaded.Title);
        Assert.Equal(task.Version, loaded.Version);
        Assert.Equal(task.DeadlineUtc, loaded.DeadlineUtc);
        Assert.Equal("UTC", loaded.DeadlineTimeZoneId);
        Assert.Equal(node.Id, Assert.Single(loaded.TimelineNodes).Id);
        Assert.Equal(1L, await CountAsync(database.DatabasePath, "TaskChangeEvents"));
    }

    [Fact]
    public async Task Database_ForeignKeysAndUniqueNodePosition_AreEnforced()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        task.AddTimelineNode(TestData.CreateNode(task.Id, 0, NodeStatus.Pending), TestData.Now);
        task.AddTimelineNode(TestData.CreateNode(task.Id, 1, NodeStatus.Pending), TestData.Now);
        await repository.InsertAsync(task, [], CancellationToken.None);

        await using var connection = new SqliteConnection($"Data Source={database.DatabasePath};Foreign Keys=True;Pooling=False");
        await connection.OpenAsync();
        var orphan = connection.CreateCommand();
        orphan.CommandText = "INSERT INTO TimelineNodes (Id,TaskId,Title,Status,Position,CreatedAtUtc,UpdatedAtUtc) VALUES ($id,$task,'orphan',0,0,$now,$now);";
        orphan.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
        orphan.Parameters.AddWithValue("$task", Guid.NewGuid().ToString());
        orphan.Parameters.AddWithValue("$now", TestData.Now.ToString("O"));
        await Assert.ThrowsAsync<SqliteException>(() => orphan.ExecuteNonQueryAsync());

        var duplicatePosition = connection.CreateCommand();
        duplicatePosition.CommandText = "INSERT INTO TimelineNodes (Id,TaskId,Title,Status,Position,CreatedAtUtc,UpdatedAtUtc) VALUES ($id,$task,'duplicate',0,0,$now,$now);";
        duplicatePosition.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
        duplicatePosition.Parameters.AddWithValue("$task", task.Id.ToString());
        duplicatePosition.Parameters.AddWithValue("$now", TestData.Now.UtcTicks);
        await Assert.ThrowsAsync<SqliteException>(() => duplicatePosition.ExecuteNonQueryAsync());
    }

    [Fact]
    public async Task Database_AuditInsertFailure_RollsBackBusinessData()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        await ExecuteAsync(database.DatabasePath,
            "CREATE TRIGGER RejectAudit BEFORE INSERT ON TaskChangeEvents BEGIN SELECT RAISE(FAIL, 'synthetic audit failure'); END;");
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();

        await Assert.ThrowsAnyAsync<Exception>(() =>
            repository.InsertAsync(task, [TestData.CreateEvent(task.Id)], CancellationToken.None));

        Assert.Equal(0L, await CountAsync(database.DatabasePath, "Tasks"));
        Assert.Equal(0L, await CountAsync(database.DatabasePath, "TaskChangeEvents"));
    }

    [Fact]
    public async Task Database_StaleVersionUpdate_RejectsWithoutAddingAuditEvent()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        await repository.InsertAsync(task, [], CancellationToken.None);
        var expectedVersion = task.Version;
        var cancelEvent = task.Cancel(TestData.Now.AddMinutes(1), Guid.NewGuid());
        await repository.UpdateAsync(task, expectedVersion, [cancelEvent], CancellationToken.None);
        var reactivateEvent = task.Reactivate(TestData.Now.AddMinutes(2), Guid.NewGuid());

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            repository.UpdateAsync(task, expectedVersion, [reactivateEvent], CancellationToken.None));

        Assert.Equal(1L, await CountAsync(database.DatabasePath, "TaskChangeEvents"));
        Assert.Equal(TaskLifecycle.Archived, (await repository.GetAsync(task.Id, CancellationToken.None))!.Lifecycle);
    }

    [Fact]
    public async Task Database_UpdateAddsNewNodeAndMissingTaskRejects()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var task = TestData.CreateTask();
        await repository.InsertAsync(task, [], CancellationToken.None);
        var expectedVersion = task.Version;
        task.AddTimelineNode(TestData.CreateNode(task.Id, 0, NodeStatus.Pending), TestData.Now);

        await repository.UpdateAsync(task, expectedVersion, [TestData.CreateEvent(task.Id)], CancellationToken.None);

        Assert.Single((await repository.GetAsync(task.Id, CancellationToken.None))!.TimelineNodes);
        var missing = TestData.CreateTask();
        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            repository.UpdateAsync(missing, missing.Version, [TestData.CreateEvent(missing.Id)], CancellationToken.None));
        Assert.Null(await repository.GetAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task FR030_ListActive_UsesStableSortAndReturnsProgressAndNextNode()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var low = TestData.CreateTask(Urgency.Low);
        var critical = TestData.CreateTask(Urgency.Critical);
        critical.AddTimelineNode(TestData.CreateNode(critical.Id, 0, NodeStatus.Completed), TestData.Now);
        critical.AddTimelineNode(TestData.CreateNode(critical.Id, 1, NodeStatus.Pending), TestData.Now);
        await repository.InsertAsync(low, [], CancellationToken.None);
        await repository.InsertAsync(critical, [], CancellationToken.None);

        var result = await repository.ListActiveAsync(SortMode.Automatic, CancellationToken.None);

        Assert.Equal([critical.Id, low.Id], result.Select(task => task.Id));
        Assert.Equal(1, result[0].CompletedNodes);
        Assert.Equal(2, result[0].TotalNodes);
        Assert.Equal("节点 1", result[0].NextIncompleteNodeTitle);
    }

    [Fact]
    public async Task FR031_CustomSortPersistsAndUnknownSortModeRejects()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var first = TestData.CreateTask(Urgency.Low);
        var second = TestData.CreateTask(Urgency.Critical);
        TaskOrdering.ApplyOrder([first, second], [first.Id, second.Id], SortMode.Custom);
        await repository.InsertAsync(first, [], CancellationToken.None);
        await repository.InsertAsync(second, [], CancellationToken.None);

        var result = await repository.ListActiveAsync(SortMode.Custom, CancellationToken.None);

        Assert.Equal([first.Id, second.Id], result.Select(task => task.Id));
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            repository.ListActiveAsync((SortMode)99, CancellationToken.None));
    }

    [Fact]
    public async Task Database_WalAllowsWriterWhileReaderTransactionIsOpen()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        await using var readerConnection = new SqliteConnection($"Data Source={database.DatabasePath};Foreign Keys=True;Pooling=False");
        await readerConnection.OpenAsync();
        await using var readerTransaction = readerConnection.BeginTransaction(deferred: true);
        await using var readerCommand = readerConnection.CreateCommand();
        readerCommand.Transaction = readerTransaction;
        readerCommand.CommandText = "SELECT COUNT(*) FROM Tasks;";
        _ = await readerCommand.ExecuteScalarAsync();

        var repository = new SqliteTaskRepository(database.ContextFactory);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        await repository.InsertAsync(TestData.CreateTask(), [], timeout.Token);

        await readerTransaction.CommitAsync();
        Assert.Equal(1L, await CountAsync(database.DatabasePath, "Tasks"));
    }

    [Fact]
    public async Task Performance_TenThousandActiveTasks_QueryP95IsBelowBudgetAndUsesIndex()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        await SeedTasksAsync(database.DatabasePath, 10_000);
        var repository = new SqliteTaskRepository(database.ContextFactory);
        var samples = new List<long>();

        for (var run = 0; run < 5; run++)
        {
            var stopwatch = Stopwatch.StartNew();
            var tasks = await repository.ListActiveAsync(SortMode.Automatic, CancellationToken.None);
            stopwatch.Stop();
            Assert.Equal(10_000, tasks.Count);
            samples.Add(stopwatch.ElapsedMilliseconds);
        }

        samples.Sort();
        Assert.True(samples[^1] < 200, $"Observed query samples: {string.Join(", ", samples)} ms");
        var plan = await ScalarTextAsync(database.DatabasePath,
            "EXPLAIN QUERY PLAN SELECT Id FROM Tasks WHERE Lifecycle=0 ORDER BY Urgency, DeadlineUtc, CreatedAtUtc, Id;");
        Assert.Contains("IX_Tasks_AutomaticSort", plan, StringComparison.Ordinal);
    }

    private static async Task SeedTasksAsync(string databasePath, int count)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath};Foreign Keys=True;Pooling=False");
        await connection.OpenAsync();
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync();
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO Tasks (Id,Title,Urgency,Lifecycle,CreatedAtUtc,UpdatedAtUtc,Version) VALUES ($id,$title,$urgency,0,$created,$created,1);";
        var id = command.Parameters.Add("$id", SqliteType.Text);
        var title = command.Parameters.Add("$title", SqliteType.Text);
        var urgency = command.Parameters.Add("$urgency", SqliteType.Integer);
        var created = command.Parameters.Add("$created", SqliteType.Text);
        created.Value = TestData.Now.ToString("O");
        for (var index = 0; index < count; index++)
        {
            id.Value = Guid.NewGuid().ToString();
            title.Value = $"Task {index}";
            urgency.Value = index % 4;
            await command.ExecuteNonQueryAsync();
        }

        await transaction.CommitAsync();
    }

    private static async Task<long> CountAsync(string databasePath, string table)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {table};";
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string> ScalarTextAsync(string databasePath, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={databasePath};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        var lines = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            lines.Add(reader.GetString(3));
        }

        return string.Join(Environment.NewLine, lines);
    }
}
