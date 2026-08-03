using DeskManager.App.ViewModels;
using DeskManager.Core.Application;
using DeskManager.Core.Windows;
using DeskManager.Infrastructure;
using DeskManager.Infrastructure.Persistence;
using DeskManager.Infrastructure.Backup;
using DeskManager.Infrastructure.Planning;
using DeskManager.Infrastructure.Reminders;
using DeskManager.Infrastructure.Resources;
using DeskManager.Platform.Windows.Notifications;
using DeskManager.Platform.Windows.Security;
using DeskManager.Platform.Windows.Windows;
using Microsoft.Windows.AppLifecycle;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppNotifications;

namespace DeskManager.App;

public partial class App : Application
{
    private readonly IDiagnosticEventSink _diagnostics;
    private MainWindow? _window;
    private IslandWindow? _islandWindow;
    private IIslandWindowController? _islandController;
    private ITrayService? _trayService;
    private IAppPreferencesService? _preferencesService;
    private IPowerResumeService? _powerResumeService;
    private bool _islandPaused;
    private bool _isExiting;
    private MainWindowViewModel? _mainViewModel;
    private AppNotificationManager? _notificationManager;

    public App()
    {
        _diagnostics = new WindowsDiagnosticEventSink();
        UnhandledException += (_, eventArgs) =>
        {
            _diagnostics.RecordStartupStage($"unhandled-{eventArgs.Exception.GetType().Name.ToLowerInvariant()}-{eventArgs.Exception.HResult:x8}");
            _diagnostics.RecordStartupFailure(eventArgs.Exception);
        };
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var diagnostics = _diagnostics;
        diagnostics.RecordStartupStage("launch.begin");
        var launchDispatcher = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
        diagnostics.RecordStartupStage($"launch-thread-{Environment.CurrentManagedThreadId}");
        var currentInstance = AppInstance.GetCurrent();
        var mainInstance = AppInstance.FindOrRegisterForKey("DeskManager.Main");
        if (!mainInstance.IsCurrent)
        {
            await mainInstance.RedirectActivationToAsync(currentInstance.GetActivatedEventArgs());
            Exit();
            return;
        }

        mainInstance.Activated += (_, _) => _window?.DispatcherQueue.TryEnqueue(ShowMainWindow);
        _notificationManager = AppNotificationManager.Default;
        _notificationManager.NotificationInvoked += NotificationManager_NotificationInvoked;
        _notificationManager.Register();
        diagnostics.RecordStartupStage("single-instance.ready");
        var contextFactory = DeskManagerInfrastructure.CreateDefaultContextFactory();
        var initialization = await new DatabaseInitializer(contextFactory).InitializeAsync(CancellationToken.None);
        diagnostics.RecordStartupStage("database.ready");
        var repository = new SqliteTaskRepository(contextFactory, initialization.IsReadOnly);
        var clock = new SystemClock();
        var notificationPlatform = new WindowsNotificationPlatform();
        var reminderScheduler = new ReminderScheduler(contextFactory, notificationPlatform, clock);
        var taskService = new TaskApplicationService(repository, clock, reminderScheduler);
        var archiveService = new SqliteArchiveService(contextFactory, repository);
        diagnostics.RecordStartupStage("task-services.ready");
        var libraryRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskManager",
            "library");
        var managedFileStore = new ManagedFileStore(libraryRoot);
        var resourceService = new SqliteResourceService(contextFactory, managedFileStore, clock);
        var reminderService = new SqliteReminderService(contextFactory, reminderScheduler);
        var backupService = new ZipBackupService(contextFactory, libraryRoot, "1.0.0");
        diagnostics.RecordStartupStage("resource-services.ready");
        var credentialStore = new WindowsCredentialStore();
        diagnostics.RecordStartupStage("credential-store.ready");
        var planningSettings = new SqlitePlanningSettingsService(contextFactory, credentialStore);
        var resourceReader = new SessionRoutingResourceReader(libraryRoot, TimeSpan.FromSeconds(30));
        var planningHttpClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var planningAgent = new OpenAiCompatiblePlanningAgent(planningHttpClient, credentialStore, resourceReader, resourceReader);
        var planningWorkflow = new SqlitePlanningWorkflow(contextFactory, planningAgent, clock, reminderScheduler);
        diagnostics.RecordStartupStage("planning-services.ready");
        var startupService = new WindowsStartupService();
        _preferencesService = new SqliteAppPreferencesService(contextFactory);
        diagnostics.RecordStartupStage("services.composed");
        var preferences = await _preferencesService.LoadAsync(CancellationToken.None);
        diagnostics.RecordStartupStage("preferences.ready");
        var viewModel = new MainWindowViewModel(
            new SqliteActiveTaskQuery(repository), taskService, archiveService, initialization.IsReadOnly,
            resourceService, reminderService, backupService, planningWorkflow, planningSettings,
            new SqliteTaskDetailsQuery(repository), notificationPlatform, _preferencesService);
        _mainViewModel = viewModel;
        diagnostics.RecordStartupStage("main-view-model.ready");
        diagnostics.RecordStartupStage($"window-thread-{Environment.CurrentManagedThreadId}-{launchDispatcher.HasThreadAccess.ToString().ToLowerInvariant()}");
        _window = new MainWindow(viewModel, startupService, _preferencesService, diagnostics,
            new WindowsExternalLinkLauncher(), new WindowsResourceLauncher(libraryRoot));
        diagnostics.RecordStartupStage("main-window.created");
        _window.Activate();
        diagnostics.RecordStartupStage("main-window.active");
        await viewModel.InitializeAsync(CancellationToken.None);
        await _window.RefreshStartupStatusAsync(CancellationToken.None);
        diagnostics.RecordStartupStage("main-window.ready");

