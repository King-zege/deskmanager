using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Planning;
using DeskManager.Infrastructure.Planning;
using DeskManager.Infrastructure.Backup;
using DeskManager.Core.Backup;
using DeskManager.Infrastructure.Tests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Tests.Planning;

public sealed class PlanningWorkflowTests
{
    [Fact]
    public async Task ProposalAndReview_DoNotCreateFormalTask_UntilUserConfirmsSingleTransaction()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var proposal = new PlanProposal("Model title", "Summary", Urgency.Normal, TestData.Now.AddDays(2),
            [new PlanProposalNode("n1", "Model node", "Description", null, null), new PlanProposalNode("n2", "Remove me", "Description", null, null)], []);
        var workflow = new SqlitePlanningWorkflow(database.ContextFactory,
            new FakeAgent(new PlanningAgentResult(proposal, 0, null, [])), new FixedClock(TestData.Now));
        var sessionId = Guid.NewGuid();

        var draft = await workflow.GenerateAsync(Request(sessionId), CancellationToken.None);
        var review = new ReviewedTaskPlan("User title", "Edited", null, TestData.Now.AddDays(2), "UTC", Urgency.High,
        [
            new ReviewedDraftNode("n1", "Edited node", "Changed", null, null, null, null, 0, DraftDecision.Modified),
            new ReviewedDraftNode("n2", "Remove me", "Description", null, null, null, null, 1, DraftDecision.Removed),
        ]);
        await workflow.SaveReviewAsync(sessionId, review, CancellationToken.None);
        await using (var before = database.ContextFactory.CreateDbContext())
        {
            Assert.Equal(0, await before.Tasks.CountAsync());
            Assert.Equal(PlanningStatus.DraftReady, draft.Status);
        }

        var task = await workflow.ConfirmAsync(sessionId, review, [TimeSpan.FromHours(1)], CancellationToken.None);

        Assert.Equal("User title", task.Title);
        Assert.Equal("Edited node", Assert.Single(task.TimelineNodes).Title);
        await using var after = database.ContextFactory.CreateDbContext();
        Assert.Equal(1, await after.Tasks.CountAsync());
        Assert.Equal(1, await after.Reminders.CountAsync());
        Assert.Equal(1, await after.TaskChangeEvents.CountAsync(item => item.Source == ChangeSource.AIProposal));
        var session = await after.PlanningSessions.SingleAsync(item => item.Id == sessionId);
        Assert.Equal(PlanningStatus.Confirmed, session.Status);
        Assert.Equal("User title", session.FinalTitle);
        var decisions = await after.PlanningDraftNodes.OrderBy(item => item.TempId).Select(item => item.Decision).ToArrayAsync();
        Assert.Equal([DraftDecision.Modified, DraftDecision.Removed], decisions);
    }

    [Fact]
    public async Task SecondValidationFailure_AllowsManualReviewButStillRequiresConfirmation()
    {
        await using var database = new SqliteTestDatabase();
        await database.InitializeAsync();
        var workflow = new SqlitePlanningWorkflow(database.ContextFactory,
            new FakeAgent(new PlanningAgentResult(null, 1, "InvalidModelOutput", [])), new FixedClock(TestData.Now));
        var sessionId = Guid.NewGuid();
        var draft = await workflow.GenerateAsync(Request(sessionId), CancellationToken.None);

        Assert.Equal(PlanningStatus.InvalidModelOutput, draft.Status);
        await using (var context = database.ContextFactory.CreateDbContext())
        {
            Assert.Equal(0, await context.Tasks.CountAsync());
        }

        var manual = new ReviewedTaskPlan("Manual fallback", null, null, null, null, Urgency.Normal, []);
        await workflow.SaveReviewAsync(sessionId, manual, CancellationToken.None);
        var task = await workflow.ConfirmAsync(sessionId, manual, [], CancellationToken.None);
        Assert.Equal("Manual fallback", task.Title);
    }

    [Fact]
    public async Task PlanningHistory_BackupRoundTripPreservesProposalAndUserDecisionAudit()
    {
        await using var source = new SqliteTestDatabase();
        await source.InitializeAsync();
        var proposal = new PlanProposal("Model", "Summary", Urgency.Normal, null,
            [new PlanProposalNode("n1", "Suggested", null, null, null)], []);
        var workflow = new SqlitePlanningWorkflow(source.ContextFactory,
            new FakeAgent(new PlanningAgentResult(proposal, 0, null, [])), new FixedClock(TestData.Now));
        var sessionId = Guid.NewGuid();
        await workflow.GenerateAsync(Request(sessionId), CancellationToken.None);
        var review = new ReviewedTaskPlan("Final", null, null, null, null, Urgency.High,
            [new ReviewedDraftNode("n1", "Edited", null, null, null, null, null, 0, DraftDecision.Modified)]);
        await workflow.ConfirmAsync(sessionId, review, [], CancellationToken.None);
        var path = Path.Combine(source.RootPath, "planning.zip");
        await new ZipBackupService(source.ContextFactory, source.LibraryPath, "1").ExportAsync(path, CancellationToken.None);

        await using var target = new SqliteTestDatabase();
        await target.InitializeAsync();
        var backup = new ZipBackupService(target.ContextFactory, target.LibraryPath, "1");
        var preview = await backup.PreviewImportAsync(path, CancellationToken.None);
        await backup.ImportAsync(new ValidatedImport(preview, preview.ValidationToken), CancellationToken.None);

        await using var context = target.ContextFactory.CreateDbContext();
        var restored = await context.PlanningSessions.SingleAsync(item => item.Id == sessionId);
        Assert.Equal("Model", restored.ProposalTitle);
        Assert.Equal("Final", restored.FinalTitle);
        Assert.Equal(DraftDecision.Modified, (await context.PlanningDraftNodes.SingleAsync()).Decision);
    }

    private static PlanningRequest Request(Guid sessionId) => new(sessionId, "Plan a task", null, null, null, null, null,
        new PlanningProvider(new Uri("https://provider.example/v1/"), "model", "credential", TimeSpan.FromSeconds(10)), []);

    private sealed class FakeAgent(PlanningAgentResult result) : IPlanningAgent
    {
        public Task<PlanningAgentResult> ProposeAsync(PlanningRequest request, CancellationToken cancellationToken) => Task.FromResult(result);
    }

    private sealed class FixedClock(DateTimeOffset value) : IClock
    {
        public DateTimeOffset UtcNow => value;
    }
}
