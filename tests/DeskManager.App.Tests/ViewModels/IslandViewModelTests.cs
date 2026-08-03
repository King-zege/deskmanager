using DeskManager.App.ViewModels;
using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Resources;
using DeskManager.Core.Windows;

namespace DeskManager.App.Tests.ViewModels;

public sealed class IslandViewModelTests
{
    [Fact]
    public async Task Initialize_LoadsPersistedSortAndMovePersistsStableOrder()
    {
        var first = Summary("First");
        var second = Summary("Second");
        var query = new FakeQuery([first, second]);
        var tasks = new FakeTaskService();
        var preferences = new FakePreferences(SortMode.Custom);
        var viewModel = Create(query, tasks, preferences);

        await viewModel.InitializeAsync(CancellationToken.None);
        viewModel.SelectTask(second);
        viewModel.MoveSelectedLeftCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.MoveSelectedLeftCommand.IsRunning);

        Assert.Equal(SortMode.Custom, query.LastSortMode);
        Assert.Equal([second.Id, first.Id], tasks.LastOrder);
        Assert.Equal(second.Id, viewModel.SelectedTask?.Id);
    }

    [Fact]
    public async Task OpenAndCycleNode_UsesQueriesAndTaskApplicationService()
    {
        var summary = Summary("Task");
        var node = new TimelineNodeDetails(Guid.NewGuid(), summary.Id, "Node", null, null, null, null, null,
            NodeStatus.Pending, 0, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        var details = Details(summary.Id, [node]);
        var controller = new FakeController();
        var tasks = new FakeTaskService(details);
        var resources = new FakeResources(summary.Id);
        var viewModel = new IslandViewModel(new FakeQuery([summary]), new FakeDetails(details), tasks, resources,
            controller, new FakePreferences(SortMode.Automatic));
        await viewModel.InitializeAsync(CancellationToken.None);

        await viewModel.OpenTaskAsync(summary, CancellationToken.None);
        await viewModel.CycleNodeStatusAsync(node.Id, CancellationToken.None);

        Assert.True(controller.QuickDetailOpened);
        Assert.Single(viewModel.QuickResources);
        Assert.Equal(NodeStatus.InProgress, tasks.LastUpdate?.TimelineNodes.Single().Status);
    }

    [Fact]
    public void Architecture_IslandViewModelDependsOnlyOnCoreContracts()
    {
        var parameterTypes = typeof(IslandViewModel).GetConstructors().SelectMany(item => item.GetParameters()).Select(item => item.ParameterType);
        Assert.DoesNotContain(parameterTypes, type => type.Namespace?.Contains("Infrastructure", StringComparison.Ordinal) == true);
        Assert.DoesNotContain(parameterTypes, type => type.Namespace?.Contains("EntityFrameworkCore", StringComparison.Ordinal) == true);
    }

    private static IslandViewModel Create(FakeQuery query, FakeTaskService tasks, FakePreferences preferences) =>
        new(query, new FakeDetails(null), tasks, new FakeResources(null), new FakeController(), preferences);

    private static TaskSummary Summary(string title) => new(Guid.NewGuid(), title, DateTimeOffset.UtcNow.AddDays(1),
        Urgency.Normal, null, DateTimeOffset.UtcNow, 0, 1, "Node");

    private static TaskDetails Details(Guid id, IReadOnlyList<TimelineNodeDetails> nodes) => new(id, "Task", null, null,
        null, null, Urgency.Normal, TaskLifecycle.Active, null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1, nodes);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class FakeQuery(IReadOnlyList<TaskSummary> items) : IActiveTaskQuery
    {
        public SortMode LastSortMode { get; private set; }
        public Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken)
        {
            LastSortMode = sortMode;
            return Task.FromResult(items);
        }
    }

    private sealed class FakeDetails(TaskDetails? details) : ITaskDetailsQuery
    {
        public Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken) => Task.FromResult(details);
    }

    private sealed class FakeTaskService(TaskDetails? updated = null) : ITaskService
    {
        public IReadOnlyList<Guid>? LastOrder { get; private set; }
        public TaskUpdate? LastUpdate { get; private set; }
        public Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken)
        {
            LastUpdate = update;
            return Task.FromResult(updated ?? throw new InvalidOperationException());
        }
        public Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken)
        {
            LastOrder = orderedTaskIds;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeResources(Guid? taskId) : IResourceService
    {
        public Task<IReadOnlyList<TaskResource>> ListAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskResource>>(taskId == id ? [new TaskResource(Guid.NewGuid(), id, ResourceKind.Url,
                "Docs", new Uri("https://example.test"), null, null, null, null, null, null, ResourceAvailability.Available,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)] : []);
        public Task<TaskResource> AddUrlAsync(Guid taskId, Uri url, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskResource> AddFileAsync(Guid taskId, string selectedFilePath, string displayName, bool copyToLibrary, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskResource> RelocateLinkedFileAsync(Guid resourceId, string selectedFilePath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskResource> RenameAsync(Guid resourceId, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakePreferences(SortMode sortMode) : IAppPreferencesService
    {
        public Task<AppPreferences> LoadAsync(CancellationToken cancellationToken) => Task.FromResult(new AppPreferences(true, false, false, sortMode, []));
        public Task SaveFirstRunAsync(bool? startupEnabled, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetIslandPausedAsync(bool paused, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetSortModeAsync(SortMode mode, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetDefaultReminderOffsetsAsync(IReadOnlyList<TimeSpan> offsets, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeController : IIslandWindowController
    {
        public event EventHandler<IslandStateChanged>? StateChanged { add { } remove { } }
        public IslandPresentationState State => IslandPresentationState.Expanded;
        public bool QuickDetailOpened { get; private set; }
        public Task OpenQuickDetailAsync(CancellationToken cancellationToken) { QuickDetailOpened = true; return Task.CompletedTask; }
        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ExpandFromExplicitInputAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ActivateForInteractionAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task HandleEscapeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SetInteractionLockAsync(bool locked, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task PauseAsync(bool paused, CancellationToken cancellationToken) => Task.CompletedTask;
        public void NotifyPointerEntered() { }
        public void NotifyPointerLeft() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
