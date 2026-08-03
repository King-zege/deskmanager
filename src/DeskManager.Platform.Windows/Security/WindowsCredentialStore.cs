using System.Collections.Concurrent;
using DeskManager.Core.Security;
using Windows.Security.Credentials;

namespace DeskManager.Platform.Windows.Security;

public sealed class WindowsCredentialStore : ICredentialStore
{
    private const string UserName = "DeskManager";
    private readonly ConcurrentDictionary<string, string> _sessionSecrets = new(StringComparer.Ordinal);

    public Task<CredentialSaveResult> SaveAsync(
        string resourceIdentifier,
        string secret,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceIdentifier);
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        try
        {
            var vault = new PasswordVault();
            DeleteExisting(vault, resourceIdentifier);
            vault.Add(new PasswordCredential(resourceIdentifier, UserName, secret));
            _sessionSecrets.TryRemove(resourceIdentifier, out _);
            return Task.FromResult(new CredentialSaveResult(true, null));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _sessionSecrets[resourceIdentifier] = secret;
            return Task.FromResult(new CredentialSaveResult(false, "Credential Locker unavailable; secret is kept for this process only."));
        }
    }

    public Task<string?> ReadAsync(string resourceIdentifier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceIdentifier);
        try
        {
            var credential = new PasswordVault().Retrieve(resourceIdentifier, UserName);
            credential.RetrievePassword();
            return Task.FromResult<string?>(credential.Password);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return Task.FromResult(_sessionSecrets.GetValueOrDefault(resourceIdentifier));
        }
    }

    public Task DeleteAsync(string resourceIdentifier, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceIdentifier);
        _sessionSecrets.TryRemove(resourceIdentifier, out _);
        try
        {
            DeleteExisting(new PasswordVault(), resourceIdentifier);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Nothing else can be removed when the OS locker is unavailable.
        }

        return Task.CompletedTask;
    }

    private static void DeleteExisting(PasswordVault vault, string resourceIdentifier)
    {
        IReadOnlyList<PasswordCredential> credentials;
        try
        {
            credentials = vault.FindAllByResource(resourceIdentifier);
        }
        catch (System.Runtime.InteropServices.COMException exception) when ((uint)exception.HResult == 0x80070490)
        {
            return;
        }

        foreach (var credential in credentials.Where(item => item.UserName == UserName))
        {
            vault.Remove(credential);
        }
    }
}
