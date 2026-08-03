using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Resources;
using DeskManager.Core.Security;

namespace DeskManager.Core.Planning;

public sealed record PlanningProvider(Uri BaseUrl, string ModelId, string CredentialResourceIdentifier, TimeSpan Timeout, bool DevelopmentMode = false);

public sealed record PlanningRequest(
    Guid SessionId,
    string UserDescription,
    string? ExistingTitle,
    string? ExistingDescription,
    DateTimeOffset? ExistingDeadline,
    string? ExistingDeadlineTimeZoneId,
    Urgency? ExistingUrgency,
    PlanningProvider Provider,
    IReadOnlyList<ApprovedResource> ApprovedResources);

public sealed record PlanProposalNode(string TempId, string Title, string? Description, DateTimeOffset? PlannedStart, DateTimeOffset? DueAt);

public sealed record PlanProposal(
    string Title,
    string? Summary,
    Urgency SuggestedUrgency,
    DateTimeOffset? SuggestedDeadline,
    IReadOnlyList<PlanProposalNode> Nodes,
    IReadOnlyList<string> Warnings);

public sealed record PlanningAgentResult(
    PlanProposal? Proposal,
    int RepairAttempts,
    string? ErrorCategory,
    IReadOnlyList<string> ResourceWarnings)
{
    public bool IsSuccess => Proposal is not null && ErrorCategory is null;
}

public sealed record ReviewedDraftNode(
    string TempId,
    string Title,
    string? Description,
    DateTimeOffset? PlannedStart,
    string? PlannedStartTimeZoneId,
    DateTimeOffset? DueAt,
    string? DueAtTimeZoneId,
    int Position,
    DraftDecision Decision);

public sealed record ReviewedTaskPlan(
    string Title,
    string? Description,
    string? NotesMarkdown,
    DateTimeOffset? Deadline,
    string? DeadlineTimeZoneId,
    Urgency Urgency,
    IReadOnlyList<ReviewedDraftNode> Nodes);

public sealed record PlanningDraft(
    Guid SessionId,
    PlanningStatus Status,
    PlanProposal? Proposal,
    int RepairAttempts,
    string? ErrorCategory,
    IReadOnlyList<string> ResourceWarnings);

public interface IPlanningAgent
{
    Task<PlanningAgentResult> ProposeAsync(PlanningRequest request, CancellationToken cancellationToken);
}

public interface IPlanningWorkflow
{
    Task<PlanningDraft> GenerateAsync(PlanningRequest request, CancellationToken cancellationToken);
    Task SaveReviewAsync(Guid sessionId, ReviewedTaskPlan review, CancellationToken cancellationToken);
    Task<TaskDetails> ConfirmAsync(Guid sessionId, ReviewedTaskPlan review, IReadOnlyList<TimeSpan> reminderOffsets, CancellationToken cancellationToken);
}

public sealed record PlanningSettings(
    Uri? BaseUrl,
    string? ModelId,
    string CredentialResourceIdentifier,
    TimeSpan Timeout,
    bool DevelopmentMode,
    bool HasCredential,
    bool CredentialPersisted,
    string? Warning);

public interface IPlanningSettingsService
{
    Task<PlanningSettings> LoadAsync(CancellationToken cancellationToken);
    Task<PlanningSettings> SaveAsync(Uri baseUrl, string modelId, string? newSecret, TimeSpan timeout, bool developmentMode, CancellationToken cancellationToken);
}

public static class PlanningRules
{
    public static void ValidateProvider(PlanningProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (!provider.BaseUrl.IsAbsoluteUri
            || !string.IsNullOrEmpty(provider.BaseUrl.UserInfo)
            || string.IsNullOrWhiteSpace(provider.ModelId)
            || string.IsNullOrWhiteSpace(provider.CredentialResourceIdentifier)
            || provider.Timeout <= TimeSpan.Zero
            || provider.Timeout > TimeSpan.FromMinutes(10))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Planning provider configuration is invalid.");
        }

        var loopbackDevelopment = provider.DevelopmentMode && provider.BaseUrl.Scheme == Uri.UriSchemeHttp && provider.BaseUrl.IsLoopback;
        if (provider.BaseUrl.Scheme != Uri.UriSchemeHttps && !loopbackDevelopment)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Planning provider must use HTTPS, except an explicit loopback development server.");
        }
    }

    public static void ValidateRequest(PlanningRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateProvider(request.Provider);
        if (request.SessionId == Guid.Empty || string.IsNullOrWhiteSpace(request.UserDescription))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Planning session and user description are required.");
        }

        if (request.ApprovedResources.Any(resource => resource.PlanningSessionId != request.SessionId || !resource.IsApproved))
        {
            throw new DomainRuleException("ResourceNotApproved", "Every planning resource must be approved for the current session.");
        }
    }

    public static void ValidateReview(ReviewedTaskPlan review)
    {
        ArgumentNullException.ThrowIfNull(review);
        _ = new DeskTask(Guid.NewGuid(), review.Title, review.Description, review.NotesMarkdown,
            review.Deadline, review.DeadlineTimeZoneId, review.Urgency, DateTimeOffset.UtcNow);
        var kept = review.Nodes.Where(node => node.Decision != DraftDecision.Removed).OrderBy(node => node.Position).ToArray();
        if (kept.Select(node => node.TempId).Distinct(StringComparer.Ordinal).Count() != kept.Length
            || kept.Select(node => node.Position).Distinct().Count() != kept.Length
            || kept.Any(node => string.IsNullOrWhiteSpace(node.TempId)))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Reviewed draft node IDs and positions must be unique.");
        }

        foreach (var node in kept)
        {
            _ = new TimelineNode(Guid.NewGuid(), Guid.NewGuid(), node.Title, node.Description,
                node.PlannedStart, node.PlannedStartTimeZoneId, node.DueAt, node.DueAtTimeZoneId,
                NodeStatus.Pending, node.Position, DateTimeOffset.UtcNow);
        }
    }
}
