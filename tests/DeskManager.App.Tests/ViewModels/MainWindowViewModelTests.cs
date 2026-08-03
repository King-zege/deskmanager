using DeskManager.App.ViewModels;
using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Windows;

namespace DeskManager.App.Tests.ViewModels;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public async Task FR003_NoPlannerOrKey_ManualCreationRemainsAvailable()
    {
        var taskService = new FakeTaskService();
        var query = new FakeActiveTaskQuery();
        var viewModel = new MainWindowViewModel(query, taskService, new FakeArchiveService(), false)
        {
            NewTaskTitle = "离线手动任务",
        };

        viewModel.CreateManualTaskCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.CreateManualTaskCommand.IsRunning);

        Assert.Equal(1, taskService.CreateCalls);
        Assert.Equal("离线手动任务", taskService.LastDraft?.Title);
        Assert.Null(viewModel.ErrorMessage);
    }

    [Fact]
    public void DatabaseReadOnly_EditCommandsAreDisabledButRefreshRemainsAvailable()
    {
        var viewModel = new MainWindowViewModel(
            new FakeActiveTaskQuery(), new FakeTaskService(), new FakeArchiveService(), true)
        {
            NewTaskTitle = "任务",
        };

        Assert.False(viewModel.CreateManualTaskCommand.CanExecute(null));
        Assert.True(viewModel.RefreshCommand.CanExecute(null));
    }

    [Fact]
    public async Task AsyncError_DomainDetailsMapToActionableChineseWithoutStackTrace()
    {
        var service = new FakeTaskService { CompleteError = new DomainRuleException(DomainErrorCodes.IncompleteNodesConfirmationRequired, "internal") };
        var viewModel = new MainWindowViewModel(new FakeActiveTaskQuery(), service, new FakeArchiveService(), false);

        await viewModel.CompleteAsync(Guid.NewGuid(), false, CancellationToken.None);

        Assert.Equal("仍有未完成节点，请确认后再完成任务。", viewModel.ErrorMessage);
        Assert.DoesNotContain("DeskManager", viewModel.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void Architecture_ViewModelConstructorsDoNotDependOnInfrastructureTypes()
    {
        var parameterTypes = typeof(MainWindowViewModel).GetConstructors().SelectMany(constructor => constructor.GetParameters()).Select(parameter => parameter.ParameterType);

        Assert.DoesNotContain(parameterTypes, type => type.Namespace?.Contains("Infrastructure", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(parameterTypes, type => type.Namespace?.Contains("EntityFrameworkCore", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task FR021_EditTaskAndTimeline_UsesTaskApplicationService()
    {
        var id = Guid.NewGuid();
        var summary = new TaskSummary(id, "Task", null, Urgency.Normal, null, DateTimeOffset.UtcNow, 0, 0, null);
        var details = new TaskDetails(id, "Task", "Old", null, null, null, Urgency.Normal, TaskLifecycle.Active,
            null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 3, []);
        var tasks = new FakeTaskService();
        var viewModel = new MainWindowViewModel(new FakeActiveTaskQuery(summary), tasks, new FakeArchiveService(), false,
            taskDetailsQuery: new FakeTaskDetailsQuery(details));
        await viewModel.InitializeAsync(CancellationToken.None);
        viewModel.SelectedActiveTask = Assert.Single(viewModel.ActiveTasks);
        await viewModel.LoadSelectedTaskDataAsync(CancellationToken.None);
        viewModel.EditTitle = "Edited";
        viewModel.AddTimelineNodeCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.AddTimelineNodeCommand.IsRunning);
        viewModel.SaveTaskEditsCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.SaveTaskEditsCommand.IsRunning);

        Assert.Equal("Edited", tasks.LastUpdate?.Title);
        Assert.Single(tasks.LastUpdate!.TimelineNodes);
        Assert.Equal(3, tasks.LastUpdate.ExpectedVersion);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class FakeActiveTaskQuery(TaskSummary? item = null) : IActiveTaskQuery
    {
        public Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskSummary>>(item is null ? [] : [item]);
    }

    private sealed class FakeTaskService : ITaskService
    {
        public int CreateCalls { get; private set; }
        public ConfirmedTaskDraft? LastDraft { get; private set; }
        public Exception? CompleteError { get; init; }
        public TaskUpdate? LastUpdate { get; private set; }

        public Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken)
        {
            CreateCalls++;
            LastDraft = draft;
            return Task.FromResult(Details(Guid.NewGuid()));
        }

        public Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken)
        {
            LastUpdate = update;
            return Task.FromResult(Details(update.TaskId));
        }
        public Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken) => CompleteError is null ? Task.CompletedTask : Task.FromException(CompleteError);
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken) => Task.CompletedTask;

        private static TaskDetails Details(Guid id) => new(
            id, "任务", null, null, null, null, Urgency.Normal, TaskLifecycle.Active, null, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, []);
    }

    private sealed class FakeTaskDetailsQuery(TaskDetails details) : ITaskDetailsQuery
    {
        public Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken) => Task.FromResult<TaskDetails?>(details);
    }

    private sealed class FakeArchiveService : IArchiveService
    {
        public Task<PagedResult<ArchivedTaskSummary>> SearchAsync(ArchiveQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(new PagedResult<ArchivedTaskSummary>([], 0));

        public Task<TaskDetails> GetAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
