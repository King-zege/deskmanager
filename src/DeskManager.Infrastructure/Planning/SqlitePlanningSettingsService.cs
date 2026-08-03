using DeskManager.Core.Domain;
using DeskManager.Core.Planning;
using DeskManager.Core.Security;
using DeskManager.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Planning;

public sealed class SqlitePlanningSettingsService(
    DeskManagerDbContextFactory contextFactory,
    ICredentialStore credentialStore) : IPlanningSettingsService
{
    private const string CredentialIdentifier = "DeskManager/PlanningProvider";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);
    private bool? _lastCredentialPersisted;
    private string? _lastCredentialWarning;

    public async Task<PlanningSettings> LoadAsync(CancellationToken cancellationToken)
    {
        await using var context = contextFactory.CreateDbContext();
        var settings = await context.AppSettings.AsNoTracking().SingleOrDefaultAsync(item => item.Id == 1, cancellationToken).ConfigureAwait(false);
        var identifier = settings?.CredentialResourceIdentifier ?? CredentialIdentifier;
        var hasCredential = !string.IsNullOrWhiteSpace(await credentialStore.ReadAsync(identifier, cancellationToken).ConfigureAwait(false));
        return new PlanningSettings(
            settings?.ProviderBaseUrl is null ? null : new Uri(settings.ProviderBaseUrl),
            settings?.ModelId,
            identifier,
            TimeSpan.FromSeconds(settings?.ProviderTimeoutSeconds is > 0 ? settings.ProviderTimeoutSeconds : (int)DefaultTimeout.TotalSeconds),
            settings?.ProviderDevelopmentMode ?? false,
            hasCredential,
            _lastCredentialPersisted ?? hasCredential,
            _lastCredentialWarning);
    }

    public async Task<PlanningSettings> SaveAsync(
        Uri baseUrl,
        string modelId,
        string? newSecret,
        TimeSpan timeout,
        bool developmentMode,
        CancellationToken cancellationToken)
    {
        var provider = new PlanningProvider(baseUrl, modelId, CredentialIdentifier, timeout, developmentMode);
        PlanningRules.ValidateProvider(provider);
        CredentialSaveResult? credentialResult = null;
        if (!string.IsNullOrWhiteSpace(newSecret))
        {
            credentialResult = await credentialStore.SaveAsync(CredentialIdentifier, newSecret, cancellationToken).ConfigureAwait(false);
            _lastCredentialPersisted = credentialResult.IsPersistent;
            _lastCredentialWarning = credentialResult.Warning;
        }

        await using var context = contextFactory.CreateDbContext();
        var settings = await context.AppSettings.SingleOrDefaultAsync(item => item.Id == 1, cancellationToken).ConfigureAwait(false);
        if (settings is null)
        {
            settings = new AppSettingsEntity { Id = 1, DefaultReminderOffsetsJson = "[]" };
            context.AppSettings.Add(settings);
        }

        settings.ProviderBaseUrl = baseUrl.AbsoluteUri;
        settings.ModelId = modelId.Trim();
        settings.CredentialResourceIdentifier = CredentialIdentifier;
        settings.ProviderTimeoutSeconds = checked((int)Math.Ceiling(timeout.TotalSeconds));
        settings.ProviderDevelopmentMode = developmentMode;
        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        var hasCredential = !string.IsNullOrWhiteSpace(await credentialStore.ReadAsync(CredentialIdentifier, cancellationToken).ConfigureAwait(false));
        return new PlanningSettings(baseUrl, modelId.Trim(), CredentialIdentifier, timeout, developmentMode,
            hasCredential, credentialResult?.IsPersistent ?? hasCredential, credentialResult?.Warning);
    }
}
