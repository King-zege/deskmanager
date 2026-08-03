using System.Security.Cryptography;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;

namespace DeskManager.Infrastructure.Resources;

public sealed class ManagedFileStore(string libraryRoot) : IManagedFileStore
{
    private readonly string _libraryRoot = Path.GetFullPath(libraryRoot);

    public async Task<TaskResource> CopyAsync(
        Guid taskId,
        string selectedFilePath,
        string displayName,
        CancellationToken cancellationToken)
    {
        var source = new FileInfo(Path.GetFullPath(selectedFilePath));
        if (!source.Exists || source.Attributes.HasFlag(FileAttributes.Directory) || source.LinkTarget is not null)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Selected managed-file source must be an existing regular file.");
        }

        var resourceId = Guid.NewGuid();
        var safeName = SanitizeFileName(DomainText.NormalizeRequired(displayName, 200, nameof(displayName)));
        var relativePath = Path.Combine(resourceId.ToString("N"), safeName);
        var finalPath = ResolveInsideRoot(relativePath);
        var temporaryDirectory = Path.Combine(_libraryRoot, ".staging", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporaryDirectory);
        var temporaryPath = Path.Combine(temporaryDirectory, safeName);
        try
        {
            await using (var input = new FileStream(source.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            await using (var output = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
            }

            var hash = await ComputeSha256Async(temporaryPath, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
            File.Move(temporaryPath, finalPath);
            return new TaskResource(
                resourceId, taskId, ResourceKind.ManagedFile, displayName.Trim(), null, source.FullName,
                relativePath.Replace(Path.DirectorySeparatorChar, '/'), source.Extension, source.Length, hash,
                source.LastWriteTimeUtc, ResourceAvailability.Available, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    public async Task<bool> VerifyAsync(TaskResource resource, CancellationToken cancellationToken)
    {
        if (resource.Kind != ResourceKind.ManagedFile || resource.ManagedRelativePath is null || resource.Sha256 is null)
        {
            return false;
        }

        var path = ResolveInsideRoot(resource.ManagedRelativePath);
        return File.Exists(path)
            && string.Equals(await ComputeSha256Async(path, cancellationToken).ConfigureAwait(false), resource.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private string ResolveInsideRoot(string relativePath)
    {
        if (Path.IsPathRooted(relativePath))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Managed path must be relative.");
        }

        var resolved = Path.GetFullPath(Path.Combine(_libraryRoot, relativePath));
        var rootPrefix = _libraryRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Managed path leaves the library root.");
        }

        return resolved;
    }

    private static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        var sanitized = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim('.', ' ');
        return string.IsNullOrWhiteSpace(sanitized) ? "attachment" : sanitized;
    }
}
