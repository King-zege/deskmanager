using DeskManager.Core.Security;
using DeskManager.Infrastructure.Planning;
using DeskManager.Infrastructure.Tests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Tests.Planning;

public sealed class PlanningSettingsTests
{
    [Fact]
    public async Task Settings_PersistsOnlyCredentialIdentifierAndUsesSessionFallbackWarning()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var credentials = new FakeCredentialStore();
        var service = new SqlitePlanningSettingsService(database.ContextFactory, credentials);

        var saved = await service.SaveAsync(new Uri("https://provider.example/v1/"), "model-x", "synthetic-secret",
            TimeSpan.FromSeconds(45), false, CancellationToken.None);

        Assert.True(saved.HasCredential);
        Assert.False(saved.CredentialPersisted);
        Assert.NotNull(saved.Warning);
        await using var context = database.ContextFactory.CreateDbContext();
        var row = await context.AppSettings.SingleAsync();
        Assert.Equal("DeskManager/PlanningProvider", row.CredentialResourceIdentifier);
        Assert.DoesNotContain("synthetic-secret", string.Join('|', row.ProviderBaseUrl, row.ModelId, row.CredentialResourceIdentifier), StringComparison.Ordinal);
        Assert.Equal(45, row.ProviderTimeoutSeconds);
    }

    private sealed class FakeCredentialStore : ICredentialStore
    {
        private string? _secret;
        public Task<CredentialSaveResult> SaveAsync(string resourceIdentifier, string secret, CancellationToken cancellationToken)
        {
            _secret = secret;
            return Task.FromResult(new CredentialSaveResult(false, "session only"));
        }

        public Task<string?> ReadAsync(string resourceIdentifier, CancellationToken cancellationToken) => Task.FromResult(_secret);
        public Task DeleteAsync(string resourceIdentifier, CancellationToken cancellationToken) { _secret = null; return Task.CompletedTask; }
    }
}
