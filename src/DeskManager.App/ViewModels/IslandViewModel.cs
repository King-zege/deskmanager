using System.Collections.ObjectModel;
using DeskManager.Core.Application;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Windows;
using DeskManager.Core.Resources;

namespace DeskManager.App.ViewModels;

public sealed class IslandViewModel : ObservableObject
{
    private readonly IActiveTaskQuery _activeTaskQuery;
    private readonly ITaskDetailsQuery _detailsQuery;
    private readonly ITaskService _taskService;
    private readonly IIslandWindowController _controller;
    private readonly IResourceService _resourceService;
    private readonly IAppPreferencesService _preferencesService;
    private TaskSummary? _selectedTask;
    private TaskDetails? _quickDetails;
    private SortMode _sortMode = SortMode.Automatic;

    public IslandViewModel(IActiveTaskQuery activeTaskQuery, ITaskDetailsQuery detailsQuery, ITaskService taskService, IResourceService resourceService, IIslandWindowController controller, IAppPreferencesService preferencesService)
    {
        _activeTaskQuery = activeTaskQuery;
        _detailsQuery = detailsQuery;
        _taskService = taskService;
        _resourceService = resourceService;
        _controller = controller;
        _preferencesService = preferencesService;
        RefreshCommand = new AsyncCommand(RefreshAsync);
        BackCommand = new AsyncCommand(token => _controller.HandleEscapeAsync(token));
        ToggleSortModeCommand = new AsyncCommand(ToggleSortModeAsync);
        MoveSelectedLeftCommand = new AsyncCommand(token => MoveSelectedAsync(-1, token), () => SortMode == SortMode.Custom && SelectedTask is not null);
        MoveSelectedRightCommand = new AsyncCommand(token => MoveSelectedAsync(1, token), () => SortMode == SortMode.Custom && SelectedTask is not null);
    }

    public ObservableCollection<TaskSummary> ActiveTasks { get; } = [];
    public ObservableCollection<TaskResource> QuickResources { get; } = [];
    public TaskSummary? SelectedTask { get => _selectedTask; private set => SetProperty(ref _selectedTask, value); }
    public TaskDetails? QuickDetails { get => _quickDetails; private set => SetProperty(ref _quickDetails, value); }
    public SortMode SortMode { get => _sortMode; private set => SetProperty(ref _sortMode, value); }
    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand BackCommand { get; }
    public AsyncCommand ToggleSortModeCommand { get; }
    public AsyncCommand MoveSelectedLeftCommand { get; }
    public AsyncCommand MoveSelectedRightCommand { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        SortMode = (await _preferencesService.LoadAsync(cancellationToken).ConfigureAwait(true)).SortMode;
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    public void SelectTask(TaskSummary task)
    {
        SelectedTask = task;
        MoveSelectedLeftCommand.RaiseCanExecuteChanged();
        MoveSelectedRightCommand.RaiseCanExecuteChanged();
    }

    public async Task OpenTaskAsync(TaskSummary task, CancellationToken cancellationToken)
    {
        SelectedTask = task;
        QuickDetails = await _detailsQuery.GetAsync(task.Id, cancellationToken).ConfigureAwait(true);
        QuickResources.Clear();
        foreach (var resource in (await _resourceService.ListAsync(task.Id, cancellationToken).ConfigureAwait(true)).Take(3))
            QuickResources.Add(resource);
        await _controller.OpenQuickDetailAsync(cancellationToken).ConfigureAwait(true);
        MoveSelectedLeftCommand.RaiseCanExecuteChanged();
        MoveSelectedRightCommand.RaiseCanExecuteChanged();
    }

    public async Task CycleNodeStatusAsync(Guid nodeId, CancellationToken cancellationToken)
    {
        if (QuickDetails is null) return;
        var nodes = QuickDetails.TimelineNodes.Select(node => new TimelineNodeInput(
            node.Id, node.Title, node.Description, node.PlannedStartUtc, node.PlannedStartTimeZoneId,
            node.DueAtUtc, node.DueAtTimeZoneId,
            node.Id == nodeId ? Next(node.Status) : node.Status, node.Position)).ToArray();
        QuickDetails = await _taskService.UpdateAsync(new TaskUpdate(QuickDetails.Id, QuickDetails.Version,
            QuickDetails.Title, QuickDetails.Description, QuickDetails.NotesMarkdown, QuickDetails.DeadlineUtc,
            QuickDetails.DeadlineTimeZoneId, QuickDetails.Urgency, nodes), cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task RefreshAsync(CancellationToken cancellationToken)
    {
        var focusedId = SelectedTask?.Id;
        var tasks = await _activeTaskQuery.ListAsync(SortMode, cancellationToken).ConfigureAwait(true);
        ActiveTasks.Clear();
        foreach (var task in tasks) ActiveTasks.Add(task);
        SelectedTask = focusedId is null ? null : ActiveTasks.SingleOrDefault(task => task.Id == focusedId);
    }

    private async Task ToggleSortModeAsync(CancellationToken cancellationToken)
    {
        if (SortMode == SortMode.Automatic)
        {
            await _taskService.ReorderAsync(ActiveTasks.Select(task => task.Id).ToArray(), cancellationToken).ConfigureAwait(true);
            SortMode = SortMode.Custom;
        }
        else
        {
            SortMode = SortMode.Automatic;
        }

        await _preferencesService.SetSortModeAsync(SortMode, cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
        MoveSelectedLeftCommand.RaiseCanExecuteChanged();
        MoveSelectedRightCommand.RaiseCanExecuteChanged();
    }

    private async Task MoveSelectedAsync(int direction, CancellationToken cancellationToken)
    {
        if (SelectedTask is null || SortMode != SortMode.Custom) return;
        var ids = ActiveTasks.Select(task => task.Id).ToList();
        var current = ids.IndexOf(SelectedTask.Id);
        var target = current + direction;
        if (target < 0 || target >= ids.Count) return;
        (ids[current], ids[target]) = (ids[target], ids[current]);
        await _taskService.ReorderAsync(ids, cancellationToken).ConfigureAwait(true);
        await RefreshAsync(cancellationToken).ConfigureAwait(true);
    }

    private static NodeStatus Next(NodeStatus status) => status switch
    {
        NodeStatus.Pending => NodeStatus.InProgress,
        NodeStatus.InProgress => NodeStatus.Completed,
        _ => NodeStatus.Pending,
    };
}
