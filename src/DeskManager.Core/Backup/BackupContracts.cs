namespace DeskManager.Core.Backup;

public sealed record BackupManifestEntry(string Path, long SizeBytes, string Sha256);

public sealed record BackupManifest(
    int FormatVersion,
    string ApplicationVersion,
    DateTimeOffset ExportedAtUtc,
    IReadOnlyList<BackupManifestEntry> Entries);

public sealed record ImportConflict(Guid OriginalId, string EntityType, string Resolution);

public sealed record ImportPreview(
    string SourcePath,
    BackupManifest Manifest,
    int TaskCount,
    int ResourceCount,
    IReadOnlyList<ImportConflict> Conflicts,
    string ValidationToken);

public sealed record ValidatedImport(ImportPreview Preview, string ValidationToken);

public sealed record ImportResult(int ImportedTasks, int SkippedRecords, int CopiedConflicts);

public interface IBackupService
{
    Task<BackupManifest> ExportAsync(string destinationPath, CancellationToken cancellationToken);
    Task<ImportPreview> PreviewImportAsync(string sourcePath, CancellationToken cancellationToken);
    Task<ImportResult> ImportAsync(ValidatedImport import, CancellationToken cancellationToken);
}
