using DeskManager.Core.Domain;
using DeskManager.Infrastructure.Persistence;

namespace DeskManager.Infrastructure.Tests.Persistence;

public sealed class AppPreferencesTests
{
    [Fact]
    public async Task Preferences_ArePersistedAcrossServiceInstances()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var service = new SqliteAppPreferencesService(database.ContextFactory);

        await service.SaveFirstRunAsync(true, CancellationToken.None);
        await service.SetIslandPausedAsync(true, CancellationToken.None);
        await service.SetSortModeAsync(SortMode.Custom, CancellationToken.None);
        await service.SetDefaultReminderOffsetsAsync([TimeSpan.FromMinutes(15), TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)], CancellationToken.None);

        var reloaded = await new SqliteAppPreferencesService(database.ContextFactory).LoadAsync(CancellationToken.None);
        Assert.True(reloaded.FirstRunCompleted);
        Assert.True(reloaded.StartupEnabled);
        Assert.True(reloaded.IslandPaused);
        Assert.Equal(SortMode.Custom, reloaded.SortMode);
        Assert.Equal([TimeSpan.FromHours(1), TimeSpan.FromMinutes(15)], reloaded.DefaultReminderOffsets);
    }

    [Fact]
    public async Task Preferences_UnknownSortModeIsRejectedWithoutWriting()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var service = new SqliteAppPreferencesService(database.ContextFactory);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            service.SetSortModeAsync((SortMode)99, CancellationToken.None));

        Assert.Equal(SortMode.Automatic, (await service.LoadAsync(CancellationToken.None)).SortMode);
    }
}
