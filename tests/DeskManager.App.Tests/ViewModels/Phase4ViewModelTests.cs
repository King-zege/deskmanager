using DeskManager.App.ViewModels;
using DeskManager.Core.Application;
using DeskManager.Core.Backup;
using DeskManager.Core.Domain;
using DeskManager.Core.Persistence;
using DeskManager.Core.Reminders;
using DeskManager.Core.Resources;

namespace DeskManager.App.Tests.ViewModels;

public sealed class Phase4ViewModelTests
{
    [Fact]
    public async Task BackupImport_RequiresPreviewThenExplicitConfirmation()
    {
        var backup = new FakeBackupService();
        var viewModel = CreateViewModel(backup: backup);

        await viewModel.PreviewImportAsync("synthetic.zip", CancellationToken.None);

        Assert.NotNull(viewModel.PendingImportPreview);
        Assert.Equal(0, backup.ImportCalls);
        viewModel.ConfirmImportCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.ConfirmImportCommand.IsRunning);
        Assert.Equal(1, backup.ImportCalls);
        Assert.Null(viewModel.PendingImportPreview);
    }

    [Fact]
    public async Task SelectedTask_ResourceAndReminderOperationsUseCoreServices()
    {
        var taskId = Guid.NewGuid();
        var resources = new FakeResourceService();
        var reminders = new FakeReminderService();
        var viewModel = CreateViewModel(taskId, resources, reminders);
        await viewModel.InitializeAsync(CancellationToken.None);
        viewModel.SelectedActiveTask = Assert.Single(viewModel.ActiveTasks);
        viewModel.NewResourceUrl = "https://example.test/reference";
        viewModel.NewResourceName = "Reference";
        viewModel.ReminderOffsetsMinutes = "60, 15, 60";

        viewModel.AddUrlResourceCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.AddUrlResourceCommand.IsRunning);
        viewModel.SaveRemindersCommand.Execute(null);
        await WaitUntilAsync(() => !viewModel.SaveRemindersCommand.IsRunning);

        Assert.Equal(taskId, resources.LastTaskId);
        Assert.Equal(new Uri("https://example.test/reference"), resources.LastUrl);
        Assert.Equal([TimeSpan.FromHours(1), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)], reminders.LastOffsets);
    }

    private static MainWindowViewModel CreateViewModel(
        Guid? taskId = null,
        IResourceService? resources = null,
        IReminderService? reminders = null,
        IBackupService? backup = null) => new(
            new FakeQuery(taskId), new FakeTaskService(), new FakeArchiveService(), false, resources, reminders, backup);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class FakeBackupService : IBackupService
    {
        public int ImportCalls { get; private set; }
        public Task<BackupManifest> ExportAsync(string destinationPath, CancellationToken cancellationToken) =>
            Task.FromResult(new BackupManifest(1, "1", DateTimeOffset.UtcNow, []));
        public Task<ImportPreview> PreviewImportAsync(string sourcePath, CancellationToken cancellationToken)
        {
            var token = Guid.NewGuid().ToString("N");
            return Task.FromResult(new ImportPreview(sourcePath, new BackupManifest(1, "1", DateTimeOffset.UtcNow, []), 1, 0, [], token));
        }

        public Task<ImportResult> ImportAsync(ValidatedImport import, CancellationToken cancellationToken)
        {
            ImportCalls++;
            return Task.FromResult(new ImportResult(1, 0, 0));
        }
    }

    private sealed class FakeResourceService : IResourceService
    {
        public Guid LastTaskId { get; private set; }
        public Uri? LastUrl { get; private set; }
        public Task<TaskResource> AddUrlAsync(Guid taskId, Uri url, string displayName, CancellationToken cancellationToken)
        {
            LastTaskId = taskId;
            LastUrl = url;
            return Task.FromResult(Resource(taskId, url, displayName));
        }

        public Task<TaskResource> AddFileAsync(Guid taskId, string selectedFilePath, string displayName, bool copyToLibrary, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<TaskResource>> ListAsync(Guid taskId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TaskResource>>([]);
        public Task<TaskResource> RelocateLinkedFileAsync(Guid resourceId, string selectedFilePath, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskResource> RenameAsync(Guid resourceId, string displayName, CancellationToken cancellationToken) => throw new NotSupportedException();
        private static TaskResource Resource(Guid taskId, Uri url, string name) => new(Guid.NewGuid(), taskId, ResourceKind.Url, name, url, null, null, null, null, null, null, ResourceAvailability.Unverified, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
    }

    private sealed class FakeReminderService : IReminderService
    {
        public IReadOnlyList<TimeSpan> LastOffsets { get; private set; } = [];
        public Task<IReadOnlyList<TaskReminder>> SetOffsetsAsync(Guid taskId, IReadOnlyList<TimeSpan> offsets, CancellationToken cancellationToken)
        {
            LastOffsets = offsets;
            return Task.FromResult<IReadOnlyList<TaskReminder>>([]);
        }

        public Task<IReadOnlyList<TaskReminder>> ListAsync(Guid taskId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<TaskReminder>>([]);
    }

    private sealed class FakeQuery(Guid? taskId) : IActiveTaskQuery
    {
        public Task<IReadOnlyList<TaskSummary>> ListAsync(SortMode sortMode, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TaskSummary>>(taskId is null ? [] : [new TaskSummary(taskId.Value, "Task", DateTimeOffset.UtcNow.AddDays(1), Urgency.Normal, null, DateTimeOffset.UtcNow, 0, 0, null)]);
    }

    private sealed class FakeTaskService : ITaskService
    {
        public Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task CancelAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReactivateAsync(Guid taskId, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class FakeArchiveService : IArchiveService
    {
        public Task<PagedResult<ArchivedTaskSummary>> SearchAsync(ArchiveQuery query, CancellationToken cancellationToken) => Task.FromResult(new PagedResult<ArchivedTaskSummary>([], 0));
        public Task<TaskDetails> GetAsync(Guid taskId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
