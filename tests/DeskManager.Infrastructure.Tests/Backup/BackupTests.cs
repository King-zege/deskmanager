using System.IO.Compression;
using System.Text.Json;
using DeskManager.Core.Backup;
using DeskManager.Core.Domain;
using DeskManager.Infrastructure.Backup;
using DeskManager.Infrastructure.Persistence;
using DeskManager.Infrastructure.Reminders;
using DeskManager.Infrastructure.Resources;
using DeskManager.Infrastructure.Tests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Tests.Backup;

public sealed class BackupTests
{
    [Fact]
    public async Task ExportAndImport_RoundTripsRelationshipsAndManagedFiles_ThenSkipsIdenticalReimport()
    {
        await using var source = new SqliteTestDatabase();
        await source.InitializeAsync();
        var task = TestData.CreateTask();
        var node = TestData.CreateNode(task.Id, 0, NodeStatus.InProgress);
        task.AddTimelineNode(node, TestData.Now);
        await new SqliteTaskRepository(source.ContextFactory).InsertAsync(task, [TestData.CreateEvent(task.Id)], CancellationToken.None);
        var selected = Path.Combine(source.RootPath, "selected.txt");
        await File.WriteAllTextAsync(selected, "managed attachment");
        var resourceService = new SqliteResourceService(source.ContextFactory, new ManagedFileStore(source.LibraryPath), new FixedClock(TestData.Now));
        var resource = await resourceService.AddFileAsync(task.Id, selected, "attachment.txt", true, CancellationToken.None);
        await new SqliteReminderService(source.ContextFactory).SetOffsetsAsync(task.Id, [TimeSpan.FromHours(1)], CancellationToken.None);
        var backupPath = Path.Combine(source.RootPath, "backup.deskmanager.zip");
        var exporter = new ZipBackupService(source.ContextFactory, source.LibraryPath, "1.0.0");

        var manifest = await exporter.ExportAsync(backupPath, CancellationToken.None);

        Assert.Equal(1, manifest.FormatVersion);
        Assert.Contains(manifest.Entries, entry => entry.Path == "data/tasks.json");
        Assert.Contains(manifest.Entries, entry => entry.Path.StartsWith("library/", StringComparison.Ordinal));

        await using var target = new SqliteTestDatabase();
        await target.InitializeAsync();
        var importer = new ZipBackupService(target.ContextFactory, target.LibraryPath, "1.0.0");
        var preview = await importer.PreviewImportAsync(backupPath, CancellationToken.None);
        var result = await importer.ImportAsync(new ValidatedImport(preview, preview.ValidationToken), CancellationToken.None);

        Assert.Equal(1, result.ImportedTasks);
        var imported = await new SqliteTaskRepository(target.ContextFactory).GetAsync(task.Id, CancellationToken.None);
        Assert.NotNull(imported);
        Assert.Equal(node.Id, Assert.Single(imported.TimelineNodes).Id);
        var importedResource = Assert.Single(await new SqliteResourceService(target.ContextFactory, new ManagedFileStore(target.LibraryPath), new FixedClock(TestData.Now))
            .ListAsync(task.Id, CancellationToken.None));
        Assert.Equal(resource.Id, importedResource.Id);
        Assert.True(await new ManagedFileStore(target.LibraryPath).VerifyAsync(importedResource, CancellationToken.None));
        Assert.Single(await new SqliteReminderService(target.ContextFactory).ListAsync(task.Id, CancellationToken.None));

        var secondPreview = await importer.PreviewImportAsync(backupPath, CancellationToken.None);
        var second = await importer.ImportAsync(new ValidatedImport(secondPreview, secondPreview.ValidationToken), CancellationToken.None);
        Assert.Equal(1, second.SkippedRecords);
        Assert.Equal(0, second.ImportedTasks);
    }

    [Fact]
    public async Task Import_ConflictingTaskCreatesCopyAndKeepsOriginal()
    {
        await using var source = new SqliteTestDatabase();
        await source.InitializeAsync();
        var original = TestData.CreateTask();
        await new SqliteTaskRepository(source.ContextFactory).InsertAsync(original, [], CancellationToken.None);
        var backupPath = Path.Combine(source.RootPath, "conflict.zip");
        await new ZipBackupService(source.ContextFactory, source.LibraryPath, "1").ExportAsync(backupPath, CancellationToken.None);

        await using var target = new SqliteTestDatabase();
        await target.InitializeAsync();
        var local = new DeskTask(original.Id, "Local title", null, null, original.DeadlineUtc, "UTC", Urgency.High, TestData.Now);
        await new SqliteTaskRepository(target.ContextFactory).InsertAsync(local, [], CancellationToken.None);
        var importer = new ZipBackupService(target.ContextFactory, target.LibraryPath, "1");
        var preview = await importer.PreviewImportAsync(backupPath, CancellationToken.None);

        Assert.Equal("CreateImportedCopy", Assert.Single(preview.Conflicts).Resolution);
        var result = await importer.ImportAsync(new ValidatedImport(preview, preview.ValidationToken), CancellationToken.None);

        Assert.Equal(1, result.CopiedConflicts);
        await using var context = target.ContextFactory.CreateDbContext();
        var titles = await context.Tasks.AsNoTracking().OrderBy(task => task.Title).Select(task => task.Title).ToArrayAsync();
        Assert.Equal(2, titles.Length);
        Assert.Contains(titles, title => title.EndsWith("（导入副本）", StringComparison.Ordinal));
        Assert.Contains("Local title", titles);
    }

