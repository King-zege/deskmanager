using DeskManager.App.ViewModels;
using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Planning;

namespace DeskManager.App.Tests.ViewModels;

public sealed class PlanningViewModelTests
{
    [Fact]
    public async Task AiDraft_RemainsDraftUntilExplicitConfirmAndSupportsEditRemoveAndOrder()
    {
        var workflow = new FakeWorkflow();
        var viewModel = new MainWindowViewModel(new EmptyQuery(), new NoOpTaskService(), new EmptyArchive(), false,
            planningWorkflow: workflow, planningSettingsService: new FakeSettings())
        {
            AiDescription = "Plan the release",
        };

        viewModel.GeneratePlanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.GeneratePlanCommand.IsRunning);

        Assert.Equal(1, workflow.GenerateCalls);
        Assert.Equal(0, workflow.ConfirmCalls);
        Assert.Equal(2, viewModel.DraftNodes.Count);
        viewModel.DraftNodes[0].Title = "User edited";
        viewModel.DraftNodes[1].IsKept = false;
        viewModel.SelectedDraftNode = viewModel.DraftNodes[0];
        viewModel.MoveDraftNodeDownCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.MoveDraftNodeDownCommand.IsRunning);

        viewModel.ConfirmPlanCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.ConfirmPlanCommand.IsRunning);

        Assert.Equal(1, workflow.ConfirmCalls);
        Assert.NotNull(workflow.LastReview);
        Assert.Equal("User edited", workflow.LastReview.Nodes[1].Title);
        Assert.Equal(DraftDecision.Removed, workflow.LastReview.Nodes[0].Decision);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeWorkflow : IPlanningWorkflow
    {
        public int GenerateCalls { get; private set; }
        public int ConfirmCalls { get; private set; }
        public ReviewedTaskPlan? LastReview { get; private set; }
        public Task<PlanningDraft> GenerateAsync(PlanningRequest request, CancellationToken cancellationToken)
        {
            GenerateCalls++;
            var proposal = new PlanProposal("Draft", "Summary", Urgency.Normal, null,
                [new PlanProposalNode("a", "First", null, null, null), new PlanProposalNode("b", "Second", null, null, null)], []);
            return Task.FromResult(new PlanningDraft(request.SessionId, PlanningStatus.DraftReady, proposal, 0, null, []));
        }

        public Task SaveReviewAsync(Guid sessionId, ReviewedTaskPlan review, CancellationToken cancellationToken) { LastReview = review; return Task.CompletedTask; }
        public Task<TaskDetails> ConfirmAsync(Guid sessionId, ReviewedTaskPlan review, IReadOnlyList<TimeSpan> reminderOffsets, CancellationToken cancellationToken)
        {
            ConfirmCalls++;
            LastReview = review;
            return Task.FromResult(new TaskDetails(Guid.NewGuid(), review.Title, review.Description, null, review.Deadline,
                review.DeadlineTimeZoneId, review.Urgency, TaskLifecycle.Active, null, null, null,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, []));
        }
    }

    private sealed class FakeSettings : IPlanningSettingsService
    {
        private static readonly PlanningSettings Value = new(new Uri("https://provider.example/v1/"), "model", "credential", TimeSpan.FromSeconds(10), false, true, true, null);
        public Task<PlanningSettings> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(Value);
        public Task<PlanningSettings> SaveAsync(Uri baseUrl, string modelId, string? newSecret, TimeSpan timeout, bool developmentMode, CancellationToken cancellationToken) => Task.FromResult(Value);
    }

    private sealed class EmptyQuery : IActiveTaskQuery
    {
        public Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TaskSummary>>([]);
    }

    private sealed class NoOpTaskService : ITaskService
    {
        public Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class EmptyArchive : IArchiveService
    {
        public Task<PagedResult<ArchivedTaskSummary>> SearchAsync(ArchiveQuery query, CancellationToken cancellationToken) => Task.FromResult(new PagedResult<ArchivedTaskSummary>([], 0));
        public Task<TaskDetails> GetAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