        _islandWindow = new IslandWindow();
        var islandHandle = WinRT.Interop.WindowNative.GetWindowHandle(_islandWindow);
        _islandController = new WindowsIslandWindowController(islandHandle);
        var islandViewModel = new IslandViewModel(new SqliteActiveTaskQuery(repository),
            new SqliteTaskDetailsQuery(repository), taskService, resourceService, _islandController, _preferencesService);
        _islandWindow.InitializeRuntime(islandViewModel, _islandController);
        _islandWindow.OpenMainRequested += (_, _) => ShowMainWindow();
        await islandViewModel.InitializeAsync(CancellationToken.None);
        await _islandController.StartAsync(CancellationToken.None);
        diagnostics.RecordStartupStage("island.ready");
        _islandPaused = preferences.IslandPaused;
        if (_islandPaused) await _islandController.PauseAsync(true, CancellationToken.None);

        _trayService = new WindowsTrayService();
        _trayService.OpenRequested += (_, _) => _window.DispatcherQueue.TryEnqueue(ShowMainWindow);
        _trayService.ToggleIslandRequested += (_, _) => _window.DispatcherQueue.TryEnqueue(ToggleIslandAsync);
        _trayService.ExitRequested += (_, _) => _window.DispatcherQueue.TryEnqueue(ExitApplicationAsync);
        _trayService.Show();

        if (!initialization.IsReadOnly)
        {
            await reminderScheduler.ReconcileAllAsync(CancellationToken.None);
            _powerResumeService = new WindowsPowerResumeService();
            _powerResumeService.Resumed += (_, _) => _window.DispatcherQueue.TryEnqueue(async () =>
                await reminderScheduler.ReconcileAllAsync(CancellationToken.None));
        }

        if (!preferences.FirstRunCompleted)
        {
            await _window.ShowFirstRunAsync(CancellationToken.None);
        }
        diagnostics.RecordStartupStage("launch.ready");
    }

    private void ShowMainWindow()
    {
        if (_isExiting || _window is null) return;
        _window.Activate();
    }

    private void NotificationManager_NotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        if (!args.Arguments.TryGetValue("task", out var taskValue) || !Guid.TryParse(taskValue, out var taskId)) return;
        _window?.DispatcherQueue.TryEnqueue(async () =>
        {
            ShowMainWindow();
            if (_mainViewModel is not null) await _mainViewModel.SelectTaskAsync(taskId, CancellationToken.None);
        });
    }

    private async void ToggleIslandAsync()
    {
        if (_islandController is null || _preferencesService is null) return;
        _islandPaused = !_islandPaused;
        await _islandController.PauseAsync(_islandPaused, CancellationToken.None);
        await _preferencesService.SetIslandPausedAsync(_islandPaused, CancellationToken.None);
    }

    private async void ExitApplicationAsync()
    {
        if (_isExiting) return;
        _isExiting = true;
        _trayService?.Dispose();
        if (_notificationManager is not null)
        {
            _notificationManager.NotificationInvoked -= NotificationManager_NotificationInvoked;
            _notificationManager.Unregister();
            _notificationManager = null;
        }
        _powerResumeService?.Dispose();
        _trayService = null;
        if (_islandController is not null) await _islandController.DisposeAsync();
        _islandWindow?.Close();
        if (_window is not null) { _window.AllowClose = true; _window.Close(); }
        Exit();
    }
}
