using DeskManager.Infrastructure.Persistence;
using DeskManager.Infrastructure.Resources;
using DeskManager.Infrastructure.Tests.Persistence;
using DeskManager.Core.Application;

namespace DeskManager.Infrastructure.Tests.Resources;

public sealed class ResourceServiceTests
{
    [Fact]
    public async Task FR050_Rename_ChangesOnlyDisplayName()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var task = TestData.CreateTask();
        await new SqliteTaskRepository(database.ContextFactory).InsertAsync(task, [], CancellationToken.None);
        var service = new SqliteResourceService(database.ContextFactory, new ManagedFileStore(database.LibraryPath), new FixedClock(TestData.Now));
        var original = await service.AddUrlAsync(task.Id, new Uri("https://example.test/reference"), "旧名称", CancellationToken.None);

        var renamed = await service.RenameAsync(original.Id, "新名称", CancellationToken.None);

        Assert.Equal("新名称", renamed.DisplayName);
        Assert.Equal(original.Url, renamed.Url);
        Assert.Equal("新名称", Assert.Single(await service.ListAsync(task.Id, CancellationToken.None)).DisplayName);
    }

    private sealed class FixedClock(DateTimeOffset value) : IClock
    {
        public DateTimeOffset UtcNow => value;
    }
}
