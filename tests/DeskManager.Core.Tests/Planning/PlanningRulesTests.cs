using DeskManager.Core.Domain;
using DeskManager.Core.Planning;
using DeskManager.Core.Resources;

namespace DeskManager.Core.Tests.Planning;

public sealed class PlanningRulesTests
{
    [Fact]
    public void Provider_RequiresHttpsExceptExplicitLoopbackDevelopmentMode()
    {
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("http://provider.example/v1/"), "model", "credential", TimeSpan.FromSeconds(10))));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("https://user:password@provider.example/v1/"), "model", "credential", TimeSpan.FromSeconds(10))));
        PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("http://127.0.0.1:1234/v1/"), "model", "credential", TimeSpan.FromSeconds(10), true));
    }

    [Fact]
    public void Review_RejectsDuplicateTempIdsPositionsAndInvalidNodeTimes()
    {
        var duplicate = new ReviewedTaskPlan("Task", null, null, null, null, Urgency.Normal,
        [
            new ReviewedDraftNode("same", "One", null, null, null, null, null, 0, DraftDecision.Accepted),
            new ReviewedDraftNode("same", "Two", null, null, null, null, null, 0, DraftDecision.Accepted),
        ]);
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateReview(duplicate));

        var invalidTime = new ReviewedTaskPlan("Task", null, null, null, null, Urgency.Normal,
            [new ReviewedDraftNode("n", "Node", null, DateTimeOffset.UtcNow.AddHours(2), "UTC", DateTimeOffset.UtcNow, "UTC", 0, DraftDecision.Accepted)]);
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateReview(invalidTime));
    }

    [Fact]
    public void Request_RequiresSessionDescriptionAndSameSessionApproval()
    {
        var sessionId = Guid.NewGuid();
        var provider = new PlanningProvider(new Uri("https://provider.example/v1/"), "model", "credential", TimeSpan.FromSeconds(10));
        PlanningRules.ValidateRequest(new PlanningRequest(sessionId, "Plan", null, null, null, null, null, provider, []));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateRequest(
            new PlanningRequest(Guid.Empty, "Plan", null, null, null, null, null, provider, [])));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateRequest(
            new PlanningRequest(sessionId, " ", null, null, null, null, null, provider, [])));

        var now = DateTimeOffset.UtcNow;
        var resource = new TaskResource(Guid.NewGuid(), Guid.NewGuid(), ResourceKind.Url, "URL", new Uri("https://example.test"),
            null, null, null, null, null, null, ResourceAvailability.Unverified, now, now);
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateRequest(
            new PlanningRequest(sessionId, "Plan", null, null, null, null, null, provider,
                [new ApprovedResource(Guid.NewGuid(), resource, true, 100)])));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateRequest(
            new PlanningRequest(sessionId, "Plan", null, null, null, null, null, provider,
                [new ApprovedResource(sessionId, resource, false, 100)])));
    }

    [Fact]
    public void ProviderAndValidReview_ExerciseAllValidationPaths()
    {
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("https://provider.example"), " ", "credential", TimeSpan.FromSeconds(10))));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("https://provider.example"), "model", " ", TimeSpan.FromSeconds(10))));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("https://provider.example"), "model", "credential", TimeSpan.Zero)));
        Assert.Throws<DomainRuleException>(() => PlanningRules.ValidateProvider(
            new PlanningProvider(new Uri("https://provider.example"), "model", "credential", TimeSpan.FromMinutes(11))));

        var start = DateTimeOffset.UtcNow;
        var valid = new ReviewedTaskPlan("Task", "Description", null, null, null, Urgency.Normal,
            [new ReviewedDraftNode("n", "Node", null, start, "UTC", start.AddHours(1), "UTC", 0, DraftDecision.Modified)]);
        PlanningRules.ValidateReview(valid);
    }
}
