using DeskManager.Core.Windows;
using DeskManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace DeskManager.Infrastructure.Persistence;

public sealed class SqliteAppPreferencesService(DeskManagerDbContextFactory contextFactory) : IAppPreferencesService
{
    public async Task<AppPreferences> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var entity = await context.AppSettings.AsNoTracking().SingleOrDefaultAsync(item => item.Id == 1, cancellationToken).ConfigureAwait(false);
        return entity is null
            ? new AppPreferences(false, null, false, SortMode.Automatic, [])
            : new AppPreferences(entity.FirstRunCompleted, entity.StartupEnabled, entity.IslandPaused, entity.SortMode,
                JsonSerializer.Deserialize<long[]>(entity.DefaultReminderOffsetsJson)?.Select(TimeSpan.FromTicks).ToArray() ?? []);
    }

    public Task SaveFirstRunAsync(bool? startupEnabled, CancellationToken cancellationToken) =>
        UpdateAsync(entity => { entity.FirstRunCompleted = true; entity.StartupEnabled = startupEnabled; }, cancellationToken);

    public Task SetIslandPausedAsync(bool paused, CancellationToken cancellationToken) =>
        UpdateAsync(entity => entity.IslandPaused = paused, cancellationToken);

    public Task SetSortModeAsync(SortMode sortMode, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(sortMode)) throw new ArgumentOutOfRangeException(nameof(sortMode));
        return UpdateAsync(entity => entity.SortMode = sortMode, cancellationToken);
    }

    public Task SetDefaultReminderOffsetsAsync(IReadOnlyList<TimeSpan> offsets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offsets);
        if (offsets.Any(offset => offset < TimeSpan.Zero)) throw new ArgumentOutOfRangeException(nameof(offsets));
        var value = JsonSerializer.Serialize(offsets.Distinct().OrderByDescending(offset => offset).Select(offset => offset.Ticks));
        return UpdateAsync(entity => entity.DefaultReminderOffsetsJson = value, cancellationToken);
    }

    private async Task UpdateAsync(Action<AppSettingsEntity> update, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var entity = await context.AppSettings.SingleOrDefaultAsync(item => item.Id == 1, cancellationToken).ConfigureAwait(false);
        if (entity is null)
        {
            entity = new AppSettingsEntity { Id = 1, DefaultReminderOffsetsJson = "[]" };
            context.AppSettings.Add(entity);
        }

        update(entity);
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