    [Fact]
    public async Task Preview_RejectsTraversalAndDoesNotWriteDatabase()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var valid = Path.Combine(database.RootPath, "valid.zip");
        var service = new ZipBackupService(database.ContextFactory, database.LibraryPath, "1");
        await service.ExportAsync(valid, CancellationToken.None);
        var malicious = Path.Combine(database.RootPath, "malicious.zip");
        File.Copy(valid, malicious);
        using (var archive = ZipFile.Open(malicious, ZipArchiveMode.Update))
        {
            var entry = archive.CreateEntry("../escape.txt");
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync("blocked");
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewImportAsync(malicious, CancellationToken.None));
        await using var context = database.ContextFactory.CreateDbContext();
        Assert.Equal(0, await context.Tasks.CountAsync());
        Assert.False(File.Exists(Path.Combine(database.RootPath, "escape.txt")));
    }

    [Fact]
    public async Task Import_RequiresOneTimePreviewTokenAndDetectsArchiveChanges()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var path = Path.Combine(database.RootPath, "token.zip");
        var service = new ZipBackupService(database.ContextFactory, database.LibraryPath, "1");
        await service.ExportAsync(path, CancellationToken.None);
        var preview = await service.PreviewImportAsync(path, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(
            new ValidatedImport(preview, "invalid"), CancellationToken.None));

        var fresh = await service.PreviewImportAsync(path, CancellationToken.None);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var manifest = archive.GetEntry("manifest.json")!;
            manifest.Delete();
            var replacement = archive.CreateEntry("manifest.json");
            await using var writer = new StreamWriter(replacement.Open());
            await writer.WriteAsync("{}");
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => service.ImportAsync(
            new ValidatedImport(fresh, fresh.ValidationToken), CancellationToken.None));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Preview_RejectsFutureVersionAndCorruptHash(bool futureVersion)
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var path = Path.Combine(database.RootPath, "invalid-manifest.zip");
        var service = new ZipBackupService(database.ContextFactory, database.LibraryPath, "1");
        await service.ExportAsync(path, CancellationToken.None);
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var manifestEntry = archive.GetEntry("manifest.json")!;
            BackupManifest manifest;
            await using (var input = manifestEntry.Open())
            {
                manifest = (await JsonSerializer.DeserializeAsync<BackupManifest>(input, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
            }

            manifestEntry.Delete();
            var changed = futureVersion
                ? manifest with { FormatVersion = manifest.FormatVersion + 1 }
                : manifest with { Entries = manifest.Entries.Select((entry, index) => index == 0 ? entry with { Sha256 = new string('0', 64) } : entry).ToArray() };
            var replacement = archive.CreateEntry("manifest.json");
            await using var output = replacement.Open();
            await JsonSerializer.SerializeAsync(output, changed, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewImportAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task Export_DoesNotContainCredentialSecret()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        const string syntheticSecret = "dm_test_secret_never_export";
        await using (var context = database.ContextFactory.CreateDbContext())
        {
            context.AppSettings.Add(new AppSettingsEntity
            {
                Id = 1,
                DefaultReminderOffsetsJson = "[]",
                CredentialResourceIdentifier = "DeskManager/provider",
            });
            await context.SaveChangesAsync();
        }

        var path = Path.Combine(database.RootPath, "no-secret.zip");
        await new ZipBackupService(database.ContextFactory, database.LibraryPath, "1").ExportAsync(path, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(path);
        var archiveText = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(syntheticSecret, archiveText, StringComparison.Ordinal);
        using var archive = ZipFile.OpenRead(path);
        Assert.DoesNotContain(archive.Entries, entry => entry.FullName.Contains("credential", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FixedClock(DateTimeOffset value) : DeskManager.Core.Application.IClock
    {
        public DateTimeOffset UtcNow => value;
    }
}
