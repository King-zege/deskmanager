using DeskManager.Core.Domain;

namespace DeskManager.Core.Resources;

public sealed record TaskResource(
    Guid Id,
    Guid TaskId,
    ResourceKind Kind,
    string DisplayName,
    Uri? Url,
    string? OriginalPath,
    string? ManagedRelativePath,
    string? MimeType,
    long? SizeBytes,
    string? Sha256,
    DateTimeOffset? LastKnownModifiedAtUtc,
    ResourceAvailability Availability,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record ApprovedResource(
    Guid PlanningSessionId,
    TaskResource Resource,
    bool IsApproved,
    int MaximumCharacters);

public sealed record ResourceReadResult(
    Guid ResourceId,
    string? Content,
    bool IsTruncated,
    string? Warning,
    IReadOnlyDictionary<string, string> Metadata);

public interface IResourceContentReader
{
    Task<ResourceReadResult> ReadApprovedAsync(ApprovedResource resource, CancellationToken cancellationToken);
}

public interface IManagedFileStore
{
    Task<TaskResource> CopyAsync(Guid taskId, string selectedFilePath, string displayName, CancellationToken cancellationToken);
    Task<bool> VerifyAsync(TaskResource resource, CancellationToken cancellationToken);
}

public interface IResourceService
{
    Task<TaskResource> AddUrlAsync(Guid taskId, Uri url, string displayName, CancellationToken cancellationToken);
    Task<TaskResource> AddFileAsync(Guid taskId, string selectedFilePath, string displayName, bool copyToLibrary, CancellationToken cancellationToken);
    Task<IReadOnlyList<TaskResource>> ListAsync(Guid taskId, CancellationToken cancellationToken);
    Task<TaskResource> RenameAsync(Guid resourceId, string displayName, CancellationToken cancellationToken);
    Task<TaskResource> RelocateLinkedFileAsync(Guid resourceId, string selectedFilePath, CancellationToken cancellationToken);
}

public sealed class ResourceAuthorizationSession
{
    private readonly HashSet<Guid> _approvedResourceIds;

    public ResourceAuthorizationSession(Guid sessionId, IEnumerable<Guid> approvedResourceIds)
    {
        if (sessionId == Guid.Empty)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Planning session ID must not be empty.");
        }

        SessionId = sessionId;
        _approvedResourceIds = approvedResourceIds.ToHashSet();
    }

    public Guid SessionId { get; }

    public bool IsApproved(Guid sessionId, Guid resourceId) => sessionId == SessionId && _approvedResourceIds.Contains(resourceId);
}
