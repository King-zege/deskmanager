using System.Collections.ObjectModel;
using DeskManager.Core.Application;
using DeskManager.Core.Backup;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Planning;
using DeskManager.Core.Reminders;
using DeskManager.Core.Resources;
using DeskManager.Core.Windows;

namespace DeskManager.App.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly IActiveTaskQuery _activeTaskQuery;
    private readonly ITaskService _taskService;
    private readonly IArchiveService _archiveService;
    private readonly IResourceService? _resourceService;
    private readonly IReminderService? _reminderService;
    private readonly IBackupService? _backupService;
    private readonly IPlanningWorkflow? _planningWorkflow;
    private readonly IPlanningSettingsService? _planningSettingsService;
    private readonly ITaskDetailsQuery? _taskDetailsQuery;
    private readonly INotificationPlatform? _notificationPlatform;
    private readonly IAppPreferencesService? _appPreferencesService;
    private bool _isReadOnly;
    private bool _isBusy;
    private string? _errorMessage;
    private string _newTaskTitle = string.Empty;
    private string _archiveSearchText = string.Empty;
    private TaskSummary? _selectedActiveTask;
    private ArchivedTaskSummary? _selectedArchivedTask;
    private string _newResourceUrl = string.Empty;
    private string _newResourceName = string.Empty;
    private string _reminderOffsetsMinutes = string.Empty;
    private string? _backupStatus;
    private ImportPreview? _pendingImportPreview;
    private string _aiDescription = string.Empty;
    private string _aiDraftTitle = string.Empty;
    private string _aiDraftSummary = string.Empty;
    private string _aiDraftUrgency = Urgency.Normal.ToString();
    private string _aiDraftDeadline = string.Empty;
    private string? _planningStatusText;
    private Guid? _planningSessionId;
    private DraftNodeReviewItem? _selectedDraftNode;
    private bool _useSelectedResourcesForAi;
    private string _providerBaseUrl = "https://api.openai.com/v1/";
    private string _providerModelId = string.Empty;
    private string _providerApiKey = string.Empty;
    private string? _credentialStatus;
    private TaskDetails? _selectedTaskDetails;
    private string _editTitle = string.Empty;
    private string _editDescription = string.Empty;
    private string _editNotesMarkdown = string.Empty;
    private string _editDeadline = string.Empty;
    private string _editUrgency = Urgency.Normal.ToString();
    private ResourceReviewItem? _selectedResource;
    private string _resourceDisplayName = string.Empty;
    private string _notificationStatus = "正在检查系统通知状态…";
    private string _archiveOutcomeFilter = string.Empty;
    private string _archiveUrgencyFilter = string.Empty;
    private string _archiveFrom = string.Empty;
    private string _archiveTo = string.Empty;
    private int _archiveOffset;
    private int _archiveTotalCount;
    private TaskDetails? _archivedTaskDetails;
    private string _defaultReminderOffsetsMinutes = string.Empty;
    private IReadOnlyList<TimeSpan> _defaultReminderOffsets = [];

    public MainWindowViewModel(
        IActiveTaskQuery activeTaskQuery,
        ITaskService taskService,
        IArchiveService archiveService,
        bool isReadOnly,
        IResourceService? resourceService = null,
        IReminderService? reminderService = null,
        IBackupService? backupService = null,
        IPlanningWorkflow? planningWorkflow = null,
        IPlanningSettingsService? planningSettingsService = null,
        ITaskDetailsQuery? taskDetailsQuery = null,
        INotificationPlatform? notificationPlatform = null,
        IAppPreferencesService? appPreferencesService = null)
    {
        _activeTaskQuery = activeTaskQuery;
        _taskService = taskService;
        _archiveService = archiveService;
        _resourceService = resourceService;
        _reminderService = reminderService;
        _backupService = backupService;
        _planningWorkflow = planningWorkflow;
        _planningSettingsService = planningSettingsService;
        _taskDetailsQuery = taskDetailsQuery;
        _notificationPlatform = notificationPlatform;
        _appPreferencesService = appPreferencesService;
        _isReadOnly = isReadOnly;
        RefreshCommand = new AsyncCommand(RefreshAsync);
        CreateManualTaskCommand = new AsyncCommand(CreateManualTaskAsync, () => !IsReadOnly && !string.IsNullOrWhiteSpace(NewTaskTitle));
        SearchArchiveCommand = new AsyncCommand(SearchArchiveAsync);
        CompleteSelectedCommand = new AsyncCommand(token => CompleteAsync(SelectedActiveTask!.Id, false, token), () => !IsReadOnly && SelectedActiveTask is not null);
        ConfirmCompleteSelectedCommand = new AsyncCommand(token => CompleteAsync(SelectedActiveTask!.Id, true, token), () => !IsReadOnly && SelectedActiveTask is not null);
        CancelSelectedCommand = new AsyncCommand(token => CancelAsync(SelectedActiveTask!.Id, token), () => !IsReadOnly && SelectedActiveTask is not null);
        ReactivateSelectedCommand = new AsyncCommand(token => ReactivateAsync(SelectedArchivedTask!.Id, token), () => !IsReadOnly && SelectedArchivedTask is not null);
        AddUrlResourceCommand = new AsyncCommand(AddUrlResourceAsync, CanEditSelectedResources);
        SaveRemindersCommand = new AsyncCommand(SaveRemindersAsync, CanEditSelectedResources);
        ConfirmImportCommand = new AsyncCommand(ConfirmImportAsync, () => !IsReadOnly && PendingImportPreview is not null && _backupService is not null);
        GeneratePlanCommand = new AsyncCommand(GeneratePlanAsync, () => !IsReadOnly && _planningWorkflow is not null && !string.IsNullOrWhiteSpace(AiDescription));
        ConfirmPlanCommand = new AsyncCommand(ConfirmPlanAsync, () => !IsReadOnly && _planningWorkflow is not null && PlanningSessionId is not null);
        MoveDraftNodeUpCommand = new AsyncCommand(token => MoveDraftNodeAsync(-1, token), () => SelectedDraftNode is not null);
        MoveDraftNodeDownCommand = new AsyncCommand(token => MoveDraftNodeAsync(1, token), () => SelectedDraftNode is not null);
        SavePlanningSettingsCommand = new AsyncCommand(SavePlanningSettingsAsync, () => _planningSettingsService is not null);
        SaveTaskEditsCommand = new AsyncCommand(SaveTaskEditsAsync, () => !IsReadOnly && SelectedTaskDetails is not null);
        AddTimelineNodeCommand = new AsyncCommand(AddTimelineNodeAsync, () => !IsReadOnly && SelectedTaskDetails is not null);
        RenameResourceCommand = new AsyncCommand(RenameResourceAsync, () => CanEditSelectedResources() && SelectedResource is not null);
        PreviousArchivePageCommand = new AsyncCommand(PreviousArchivePageAsync, () => ArchiveOffset > 0);
        NextArchivePageCommand = new AsyncCommand(NextArchivePageAsync, () => ArchiveOffset + 50 < ArchiveTotalCount);
        SaveDefaultRemindersCommand = new AsyncCommand(SaveDefaultRemindersAsync, () => _appPreferencesService is not null);
    }

    public ObservableCollection<TaskSummary> ActiveTasks { get; } = [];

    public ObservableCollection<ArchivedTaskSummary> ArchivedTasks { get; } = [];

    public ObservableCollection<ResourceReviewItem> Resources { get; } = [];

    public ObservableCollection<TaskReminder> Reminders { get; } = [];

    public ObservableCollection<DraftNodeReviewItem> DraftNodes { get; } = [];
    public ObservableCollection<TimelineNodeEditItem> EditTimelineNodes { get; } = [];

    public AsyncCommand RefreshCommand { get; }

    public AsyncCommand CreateManualTaskCommand { get; }

    public AsyncCommand SearchArchiveCommand { get; }
    public AsyncCommand CompleteSelectedCommand { get; }
    public AsyncCommand ConfirmCompleteSelectedCommand { get; }
    public AsyncCommand CancelSelectedCommand { get; }
    public AsyncCommand ReactivateSelectedCommand { get; }
    public AsyncCommand AddUrlResourceCommand { get; }
    public AsyncCommand SaveRemindersCommand { get; }
    public AsyncCommand ConfirmImportCommand { get; }
    public AsyncCommand GeneratePlanCommand { get; }
    public AsyncCommand ConfirmPlanCommand { get; }
    public AsyncCommand MoveDraftNodeUpCommand { get; }
    public AsyncCommand MoveDraftNodeDownCommand { get; }
    public AsyncCommand SavePlanningSettingsCommand { get; }
    public AsyncCommand SaveTaskEditsCommand { get; }
    public AsyncCommand AddTimelineNodeCommand { get; }
    public AsyncCommand RenameResourceCommand { get; }
    public AsyncCommand PreviousArchivePageCommand { get; }
    public AsyncCommand NextArchivePageCommand { get; }
    public AsyncCommand SaveDefaultRemindersCommand { get; }

    public bool IsReadOnly
    {
        get => _isReadOnly;
        private set
        {
            if (SetProperty(ref _isReadOnly, value))
            {
                CreateManualTaskCommand.RaiseCanExecuteChanged();
                CompleteSelectedCommand.RaiseCanExecuteChanged();
                ConfirmCompleteSelectedCommand.RaiseCanExecuteChanged();
                CancelSelectedCommand.RaiseCanExecuteChanged();
                ReactivateSelectedCommand.RaiseCanExecuteChanged();
                AddUrlResourceCommand.RaiseCanExecuteChanged();
                SaveRemindersCommand.RaiseCanExecuteChanged();
                ConfirmImportCommand.RaiseCanExecuteChanged();
                GeneratePlanCommand.RaiseCanExecuteChanged();
                ConfirmPlanCommand.RaiseCanExecuteChanged();
                SaveTaskEditsCommand.RaiseCanExecuteChanged();
                AddTimelineNodeCommand.RaiseCanExecuteChanged();
                RenameResourceCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        private set => SetProperty(ref _errorMessage, value);
    }

    public string NewTaskTitle
    {
        get => _newTaskTitle;
        set
        {
            if (SetProperty(ref _newTaskTitle, value))
            {
                CreateManualTaskCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ArchiveSearchText
    {
        get => _archiveSearchText;
        set => SetProperty(ref _archiveSearchText, value);
    }

    public TaskSummary? SelectedActiveTask
    {
        get => _selectedActiveTask;
        set
        {
            if (SetProperty(ref _selectedActiveTask, value))
            {
                CompleteSelectedCommand.RaiseCanExecuteChanged();
                ConfirmCompleteSelectedCommand.RaiseCanExecuteChanged();
                CancelSelectedCommand.RaiseCanExecuteChanged();
                AddUrlResourceCommand.RaiseCanExecuteChanged();
                SaveRemindersCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string NewResourceUrl
    {
        get => _newResourceUrl;
        set => SetProperty(ref _newResourceUrl, value);
    }

    public string NewResourceName
    {
        get => _newResourceName;
        set => SetProperty(ref _newResourceName, value);
    }

    public ResourceReviewItem? SelectedResource
    {
        get => _selectedResource;
        set
        {
            if (SetProperty(ref _selectedResource, value))
            {
                ResourceDisplayName = value?.DisplayName ?? string.Empty;
                RenameResourceCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string ResourceDisplayName { get => _resourceDisplayName; set => SetProperty(ref _resourceDisplayName, value); }
    public string NotificationStatus { get => _notificationStatus; private set => SetProperty(ref _notificationStatus, value); }
    public string ArchiveOutcomeFilter { get => _archiveOutcomeFilter; set => SetProperty(ref _archiveOutcomeFilter, value); }
    public string ArchiveUrgencyFilter { get => _archiveUrgencyFilter; set => SetProperty(ref _archiveUrgencyFilter, value); }
    public string ArchiveFrom { get => _archiveFrom; set => SetProperty(ref _archiveFrom, value); }
    public string ArchiveTo { get => _archiveTo; set => SetProperty(ref _archiveTo, value); }
    public int ArchiveOffset { get => _archiveOffset; private set { if (SetProperty(ref _archiveOffset, value)) { PreviousArchivePageCommand.RaiseCanExecuteChanged(); NextArchivePageCommand.RaiseCanExecuteChanged(); } } }
    public int ArchiveTotalCount { get => _archiveTotalCount; private set { if (SetProperty(ref _archiveTotalCount, value)) { Notify(nameof(ArchivePageText)); NextArchivePageCommand.RaiseCanExecuteChanged(); } } }
    public string ArchivePageText => $"{(ArchiveTotalCount == 0 ? 0 : ArchiveOffset + 1)}–{Math.Min(ArchiveOffset + 50, ArchiveTotalCount)} / {ArchiveTotalCount}";
    public TaskDetails? ArchivedTaskDetails { get => _archivedTaskDetails; private set => SetProperty(ref _archivedTaskDetails, value); }
    public string DefaultReminderOffsetsMinutes { get => _defaultReminderOffsetsMinutes; set => SetProperty(ref _defaultReminderOffsetsMinutes, value); }

    public string ReminderOffsetsMinutes
    {
        get => _reminderOffsetsMinutes;
        set => SetProperty(ref _reminderOffsetsMinutes, value);
    }

    public string? BackupStatus
    {
        get => _backupStatus;
        private set => SetProperty(ref _backupStatus, value);
    }

    public ImportPreview? PendingImportPreview
    {
        get => _pendingImportPreview;
        private set
        {
            if (SetProperty(ref _pendingImportPreview, value))
            {
                ConfirmImportCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string AiDescription { get => _aiDescription; set { if (SetProperty(ref _aiDescription, value)) GeneratePlanCommand.RaiseCanExecuteChanged(); } }
    public string AiDraftTitle { get => _aiDraftTitle; set => SetProperty(ref _aiDraftTitle, value); }
    public string AiDraftSummary { get => _aiDraftSummary; set => SetProperty(ref _aiDraftSummary, value); }
    public string AiDraftUrgency { get => _aiDraftUrgency; set => SetProperty(ref _aiDraftUrgency, value); }
    public string AiDraftDeadline { get => _aiDraftDeadline; set => SetProperty(ref _aiDraftDeadline, value); }
    public string? PlanningStatusText { get => _planningStatusText; private set => SetProperty(ref _planningStatusText, value); }
    public bool UseSelectedResourcesForAi { get => _useSelectedResourcesForAi; set => SetProperty(ref _useSelectedResourcesForAi, value); }
    public string ProviderBaseUrl { get => _providerBaseUrl; set => SetProperty(ref _providerBaseUrl, value); }
    public string ProviderModelId { get => _providerModelId; set => SetProperty(ref _providerModelId, value); }
    public string ProviderApiKey { get => _providerApiKey; set => SetProperty(ref _providerApiKey, value); }
    public string? CredentialStatus { get => _credentialStatus; private set => SetProperty(ref _credentialStatus, value); }
    public TaskDetails? SelectedTaskDetails
    {
        get => _selectedTaskDetails;
        private set
        {
            if (SetProperty(ref _selectedTaskDetails, value))
            {
                SaveTaskEditsCommand.RaiseCanExecuteChanged();
                AddTimelineNodeCommand.RaiseCanExecuteChanged();
            }
        }
    }
    public string EditTitle { get => _editTitle; set => SetProperty(ref _editTitle, value); }
    public string EditDescription { get => _editDescription; set => SetProperty(ref _editDescription, value); }
    public string EditNotesMarkdown { get => _editNotesMarkdown; set => SetProperty(ref _editNotesMarkdown, value); }
    public string EditDeadline { get => _editDeadline; set => SetProperty(ref _editDeadline, value); }
    public string EditUrgency { get => _editUrgency; set => SetProperty(ref _editUrgency, value); }
    public Guid? PlanningSessionId
    {
        get => _planningSessionId;
        private set { if (SetProperty(ref _planningSessionId, value)) ConfirmPlanCommand.RaiseCanExecuteChanged(); }
    }

    public DraftNodeReviewItem? SelectedDraftNode
    {
        get => _selectedDraftNode;
        set
        {
            if (SetProperty(ref _selectedDraftNode, value))
            {
                MoveDraftNodeUpCommand.RaiseCanExecuteChanged();
                MoveDraftNodeDownCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public ArchivedTaskSummary? SelectedArchivedTask
    {
        get => _selectedArchivedTask;
        set
        {
            if (SetProperty(ref _selectedArchivedTask, value))
            {
                ReactivateSelectedCommand.RaiseCanExecuteChanged();
                ArchivedTaskDetails = null;
            }
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await RefreshAsync(cancellationToken);
        if (_notificationPlatform is not null)
            NotificationStatus = await _notificationPlatform.AreNotificationsEnabledAsync(cancellationToken)
                ? "Windows 系统通知已启用。"
                : "Windows 已阻止通知；提醒记录仍会保留，请在系统设置中启用通知。";
        if (_appPreferencesService is not null)
        {
            var preferences = await _appPreferencesService.LoadAsync(cancellationToken);
            _defaultReminderOffsets = preferences.DefaultReminderOffsets;
            DefaultReminderOffsetsMinutes = FormatOffsets(_defaultReminderOffsets);
        }
        if (_planningSettingsService is not null)
        {
            var settings = await _planningSettingsService.LoadAsync(cancellationToken);
            ProviderBaseUrl = settings.BaseUrl?.AbsoluteUri ?? ProviderBaseUrl;
            ProviderModelId = settings.ModelId ?? string.Empty;
            CredentialStatus = settings.HasCredential ? "API Key 已安全存储。" : "尚未设置 API Key；手动创建不受影响。";
        }
    }

    public async Task SelectTaskAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await RefreshCoreAsync(cancellationToken);
        SelectedActiveTask = ActiveTasks.SingleOrDefault(task => task.Id == taskId);
        await LoadSelectedTaskDataAsync(cancellationToken);
    }

    public async Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            await _taskService.CompleteAsync(taskId, confirmIncompleteNodes, token).ConfigureAwait(true);
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    public async Task CancelAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            await _taskService.CancelAsync(taskId, token).ConfigureAwait(true);
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    public async Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            await _taskService.ReactivateAsync(taskId, token).ConfigureAwait(true);
            await SearchArchiveCoreAsync(token).ConfigureAwait(true);
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    public Task LoadSelectedTaskDataAsync(CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token =>
        {
            if (SelectedActiveTask is null)
            {
                SelectedTaskDetails = null;
                EditTimelineNodes.Clear();
                Resources.Clear();
                Reminders.Clear();
                return;
            }

            if (_taskDetailsQuery is not null)
            {
                SelectedTaskDetails = await _taskDetailsQuery.GetAsync(SelectedActiveTask.Id, token).ConfigureAwait(true);
                if (SelectedTaskDetails is not null)
                {
                    EditTitle = SelectedTaskDetails.Title;
                    EditDescription = SelectedTaskDetails.Description ?? string.Empty;
                    EditNotesMarkdown = SelectedTaskDetails.NotesMarkdown ?? string.Empty;
                    EditDeadline = SelectedTaskDetails.DeadlineUtc?.ToString("O") ?? string.Empty;
                    EditUrgency = SelectedTaskDetails.Urgency.ToString();
                    Replace(EditTimelineNodes, SelectedTaskDetails.TimelineNodes.OrderBy(item => item.Position).Select(TimelineNodeEditItem.From));
                }
            }

            if (_resourceService is not null)
            {
                Replace(Resources, (await _resourceService.ListAsync(SelectedActiveTask.Id, token).ConfigureAwait(true)).Select(ResourceReviewItem.From));
            }

            if (_reminderService is not null)
            {
                var reminders = await _reminderService.ListAsync(SelectedActiveTask.Id, token).ConfigureAwait(true);
                Replace(Reminders, reminders);
                ReminderOffsetsMinutes = string.Join(", ", reminders.Select(item => item.Offset.TotalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
        }, cancellationToken);

    public Task AddSelectedFileAsync(string path, bool managed, CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token =>
        {
            if (_resourceService is null || SelectedActiveTask is null)
            {
                throw new InvalidOperationException("Resource service is unavailable.");
            }

            await _resourceService.AddFileAsync(SelectedActiveTask.Id, path, Path.GetFileName(path), managed, token).ConfigureAwait(true);
            Replace(Resources, (await _resourceService.ListAsync(SelectedActiveTask.Id, token).ConfigureAwait(true)).Select(ResourceReviewItem.From));
        }, cancellationToken);

    public Task RelocateSelectedResourceAsync(string path, CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token =>
        {
            if (_resourceService is null || SelectedResource is null)
                throw new InvalidOperationException("Resource service is unavailable.");
            await _resourceService.RelocateLinkedFileAsync(SelectedResource.Id, path, token).ConfigureAwait(true);
            await ReloadResourcesAsync(token).ConfigureAwait(true);
        }, cancellationToken);

    public Task ExportBackupAsync(string path, CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token =>
        {
            if (_backupService is null)
            {
                throw new InvalidOperationException("Backup service is unavailable.");
            }

            var manifest = await _backupService.ExportAsync(path, token).ConfigureAwait(true);
            BackupStatus = $"Backup exported with {manifest.Entries.Count} validated entries.";
        }, cancellationToken);

    public Task PreviewImportAsync(string path, CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token =>
        {
            if (_backupService is null || IsReadOnly)
            {
                throw new InvalidOperationException("Backup import is unavailable.");
            }

            PendingImportPreview = await _backupService.PreviewImportAsync(path, token).ConfigureAwait(true);
            BackupStatus = $"Validated preview: {PendingImportPreview.TaskCount} tasks, {PendingImportPreview.ResourceCount} resources, {PendingImportPreview.Conflicts.Count} conflicts. Confirm to commit.";
        }, cancellationToken);

    private Task RefreshAsync(CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(RefreshCoreAsync, cancellationToken);

    private async Task RefreshCoreAsync(CancellationToken cancellationToken)
    {
        var tasks = await _activeTaskQuery.ListAsync(SortMode.Automatic, cancellationToken).ConfigureAwait(true);
        Replace(ActiveTasks, tasks);
    }

    private Task SearchArchiveAsync(CancellationToken cancellationToken) =>
        ExecuteGuardedAsync(async token => { ArchiveOffset = 0; await SearchArchiveCoreAsync(token).ConfigureAwait(true); }, cancellationToken);

    private async Task SearchArchiveCoreAsync(CancellationToken cancellationToken)
    {
        var outcome = ParseEnum<ArchiveOutcome>(ArchiveOutcomeFilter, "Archive outcome");
        var urgency = ParseEnum<Urgency>(ArchiveUrgencyFilter, "Urgency");
        var result = await _archiveService.SearchAsync(
            new ArchiveQuery(ArchiveSearchText, outcome, urgency, ParseOptional(ArchiveFrom), ParseOptional(ArchiveTo), ArchiveOffset, 50), cancellationToken).ConfigureAwait(true);
        Replace(ArchivedTasks, result.Items);
        ArchiveTotalCount = result.TotalCount;
        Notify(nameof(ArchivePageText));
    }

    public Task LoadSelectedArchivedTaskAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        ArchivedTaskDetails = SelectedArchivedTask is null ? null : await _archiveService.GetAsync(SelectedArchivedTask.Id, token).ConfigureAwait(true);
    }, cancellationToken);

    private Task PreviousArchivePageAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        ArchiveOffset = Math.Max(0, ArchiveOffset - 50);
        await SearchArchiveCoreAsync(token).ConfigureAwait(true);
    }, cancellationToken);

    private Task NextArchivePageAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        ArchiveOffset += 50;
        await SearchArchiveCoreAsync(token).ConfigureAwait(true);
    }, cancellationToken);

    private static TEnum? ParseEnum<TEnum>(string value, string field) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (Enum.TryParse<TEnum>(value, true, out var result) && Enum.IsDefined(result)) return result;
        throw new DomainRuleException(DomainErrorCodes.ValidationFailed, $"{field} is invalid.");
    }

    private async Task AddUrlResourceAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_resourceService is null || SelectedActiveTask is null || !Uri.TryCreate(NewResourceUrl, UriKind.Absolute, out var url))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "A valid absolute resource URL is required.");
            }

            var name = string.IsNullOrWhiteSpace(NewResourceName) ? url.Host : NewResourceName;
            await _resourceService.AddUrlAsync(SelectedActiveTask.Id, url, name, token).ConfigureAwait(true);
            NewResourceUrl = string.Empty;
            NewResourceName = string.Empty;
            await ReloadResourcesAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    private Task RenameResourceAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        if (_resourceService is null || SelectedResource is null)
            throw new InvalidOperationException("Resource service is unavailable.");
        await _resourceService.RenameAsync(SelectedResource.Id, ResourceDisplayName, token).ConfigureAwait(true);
        await ReloadResourcesAsync(token).ConfigureAwait(true);
    }, cancellationToken);

    private async Task ReloadResourcesAsync(CancellationToken cancellationToken)
    {
        if (_resourceService is null || SelectedActiveTask is null) return;
        Replace(Resources, (await _resourceService.ListAsync(SelectedActiveTask.Id, cancellationToken).ConfigureAwait(true)).Select(ResourceReviewItem.From));
        SelectedResource = null;
    }

    private async Task SaveRemindersAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_reminderService is null || SelectedActiveTask is null)
            {
                throw new InvalidOperationException("Reminder service is unavailable.");
            }

            var offsets = ReminderOffsetsMinutes.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                .Select(value => double.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
                    ? TimeSpan.FromMinutes(minutes)
                    : throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Reminder offsets must be minutes."))
                .ToArray();
            Replace(Reminders, await _reminderService.SetOffsetsAsync(SelectedActiveTask.Id, offsets, token).ConfigureAwait(true));
        }, cancellationToken).ConfigureAwait(true);
    }

    private async Task ConfirmImportAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_backupService is null || PendingImportPreview is null)
            {
                throw new InvalidOperationException("No validated import preview is pending.");
            }

            var preview = PendingImportPreview;
            var result = await _backupService.ImportAsync(new ValidatedImport(preview, preview.ValidationToken), token).ConfigureAwait(true);
            PendingImportPreview = null;
            BackupStatus = $"Import committed: {result.ImportedTasks} imported, {result.SkippedRecords} skipped, {result.CopiedConflicts} copied conflicts.";
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    private async Task GeneratePlanAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_planningWorkflow is null || _planningSettingsService is null)
            {
                throw new InvalidOperationException("Planning is unavailable.");
            }

            var settings = await _planningSettingsService.LoadAsync(token).ConfigureAwait(true);
            if (settings.BaseUrl is null || string.IsNullOrWhiteSpace(settings.ModelId))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Configure the provider before planning.");
            }

            var sessionId = Guid.NewGuid();
            var approved = UseSelectedResourcesForAi
                ? Resources.Where(resource => resource.IsApprovedForPlanning)
                    .Select(resource => new ApprovedResource(sessionId, resource.Resource, true, 20_000)).ToArray()
                : [];
            var request = new PlanningRequest(sessionId, AiDescription, NewTaskTitle, null, null, null, null,
                new PlanningProvider(settings.BaseUrl, settings.ModelId, settings.CredentialResourceIdentifier,
                    settings.Timeout, settings.DevelopmentMode), approved);
            var draft = await _planningWorkflow.GenerateAsync(request, token).ConfigureAwait(true);
            PlanningSessionId = sessionId;
            DraftNodes.Clear();
            if (draft.Proposal is not null)
            {
                AiDraftTitle = draft.Proposal.Title;
                AiDraftSummary = draft.Proposal.Summary ?? string.Empty;
                AiDraftUrgency = draft.Proposal.SuggestedUrgency.ToString();
                AiDraftDeadline = draft.Proposal.SuggestedDeadline?.ToString("O") ?? string.Empty;
                foreach (var node in draft.Proposal.Nodes)
                {
                    DraftNodes.Add(new DraftNodeReviewItem(node));
                }
            }
            else
            {
                AiDraftTitle = string.IsNullOrWhiteSpace(NewTaskTitle) ? "手动完善任务" : NewTaskTitle;
                AiDraftSummary = AiDescription;
            }

            PlanningStatusText = draft.Status == PlanningStatus.DraftReady
                ? $"草案已生成。资源警告：{draft.ResourceWarnings.Count}。请编辑后确认。"
                : $"模型输出无效（{draft.ErrorCategory}）；已停止调用，可手动编辑后确认。";
        }, cancellationToken).ConfigureAwait(true);
    }

    private async Task ConfirmPlanAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_planningWorkflow is null || PlanningSessionId is null
                || !Enum.TryParse<Urgency>(AiDraftUrgency, ignoreCase: true, out var urgency)
                || !Enum.IsDefined(urgency))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Draft urgency is invalid.");
            }

            DateTimeOffset? deadline = null;
            if (!string.IsNullOrWhiteSpace(AiDraftDeadline))
            {
                if (!DateTimeOffset.TryParse(AiDraftDeadline, System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var parsedDeadline))
                {
                    throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Draft deadline must be an ISO-8601 offset date-time.");
                }

                deadline = parsedDeadline;
            }

            var nodes = DraftNodes.Select((node, position) => new ReviewedDraftNode(
                node.TempId, node.Title, node.Description, node.PlannedStart, node.PlannedStart is null ? null : "UTC",
                node.DueAt, node.DueAt is null ? null : "UTC", position,
                node.IsKept ? DraftDecision.Modified : DraftDecision.Removed)).ToArray();
            var review = new ReviewedTaskPlan(AiDraftTitle, AiDraftSummary, null, deadline,
                deadline is null ? null : "UTC", urgency, nodes);
            await _planningWorkflow.SaveReviewAsync(PlanningSessionId.Value, review, token).ConfigureAwait(true);
            await _planningWorkflow.ConfirmAsync(PlanningSessionId.Value, review, _defaultReminderOffsets, token).ConfigureAwait(true);
            PlanningStatusText = "草案已由用户确认并写入正式任务。";
            PlanningSessionId = null;
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    private Task MoveDraftNodeAsync(int direction, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SelectedDraftNode is not null)
        {
            var current = DraftNodes.IndexOf(SelectedDraftNode);
            var target = current + direction;
            if (current >= 0 && target >= 0 && target < DraftNodes.Count)
            {
                DraftNodes.Move(current, target);
            }
        }

        return Task.CompletedTask;
    }

    public async Task SavePlanningSettingsAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            if (_planningSettingsService is null || !Uri.TryCreate(ProviderBaseUrl, UriKind.Absolute, out var baseUrl))
            {
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Provider Base URL is invalid.");
            }

            var settings = await _planningSettingsService.SaveAsync(baseUrl, ProviderModelId,
                string.IsNullOrWhiteSpace(ProviderApiKey) ? null : ProviderApiKey, TimeSpan.FromSeconds(60), false, token).ConfigureAwait(true);
            ProviderApiKey = string.Empty;
            CredentialStatus = settings.Warning ?? (settings.CredentialPersisted
                ? "API Key 已保存到 Windows Credential Locker。"
                : "Credential Locker 不可用；Key 仅在本次进程内保留。关闭应用后失效。");
        }, cancellationToken).ConfigureAwait(true);
    }

    private Task AddTimelineNodeAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EditTimelineNodes.Add(new TimelineNodeEditItem(Guid.NewGuid(), "新节点", string.Empty, string.Empty, string.Empty, NodeStatus.Pending));
        return Task.CompletedTask;
    }

    private Task SaveTaskEditsAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        if (SelectedTaskDetails is null || !Enum.TryParse<Urgency>(EditUrgency, true, out var urgency) || !Enum.IsDefined(urgency))
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Urgency is invalid.");
        DateTimeOffset? deadline = null;
        if (!string.IsNullOrWhiteSpace(EditDeadline))
        {
            if (!DateTimeOffset.TryParse(EditDeadline, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind, out var parsed))
                throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Deadline must be ISO-8601.");
            deadline = parsed;
        }

        var nodes = EditTimelineNodes.Select((node, position) => new TimelineNodeInput(
            node.Id, node.Title, NullIfWhiteSpace(node.Description), ParseOptional(node.PlannedStart),
            string.IsNullOrWhiteSpace(node.PlannedStart) ? null : TimeZoneInfo.Local.Id,
            ParseOptional(node.DueAt), string.IsNullOrWhiteSpace(node.DueAt) ? null : TimeZoneInfo.Local.Id,
            node.Status, position)).ToArray();
        var previouslyHadDeadline = SelectedTaskDetails.DeadlineUtc is not null;
        SelectedTaskDetails = await _taskService.UpdateAsync(new TaskUpdate(SelectedTaskDetails.Id, SelectedTaskDetails.Version,
            EditTitle, NullIfWhiteSpace(EditDescription), NullIfWhiteSpace(EditNotesMarkdown), deadline,
            deadline is null ? null : TimeZoneInfo.Local.Id, urgency, nodes), token).ConfigureAwait(true);
        if (!previouslyHadDeadline && deadline is not null && _reminderService is not null && _defaultReminderOffsets.Count > 0)
            Replace(Reminders, await _reminderService.SetOffsetsAsync(SelectedTaskDetails.Id, _defaultReminderOffsets, token).ConfigureAwait(true));
        await RefreshCoreAsync(token).ConfigureAwait(true);
    }, cancellationToken);

    private Task SaveDefaultRemindersAsync(CancellationToken cancellationToken) => ExecuteGuardedAsync(async token =>
    {
        if (_appPreferencesService is null) throw new InvalidOperationException("Preferences are unavailable.");
        _defaultReminderOffsets = ParseOffsets(DefaultReminderOffsetsMinutes);
        await _appPreferencesService.SetDefaultReminderOffsetsAsync(_defaultReminderOffsets, token).ConfigureAwait(true);
        DefaultReminderOffsetsMinutes = FormatOffsets(_defaultReminderOffsets);
    }, cancellationToken);

    private static IReadOnlyList<TimeSpan> ParseOffsets(string text) => text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
        .Select(value => double.TryParse(value, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var minutes)
            ? TimeSpan.FromMinutes(minutes)
            : throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Reminder offsets must be minutes."))
        .ToArray();

    private static string FormatOffsets(IEnumerable<TimeSpan> offsets) => string.Join(", ", offsets.Select(item => item.TotalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    private static DateTimeOffset? ParseOptional(string value) => string.IsNullOrWhiteSpace(value)
        ? null
        : DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var parsed)
            ? parsed
            : throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Timeline date must be ISO-8601.");

    private static string? NullIfWhiteSpace(string value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private bool CanEditSelectedResources() => !IsReadOnly && SelectedActiveTask is not null;

    private async Task CreateManualTaskAsync(CancellationToken cancellationToken)
    {
        await ExecuteGuardedAsync(async token =>
        {
            await _taskService.CreateAsync(
                new ConfirmedTaskDraft(NewTaskTitle, null, null, null, null, Urgency.Normal, []), token).ConfigureAwait(true);
            NewTaskTitle = string.Empty;
            await RefreshCoreAsync(token).ConfigureAwait(true);
        }, cancellationToken).ConfigureAwait(true);
    }

    private async Task ExecuteGuardedAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        IsBusy = true;
        ErrorMessage = null;
        try
        {
            await operation(cancellationToken).ConfigureAwait(true);
        }
        catch (DomainRuleException exception)
        {
            ErrorMessage = exception.Code == DomainErrorCodes.IncompleteNodesConfirmationRequired
                ? "仍有未完成节点，请确认后再完成任务。"
                : "输入不符合任务规则，请检查后重试。";
        }
        catch (ConcurrencyConflictException)
        {
            ErrorMessage = "任务已在其他操作中更新，请刷新后重试。";
        }
        catch (ReadOnlyProtectionException)
        {
            IsReadOnly = true;
            ErrorMessage = "数据库当前为只读保护状态，可继续查看和导出。";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            ErrorMessage = "操作失败，数据未被假装保存。请重试或导出诊断信息。";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }
}

public sealed class ResourceReviewItem(TaskResource resource) : ObservableObject
{
    private bool _isApprovedForPlanning;
    public TaskResource Resource { get; } = resource;
    public Guid Id => Resource.Id;
    public ResourceKind Kind => Resource.Kind;
    public string DisplayName => Resource.DisplayName;
    public Uri? Url => Resource.Url;
    public string? OriginalPath => Resource.OriginalPath;
    public ResourceAvailability Availability => Resource.Availability;
    public bool IsApprovedForPlanning { get => _isApprovedForPlanning; set => SetProperty(ref _isApprovedForPlanning, value); }
    public static ResourceReviewItem From(TaskResource resource) => new(resource);
}

public sealed class TimelineNodeEditItem(Guid id, string title, string description, string plannedStart, string dueAt, NodeStatus status) : ObservableObject
{
    private string _title = title;
    private string _description = description;
    private string _plannedStart = plannedStart;
    private string _dueAt = dueAt;
    private NodeStatus _status = status;
    public Guid Id { get; } = id;
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public string PlannedStart { get => _plannedStart; set => SetProperty(ref _plannedStart, value); }
    public string DueAt { get => _dueAt; set => SetProperty(ref _dueAt, value); }
    public NodeStatus Status { get => _status; set => SetProperty(ref _status, value); }
    public static TimelineNodeEditItem From(TimelineNodeDetails node) => new(node.Id, node.Title, node.Description ?? string.Empty,
        node.PlannedStartUtc?.ToString("O") ?? string.Empty, node.DueAtUtc?.ToString("O") ?? string.Empty, node.Status);
}
