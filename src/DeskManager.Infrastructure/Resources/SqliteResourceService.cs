using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;
using DeskManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Resources;

public sealed class SqliteResourceService(
    DeskManagerDbContextFactory contextFactory,
    IManagedFileStore managedFileStore,
    IClock clock) : IResourceService
{
    public async Task<TaskResource> AddUrlAsync(
        Guid taskId,
        Uri url,
        string displayName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri
            || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(url.UserInfo))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Resource URL must be HTTP/HTTPS without embedded credentials.");
        }

        var now = clock.UtcNow.ToUniversalTime();
        var resource = new TaskResource(
            Guid.NewGuid(), taskId, ResourceKind.Url, DomainText.NormalizeRequired(displayName, 200, nameof(displayName)),
            url, null, null, null, null, null, null, ResourceAvailability.Unverified, now, now);
        await PersistAsync(resource, cancellationToken).ConfigureAwait(false);
        return resource;
    }

    public async Task<TaskResource> AddFileAsync(
        Guid taskId,
        string selectedFilePath,
        string displayName,
        bool copyToLibrary,
        CancellationToken cancellationToken)
    {
        if (copyToLibrary)
        {
            var managed = await managedFileStore.CopyAsync(taskId, selectedFilePath, displayName, cancellationToken).ConfigureAwait(false);
            await PersistAsync(managed, cancellationToken).ConfigureAwait(false);
            return managed;
        }

        var file = ValidateSelectedFile(selectedFilePath);
        var now = clock.UtcNow.ToUniversalTime();
        var linked = new TaskResource(
            Guid.NewGuid(), taskId, ResourceKind.LinkedFile, DomainText.NormalizeRequired(displayName, 200, nameof(displayName)),
            null, file.FullName, null, file.Extension, file.Length, null, file.LastWriteTimeUtc,
            ResourceAvailability.Available, now, now);
        await PersistAsync(linked, cancellationToken).ConfigureAwait(false);
        return linked;
    }

    public async Task<IReadOnlyList<TaskResource>> ListAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var resources = await context.Resources.AsNoTracking()
            .Where(resource => resource.TaskId == taskId)
            .OrderBy(resource => resource.CreatedAtUtc)
            .ThenBy(resource => resource.Id)
            .ToArrayAsync(cancellationToken)
            .ConfigureAwait(false);
        return resources.Select(Map).ToArray();
    }

    public async Task<TaskResource> RelocateLinkedFileAsync(
        Guid resourceId,
        string selectedFilePath,
        CancellationToken cancellationToken)
    {
        var file = ValidateSelectedFile(selectedFilePath);
        await using var context = contextFactory.CreateDbContext();
        var entity = await context.Resources.SingleOrDefaultAsync(resource => resource.Id == resourceId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Resource {resourceId:D} was not found.");
        if (entity.Kind != ResourceKind.LinkedFile)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Only linked files can be relocated.");
        }

        entity.OriginalPath = file.FullName;
        entity.MimeType = file.Extension;
        entity.SizeBytes = file.Length;
        entity.LastKnownModifiedAtUtc = file.LastWriteTimeUtc;
        entity.Availability = ResourceAvailability.Available;
        entity.UpdatedAtUtc = clock.UtcNow.ToUniversalTime();
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Map(entity);
    }

    public async Task<TaskResource> RenameAsync(Guid resourceId, string displayName, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var entity = await context.Resources.SingleOrDefaultAsync(resource => resource.Id == resourceId, cancellationToken).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"Resource {resourceId:D} was not found.");
        entity.DisplayName = DomainText.NormalizeRequired(displayName, 200, nameof(displayName));
        entity.UpdatedAtUtc = clock.UtcNow.ToUniversalTime();
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Map(entity);
    }

    private async Task PersistAsync(TaskResource resource, CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        if (!await context.Tasks.AnyAsync(task => task.Id == resource.TaskId, cancellationToken).ConfigureAwait(false))
        {
            throw new KeyNotFoundException($"Task {resource.TaskId:D} was not found.");
        }

        context.Resources.Add(new ResourceEntity
        {
            Id = resource.Id,
            TaskId = resource.TaskId,
            Kind = resource.Kind,
            DisplayName = resource.DisplayName,
            Url = resource.Url?.AbsoluteUri,
            OriginalPath = resource.OriginalPath,
            ManagedRelativePath = resource.ManagedRelativePath,
            MimeType = resource.MimeType,
            SizeBytes = resource.SizeBytes,
            Sha256 = resource.Sha256,
            LastKnownModifiedAtUtc = resource.LastKnownModifiedAtUtc,
            Availability = resource.Availability,
            CreatedAtUtc = resource.CreatedAtUtc,
            UpdatedAtUtc = resource.UpdatedAtUtc,
        });
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static TaskResource Map(ResourceEntity resource) => new(
        resource.Id,
        resource.TaskId,
        resource.Kind,
        resource.DisplayName,
        resource.Url is null ? null : new Uri(resource.Url),
        resource.OriginalPath,
        resource.ManagedRelativePath,
        resource.MimeType,
        resource.SizeBytes,
        resource.Sha256,
        resource.LastKnownModifiedAtUtc,
        resource.Availability,
        resource.CreatedAtUtc,
        resource.UpdatedAtUtc);

    private static FileInfo ValidateSelectedFile(string selectedFilePath)
    {
        var file = new FileInfo(Path.GetFullPath(selectedFilePath));
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.Directory) || file.LinkTarget is not null)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Selected path must be an existing regular file without a symbolic link.");
        }

        return file;
    }
}
