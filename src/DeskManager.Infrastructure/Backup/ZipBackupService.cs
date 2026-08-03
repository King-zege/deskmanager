using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DeskManager.Core.Backup;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Backup;

public sealed class ZipBackupService(
    DeskManagerDbContextFactory contextFactory,
    string libraryRoot,
    string applicationVersion) : IBackupService
{
    private const int CurrentFormatVersion = 1;
    private const int MaximumEntries = 10_000;
    private const long MaximumEntryBytes = 256L * 1024 * 1024;
    private const long MaximumExpandedBytes = 1024L * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly ConcurrentDictionary<string, (string SourcePath, string ManifestHash)> _validations = new(StringComparer.Ordinal);
    private readonly string _libraryRoot = Path.GetFullPath(libraryRoot);

    public async Task<BackupManifest> ExportAsync(string destinationPath, CancellationToken cancellationToken)
    {
        var fullDestination = Path.GetFullPath(destinationPath);
        var parent = Path.GetDirectoryName(fullDestination) ?? throw new ArgumentException("Destination has no parent directory.", nameof(destinationPath));
        Directory.CreateDirectory(parent);
        var temporary = fullDestination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using var context = contextFactory.CreateDbContext();
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var payloads = await CreatePayloadsAsync(context, cancellationToken).ConfigureAwait(false);
            var entries = new List<BackupManifestEntry>();
            foreach (var payload in payloads)
            {
                entries.Add(new BackupManifestEntry(payload.Key, payload.Value.LongLength, Hash(payload.Value)));
            }

            var managedFiles = await CollectManagedFilesAsync(context, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            entries.AddRange(managedFiles.Select(file => new BackupManifestEntry(file.EntryPath, file.Size, file.Sha256)));
            var manifest = new BackupManifest(CurrentFormatVersion, applicationVersion, DateTimeOffset.UtcNow, entries.OrderBy(entry => entry.Path, StringComparer.Ordinal).ToArray());

            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: false))
            {
                foreach (var payload in payloads)
                {
                    await WriteEntryAsync(archive, payload.Key, payload.Value, cancellationToken).ConfigureAwait(false);
                }

                foreach (var managed in managedFiles)
                {
                    var entry = archive.CreateEntry(managed.EntryPath, CompressionLevel.Optimal);
                    await using var target = entry.Open();
                    await using var source = new FileStream(managed.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                }

                await WriteEntryAsync(archive, "manifest.json", JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions), cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, fullDestination, overwrite: true);
            return manifest;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public async Task<ImportPreview> PreviewImportAsync(string sourcePath, CancellationToken cancellationToken)
    {
        var fullSource = Path.GetFullPath(sourcePath);
        await using var stream = new FileStream(fullSource, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.RandomAccess);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        ValidateEntrySet(archive);
        var manifestBytes = await ReadEntryBytesAsync(RequireEntry(archive, "manifest.json"), cancellationToken).ConfigureAwait(false);
        var manifest = JsonSerializer.Deserialize<BackupManifest>(manifestBytes, JsonOptions)
            ?? throw new InvalidDataException("Backup manifest is invalid.");
        if (manifest.FormatVersion > CurrentFormatVersion || manifest.FormatVersion < 1)
        {
            throw new InvalidDataException("Backup format version is not supported.");
        }

        if (manifest.Entries.Select(entry => entry.Path).Distinct(StringComparer.Ordinal).Count() != manifest.Entries.Count)
        {
            throw new InvalidDataException("Backup manifest contains duplicate paths.");
        }

        var expectedPaths = manifest.Entries.Select(entry => entry.Path).ToHashSet(StringComparer.Ordinal);
        var actualPaths = archive.Entries.Where(entry => entry.FullName != "manifest.json").Select(entry => entry.FullName).ToHashSet(StringComparer.Ordinal);
        if (!expectedPaths.SetEquals(actualPaths))
        {
            throw new InvalidDataException("Backup manifest entry list does not match the archive.");
        }

        foreach (var expected in manifest.Entries)
        {
            var bytes = await ReadEntryBytesAsync(RequireEntry(archive, expected.Path), cancellationToken).ConfigureAwait(false);
            if (bytes.LongLength != expected.SizeBytes || !string.Equals(Hash(bytes), expected.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Backup entry failed size or hash validation: {expected.Path}");
            }
        }

        var taskArray = await Deserialize<TaskBackupDto>(archive, "data/tasks.json", cancellationToken).ConfigureAwait(false);
        var nodes = await Deserialize<NodeBackupDto>(archive, "data/timeline-nodes.json", cancellationToken).ConfigureAwait(false);
        var resourceArray = await Deserialize<ResourceBackupDto>(archive, "data/resources.json", cancellationToken).ConfigureAwait(false);
        var reminders = await Deserialize<ReminderBackupDto>(archive, "data/reminders.json", cancellationToken).ConfigureAwait(false);
        var events = await Deserialize<ChangeEventBackupDto>(archive, "data/change-events.json", cancellationToken).ConfigureAwait(false);
        var planningHistory = await Deserialize<PlanningHistoryBackupDto>(archive, "data/planning-history.json", cancellationToken).ConfigureAwait(false);
        ValidateManagedResourceEntries(resourceArray, manifest);
        var conflicts = await FindConflictsAsync(taskArray, nodes, resourceArray, reminders, events, cancellationToken).ConfigureAwait(false);
        var manifestHash = Hash(manifestBytes);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        _validations[token] = (fullSource, manifestHash);
        return new ImportPreview(fullSource, manifest, taskArray.Length, resourceArray.Length, conflicts, token);
    }

    public async Task<ImportResult> ImportAsync(ValidatedImport import, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(import);
        if (!_validations.TryRemove(import.ValidationToken, out var validation)
            || !string.Equals(validation.SourcePath, Path.GetFullPath(import.Preview.SourcePath), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(import.ValidationToken, import.Preview.ValidationToken, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Import validation token is missing, stale, or does not match the preview.");
        }

        await using var source = new FileStream(validation.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.RandomAccess);
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: false);
        var manifestBytes = await ReadEntryBytesAsync(RequireEntry(archive, "manifest.json"), cancellationToken).ConfigureAwait(false);
        if (!string.Equals(Hash(manifestBytes), validation.ManifestHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Backup changed after preview.");
        }

        var tasks = await Deserialize<TaskBackupDto>(archive, "data/tasks.json", cancellationToken).ConfigureAwait(false);
        var nodes = await Deserialize<NodeBackupDto>(archive, "data/timeline-nodes.json", cancellationToken).ConfigureAwait(false);
        var resources = await Deserialize<ResourceBackupDto>(archive, "data/resources.json", cancellationToken).ConfigureAwait(false);
        var reminders = await Deserialize<ReminderBackupDto>(archive, "data/reminders.json", cancellationToken).ConfigureAwait(false);
        var events = await Deserialize<ChangeEventBackupDto>(archive, "data/change-events.json", cancellationToken).ConfigureAwait(false);
        var planningHistory = await Deserialize<PlanningHistoryBackupDto>(archive, "data/planning-history.json", cancellationToken).ConfigureAwait(false);

        await using var context = contextFactory.CreateDbContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var idMap = new Dictionary<Guid, Guid>();
        var resourceIdMap = new Dictionary<Guid, Guid>();
        var skippedTaskIds = new HashSet<Guid>();
        var imported = 0;
        var skipped = 0;
        var copied = 0;
        var movedFiles = new List<string>();
        try
        {
            foreach (var dto in tasks)
            {
                var existing = await context.Tasks.AsNoTracking().SingleOrDefaultAsync(task => task.Id == dto.Id, cancellationToken).ConfigureAwait(false);
                if (existing is not null && await SameGraphAsync(context, existing, dto, nodes, resources, reminders, events, cancellationToken).ConfigureAwait(false))
                {
                    skippedTaskIds.Add(dto.Id);
                    skipped++;
                    continue;
                }

                var newId = existing is null ? dto.Id : Guid.NewGuid();
                idMap[dto.Id] = newId;
                if (existing is not null)
                {
                    copied++;
                }

                context.Tasks.Add(Map(dto, newId, existing is not null));
                imported++;
            }

            var existingNodeIds = (await context.TimelineNodes.AsNoTracking().Select(node => node.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
            var existingReminderIds = (await context.Reminders.AsNoTracking().Select(item => item.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
            var existingEventIds = (await context.TaskChangeEvents.AsNoTracking().Select(item => item.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
            context.TimelineNodes.AddRange(nodes.Where(node => !skippedTaskIds.Contains(node.TaskId)).Select(node =>
                Map(node, existingNodeIds.Contains(node.Id) ? Guid.NewGuid() : node.Id, MapTaskId(node.TaskId, idMap))));
            foreach (var resource in resources.Where(item => !skippedTaskIds.Contains(item.TaskId)))
            {
                var newResourceId = await context.Resources.AnyAsync(item => item.Id == resource.Id, cancellationToken).ConfigureAwait(false) ? Guid.NewGuid() : resource.Id;
                resourceIdMap[resource.Id] = newResourceId;
                var mappedTaskId = MapTaskId(resource.TaskId, idMap);
                var mappedPath = resource.ManagedRelativePath;
                if (resource.Kind == ResourceKind.ManagedFile && resource.ManagedRelativePath is not null)
                {
                    var fileName = Path.GetFileName(resource.ManagedRelativePath.Replace('/', Path.DirectorySeparatorChar));
                    mappedPath = newResourceId.ToString("N") + "/" + fileName;
                    var entry = RequireEntry(archive, "library/" + resource.ManagedRelativePath.Replace('\\', '/'));
                    var finalPath = ResolveLibraryPath(mappedPath);
                    Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
                    movedFiles.Add(finalPath);
                    await using var entryStream = entry.Open();
                    await using var output = new FileStream(finalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
                    await entryStream.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                }

                context.Resources.Add(Map(resource, newResourceId, mappedTaskId, mappedPath));
            }

            context.Reminders.AddRange(reminders.Where(item => !skippedTaskIds.Contains(item.TaskId)).Select(item =>
                Map(item, existingReminderIds.Contains(item.Id) ? Guid.NewGuid() : item.Id, MapTaskId(item.TaskId, idMap))));
            context.TaskChangeEvents.AddRange(events.Where(item => !skippedTaskIds.Contains(item.TaskId)).Select(item =>
                Map(item, existingEventIds.Contains(item.Id) ? Guid.NewGuid() : item.Id, MapTaskId(item.TaskId, idMap))));
            var existingPlanningNodeIds = (await context.PlanningDraftNodes.AsNoTracking().Select(item => item.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false)).ToHashSet();
            foreach (var history in planningHistory)
            {
                var sessionId = await context.PlanningSessions.AnyAsync(item => item.Id == history.Id, cancellationToken).ConfigureAwait(false)
                    ? Guid.NewGuid()
                    : history.Id;
                context.PlanningSessions.Add(Map(history, sessionId));
                context.PlanningDraftNodes.AddRange(history.Nodes.Select(node => Map(node, sessionId, existingPlanningNodeIds.Contains(node.Id) ? Guid.NewGuid() : node.Id)));
                context.PlanningResourceApprovals.AddRange(history.ApprovedResourceIds.Select(resourceId => new PlanningResourceApprovalEntity
                {
                    SessionId = sessionId,
                    ResourceId = resourceIdMap.GetValueOrDefault(resourceId, resourceId),
                }));
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new ImportResult(imported, skipped, copied);
        }
        catch
        {
            foreach (var file in movedFiles)
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                }
            }

            throw;
        }
    }

    private static async Task<Dictionary<string, byte[]>> CreatePayloadsAsync(
        DeskManagerDbContext context,
        CancellationToken cancellationToken)
    {
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["data/tasks.json"] = JsonSerializer.SerializeToUtf8Bytes(await context.Tasks.AsNoTracking().Select(task => new TaskBackupDto(task.Id, task.Title, task.Description, task.NotesMarkdown, task.DeadlineUtc, task.DeadlineTimeZoneId, task.Urgency, task.Lifecycle, task.ArchiveOutcome, task.ArchivedAtUtc, task.ManualRank, task.CreatedAtUtc, task.UpdatedAtUtc, task.Version)).ToArrayAsync(cancellationToken), JsonOptions),
            ["data/timeline-nodes.json"] = JsonSerializer.SerializeToUtf8Bytes(await context.TimelineNodes.AsNoTracking().Select(node => new NodeBackupDto(node.Id, node.TaskId, node.Title, node.Description, node.PlannedStartUtc, node.PlannedStartTimeZoneId, node.DueAtUtc, node.DueAtTimeZoneId, node.Status, node.Position, node.CreatedAtUtc, node.UpdatedAtUtc)).ToArrayAsync(cancellationToken), JsonOptions),
            ["data/reminders.json"] = JsonSerializer.SerializeToUtf8Bytes(await context.Reminders.AsNoTracking().Select(reminder => new ReminderBackupDto(reminder.Id, reminder.TaskId, reminder.OffsetTicks, reminder.ScheduledAtUtc, reminder.Tag, reminder.Group, reminder.DeliveryState, reminder.LastReconciledAtUtc, reminder.FailureCategory)).ToArrayAsync(cancellationToken), JsonOptions),
            ["data/resources.json"] = JsonSerializer.SerializeToUtf8Bytes(await context.Resources.AsNoTracking().Select(resource => new ResourceBackupDto(resource.Id, resource.TaskId, resource.Kind, resource.DisplayName, resource.Url, resource.OriginalPath, resource.ManagedRelativePath, resource.MimeType, resource.SizeBytes, resource.Sha256, resource.LastKnownModifiedAtUtc, resource.Availability, resource.CreatedAtUtc, resource.UpdatedAtUtc)).ToArrayAsync(cancellationToken), JsonOptions),
            ["data/planning-history.json"] = JsonSerializer.SerializeToUtf8Bytes(await CreatePlanningHistoryAsync(context, cancellationToken).ConfigureAwait(false), JsonOptions),
            ["data/change-events.json"] = JsonSerializer.SerializeToUtf8Bytes(await context.TaskChangeEvents.AsNoTracking().Select(item => new ChangeEventBackupDto(item.Id, item.TaskId, item.EventType, item.OccurredAtUtc, item.Source, item.SafeChangesJson, item.CorrelationId)).ToArrayAsync(cancellationToken), JsonOptions),
        };
        return payloads;
    }

    private async Task<IReadOnlyList<ManagedExport>> CollectManagedFilesAsync(
        DeskManagerDbContext context,
        CancellationToken cancellationToken)
    {
        var resources = await context.Resources.AsNoTracking().Where(resource => resource.Kind == ResourceKind.ManagedFile).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var results = new List<ManagedExport>();
        foreach (var resource in resources)
        {
            if (resource.ManagedRelativePath is null || resource.Sha256 is null)
            {
                throw new InvalidDataException("Managed resource metadata is incomplete.");
            }

            var path = ResolveLibraryPath(resource.ManagedRelativePath);
            var file = new FileInfo(path);
            if (!file.Exists || !string.Equals(await HashFileAsync(path, cancellationToken).ConfigureAwait(false), resource.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Managed resource is missing or failed its hash check.");
            }

            results.Add(new ManagedExport("library/" + resource.ManagedRelativePath.Replace('\\', '/'), path, file.Length, resource.Sha256));
        }

        return results;
    }

    private static void ValidateEntrySet(ZipArchive archive)
    {
        if (archive.Entries.Count > MaximumEntries)
        {
            throw new InvalidDataException("Backup contains too many entries.");
        }

        long total = 0;
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in archive.Entries)
        {
            if (!paths.Add(entry.FullName) || !IsSafeEntryPath(entry.FullName) || entry.Length > MaximumEntryBytes)
            {
                throw new InvalidDataException("Backup contains an unsafe, duplicate, or oversized entry.");
            }

            total = checked(total + entry.Length);
            if (total > MaximumExpandedBytes || (entry.CompressedLength > 0 && entry.Length / Math.Max(1, entry.CompressedLength) > 1000))
            {
                throw new InvalidDataException("Backup expanded size or compression ratio exceeds limits.");
            }
        }
    }

    private static bool IsSafeEntryPath(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && !Path.IsPathRooted(path)
        && !path.Contains('\\')
        && !path.Split('/').Any(segment => segment is "" or "." or "..");

    private static void ValidateManagedResourceEntries(ResourceBackupDto[] resources, BackupManifest manifest)
    {
        var manifestEntries = manifest.Entries.ToDictionary(entry => entry.Path, StringComparer.Ordinal);
        foreach (var resource in resources.Where(item => item.Kind == ResourceKind.ManagedFile))
        {
            if (resource.ManagedRelativePath is null || resource.Sha256 is null || resource.SizeBytes is null)
            {
                throw new InvalidDataException("Managed resource metadata is incomplete.");
            }

            var path = "library/" + resource.ManagedRelativePath.Replace('\\', '/');
            if (!manifestEntries.TryGetValue(path, out var entry)
                || entry.SizeBytes != resource.SizeBytes
                || !string.Equals(entry.Sha256, resource.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Managed resource metadata does not match the validated attachment entry.");
            }
        }
    }

    private static async Task<PlanningHistoryBackupDto[]> CreatePlanningHistoryAsync(
        DeskManagerDbContext context,
        CancellationToken cancellationToken)
    {
        var sessions = await context.PlanningSessions.AsNoTracking().OrderBy(item => item.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var nodes = await context.PlanningDraftNodes.AsNoTracking().OrderBy(item => item.Id).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var approvals = await context.PlanningResourceApprovals.AsNoTracking().OrderBy(item => item.ResourceId).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        return sessions.Select(session => new PlanningHistoryBackupDto(
            session.Id, session.ProviderHost, session.ModelId, session.UserInput, session.Status,
            session.StartedAtUtc, session.FinishedAtUtc, session.RepairAttempts, session.ErrorCategory,
            session.ConfirmedAtUtc, session.ProposalTitle, session.ProposalSummary, session.ProposalUrgency,
            session.ProposalDeadlineUtc, session.ProposalWarningsJson, session.FinalTitle, session.FinalDescription,
            session.FinalNotesMarkdown, session.FinalDeadlineUtc, session.FinalDeadlineTimeZoneId, session.FinalUrgency,
            nodes.Where(node => node.SessionId == session.Id).Select(node => new PlanningDraftNodeBackupDto(
                node.Id, node.TempId, node.ModelTitle, node.ModelDescription, node.ModelPlannedStartUtc, node.ModelDueAtUtc,
                node.FinalTitle, node.FinalDescription, node.FinalPlannedStartUtc, node.FinalPlannedStartTimeZoneId,
                node.FinalDueAtUtc, node.FinalDueAtTimeZoneId, node.Position, node.Decision)).ToArray(),
            approvals.Where(item => item.SessionId == session.Id).Select(item => item.ResourceId).ToArray())).ToArray();
    }

    private async Task<IReadOnlyList<ImportConflict>> FindConflictsAsync(
        TaskBackupDto[] tasks,
        NodeBackupDto[] nodes,
        ResourceBackupDto[] resources,
        ReminderBackupDto[] reminders,
        ChangeEventBackupDto[] events,
        CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var conflicts = new List<ImportConflict>();
        foreach (var incoming in tasks)
        {
            var local = await context.Tasks.AsNoTracking().SingleOrDefaultAsync(task => task.Id == incoming.Id, cancellationToken).ConfigureAwait(false);
            if (local is not null)
            {
                var identical = await SameGraphAsync(context, local, incoming, nodes, resources, reminders, events, cancellationToken).ConfigureAwait(false);
                conflicts.Add(new ImportConflict(incoming.Id, "Task", identical ? "SkipIdentical" : "CreateImportedCopy"));
            }
        }

        return conflicts;
    }

    private static async Task<bool> SameGraphAsync(
        DeskManagerDbContext context,
        TaskEntity entity,
        TaskBackupDto dto,
        NodeBackupDto[] incomingNodes,
        ResourceBackupDto[] incomingResources,
        ReminderBackupDto[] incomingReminders,
        ChangeEventBackupDto[] incomingEvents,
        CancellationToken cancellationToken)
    {
        if (!SameTask(entity, dto))
        {
            return false;
        }

        var nodes = await context.TimelineNodes.AsNoTracking().Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id)
            .Select(item => new NodeBackupDto(item.Id, item.TaskId, item.Title, item.Description, item.PlannedStartUtc,
                item.PlannedStartTimeZoneId, item.DueAtUtc, item.DueAtTimeZoneId, item.Status, item.Position, item.CreatedAtUtc, item.UpdatedAtUtc))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var resources = await context.Resources.AsNoTracking().Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id)
            .Select(item => new ResourceBackupDto(item.Id, item.TaskId, item.Kind, item.DisplayName, item.Url, item.OriginalPath,
                item.ManagedRelativePath, item.MimeType, item.SizeBytes, item.Sha256, item.LastKnownModifiedAtUtc,
                item.Availability, item.CreatedAtUtc, item.UpdatedAtUtc))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var reminders = await context.Reminders.AsNoTracking().Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id)
            .Select(item => new ReminderBackupDto(item.Id, item.TaskId, item.OffsetTicks, item.ScheduledAtUtc, item.Tag,
                item.Group, item.DeliveryState, item.LastReconciledAtUtc, item.FailureCategory))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        var events = await context.TaskChangeEvents.AsNoTracking().Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id)
            .Select(item => new ChangeEventBackupDto(item.Id, item.TaskId, item.EventType, item.OccurredAtUtc,
                item.Source, item.SafeChangesJson, item.CorrelationId))
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);

        return nodes.SequenceEqual(incomingNodes.Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id))
            && resources.SequenceEqual(incomingResources.Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id))
            && reminders.SequenceEqual(incomingReminders.Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id))
            && events.SequenceEqual(incomingEvents.Where(item => item.TaskId == dto.Id).OrderBy(item => item.Id));
    }

    private static bool SameTask(TaskEntity entity, TaskBackupDto dto) =>
        entity.Title == dto.Title && entity.Description == dto.Description && entity.NotesMarkdown == dto.NotesMarkdown
        && entity.DeadlineUtc == dto.DeadlineUtc && entity.Urgency == dto.Urgency && entity.Lifecycle == dto.Lifecycle
        && entity.ArchiveOutcome == dto.ArchiveOutcome && entity.Version == dto.Version;

    private static TaskEntity Map(TaskBackupDto dto, Guid id, bool copy) => new()
    {
        Id = id,
        Title = copy ? dto.Title + "（导入副本）" : dto.Title,
        Description = dto.Description,
        NotesMarkdown = dto.NotesMarkdown,
        DeadlineUtc = dto.DeadlineUtc,
        DeadlineTimeZoneId = dto.DeadlineTimeZoneId,
        Urgency = dto.Urgency,
        Lifecycle = dto.Lifecycle,
        ArchiveOutcome = dto.ArchiveOutcome,
        ArchivedAtUtc = dto.ArchivedAtUtc,
        ManualRank = dto.ManualRank,
        CreatedAtUtc = dto.CreatedAtUtc,
        UpdatedAtUtc = dto.UpdatedAtUtc,
        Version = dto.Version,
    };

    private static TimelineNodeEntity Map(NodeBackupDto dto, Guid id, Guid taskId) => new()
    {
        Id = id,
        TaskId = taskId,
        Title = dto.Title,
        Description = dto.Description,
        PlannedStartUtc = dto.PlannedStartUtc,
        PlannedStartTimeZoneId = dto.PlannedStartTimeZoneId,
        DueAtUtc = dto.DueAtUtc,
        DueAtTimeZoneId = dto.DueAtTimeZoneId,
        Status = dto.Status,
        Position = dto.Position,
        CreatedAtUtc = dto.CreatedAtUtc,
        UpdatedAtUtc = dto.UpdatedAtUtc,
    };

    private static ResourceEntity Map(ResourceBackupDto dto, Guid id, Guid taskId, string? managedPath) => new()
    {
        Id = id,
        TaskId = taskId,
        Kind = dto.Kind,
        DisplayName = dto.DisplayName,
        Url = dto.Url,
        OriginalPath = dto.OriginalPath,
        ManagedRelativePath = managedPath,
        MimeType = dto.MimeType,
        SizeBytes = dto.SizeBytes,
        Sha256 = dto.Sha256,
        LastKnownModifiedAtUtc = dto.LastKnownModifiedAtUtc,
        Availability = dto.Availability,
        CreatedAtUtc = dto.CreatedAtUtc,
        UpdatedAtUtc = dto.UpdatedAtUtc,
    };

    private static ReminderEntity Map(ReminderBackupDto dto, Guid id, Guid taskId) => new()
    {
        Id = id,
        TaskId = taskId,
        OffsetTicks = dto.OffsetTicks,
        ScheduledAtUtc = dto.ScheduledAtUtc,
        Tag = id.ToString("N"),
        Group = taskId.ToString("N"),
        DeliveryState = dto.DeliveryState,
        LastReconciledAtUtc = dto.LastReconciledAtUtc,
        FailureCategory = dto.FailureCategory,
    };

    private static TaskChangeEventEntity Map(ChangeEventBackupDto dto, Guid id, Guid taskId) => new()
    {
        Id = id,
        TaskId = taskId,
        EventType = dto.EventType,
        OccurredAtUtc = dto.OccurredAtUtc,
        Source = dto.Source,
        SafeChangesJson = dto.SafeChangesJson,
        CorrelationId = dto.CorrelationId,
    };

    private static PlanningSessionEntity Map(PlanningHistoryBackupDto dto, Guid id) => new()
    {
        Id = id,
        ProviderHost = dto.ProviderHost,
        ModelId = dto.ModelId,
        UserInput = dto.UserInput,
        Status = dto.Status,
        StartedAtUtc = dto.StartedAtUtc,
        FinishedAtUtc = dto.FinishedAtUtc,
        RepairAttempts = dto.RepairAttempts,
        ErrorCategory = dto.ErrorCategory,
        ConfirmedAtUtc = dto.ConfirmedAtUtc,
        ProposalTitle = dto.ProposalTitle,
        ProposalSummary = dto.ProposalSummary,
        ProposalUrgency = dto.ProposalUrgency,
        ProposalDeadlineUtc = dto.ProposalDeadlineUtc,
        ProposalWarningsJson = dto.ProposalWarningsJson,
        FinalTitle = dto.FinalTitle,
        FinalDescription = dto.FinalDescription,
        FinalNotesMarkdown = dto.FinalNotesMarkdown,
        FinalDeadlineUtc = dto.FinalDeadlineUtc,
        FinalDeadlineTimeZoneId = dto.FinalDeadlineTimeZoneId,
        FinalUrgency = dto.FinalUrgency,
    };

    private static PlanningDraftNodeEntity Map(PlanningDraftNodeBackupDto dto, Guid sessionId, Guid id) => new()
    {
        Id = id,
        SessionId = sessionId,
        TempId = dto.TempId,
        ModelTitle = dto.ModelTitle,
        ModelDescription = dto.ModelDescription,
        ModelPlannedStartUtc = dto.ModelPlannedStartUtc,
        ModelDueAtUtc = dto.ModelDueAtUtc,
        FinalTitle = dto.FinalTitle,
        FinalDescription = dto.FinalDescription,
        FinalPlannedStartUtc = dto.FinalPlannedStartUtc,
        FinalPlannedStartTimeZoneId = dto.FinalPlannedStartTimeZoneId,
        FinalDueAtUtc = dto.FinalDueAtUtc,
        FinalDueAtTimeZoneId = dto.FinalDueAtTimeZoneId,
        Position = dto.Position,
        Decision = dto.Decision,
    };

    private static Guid MapTaskId(Guid original, IReadOnlyDictionary<Guid, Guid> map) => map.TryGetValue(original, out var value) ? value : original;

    private string ResolveLibraryPath(string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidDataException("Managed library path must be relative.");
        }

        var result = Path.GetFullPath(Path.Combine(_libraryRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = _libraryRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!result.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Managed library path leaves the library root.");
        }

        return result;
    }

    private static ZipArchiveEntry RequireEntry(ZipArchive archive, string path) =>
        archive.GetEntry(path) ?? throw new InvalidDataException($"Backup entry is missing: {path}");

    private static async Task<T[]> Deserialize<T>(ZipArchive archive, string path, CancellationToken cancellationToken) =>
        JsonSerializer.Deserialize<T[]>(await ReadEntryBytesAsync(RequireEntry(archive, path), cancellationToken).ConfigureAwait(false), JsonOptions)
        ?? throw new InvalidDataException($"Backup JSON is invalid: {path}");

    private static async Task<byte[]> ReadEntryBytesAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Length > MaximumEntryBytes)
        {
            throw new InvalidDataException("Backup entry exceeds size limit.");
        }

        await using var stream = entry.Open();
        using var memory = new MemoryStream((int)Math.Min(entry.Length, int.MaxValue));
        await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory.ToArray();
    }

    private static async Task WriteEntryAsync(ZipArchive archive, string path, byte[] bytes, CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false)).ToLowerInvariant();
    }

    private sealed record ManagedExport(string EntryPath, string SourcePath, long Size, string Sha256);
}
