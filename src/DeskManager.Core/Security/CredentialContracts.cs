namespace DeskManager.Core.Security;

public interface ICredentialStore
{
    Task<CredentialSaveResult> SaveAsync(string resourceIdentifier, string secret, CancellationToken cancellationToken);
    Task<string?> ReadAsync(string resourceIdentifier, CancellationToken cancellationToken);
    Task DeleteAsync(string resourceIdentifier, CancellationToken cancellationToken);
}

public sealed record CredentialSaveResult(bool IsPersistent, string? Warning);
