using DeskManager.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Windows.Storage.Pickers;
using DeskManager.Core.Windows;
using DeskManager.App.Controls;

namespace DeskManager.App;

public sealed partial class MainWindow : Window
{
    private readonly IStartupService? _startupService;
    private readonly IAppPreferencesService? _preferencesService;
    private readonly IExternalLinkLauncher? _externalLinkLauncher;
    private readonly IResourceLauncher? _resourceLauncher;

    public MainWindow(MainWindowViewModel viewModel, IStartupService? startupService = null, IAppPreferencesService? preferencesService = null, IDiagnosticEventSink? diagnostics = null, IExternalLinkLauncher? externalLinkLauncher = null, IResourceLauncher? resourceLauncher = null)
    {
        diagnostics?.RecordStartupStage("main-window.constructor");
        _startupService = startupService;
        _preferencesService = preferencesService;
        _externalLinkLauncher = externalLinkLauncher;
        _resourceLauncher = resourceLauncher;
        diagnostics?.RecordStartupStage("main-window.xamlload.begin");
        InitializeComponent();
        diagnostics?.RecordStartupStage("main-window.xamlload.ready");
        Root.DataContext = viewModel;
        AppWindow.Resize(new SizeInt32(1180, 760));
        AppWindow.Closing += AppWindow_Closing;
    }

    public async Task ShowFirstRunAsync(CancellationToken cancellationToken)
    {
        if (_startupService is null || _preferencesService is null) return;
        await WaitForXamlRootAsync(cancellationToken);
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "欢迎使用 DeskManager",
            Content = "任务、附件引用和规划历史保存在本机。LLM 完全可选；API Key 只进入 Windows Credential Locker。关闭主窗口后应用留在系统托盘。是否随 Windows 登录启动？",
            PrimaryButtonText = "启用登录启动",
            SecondaryButtonText = "暂不启用",
            DefaultButton = ContentDialogButton.Secondary,
        };
        var result = await dialog.ShowAsync();
        cancellationToken.ThrowIfCancellationRequested();
        var requested = result == ContentDialogResult.Primary;
        var enabled = requested && await _startupService.SetEnabledAsync(true, cancellationToken);
        await _preferencesService.SaveFirstRunAsync(requested ? enabled : false, cancellationToken);
        await RefreshStartupStatusAsync(cancellationToken);
    }

    private async Task WaitForXamlRootAsync(CancellationToken cancellationToken)
    {
        if (Root.XamlRoot is not null) return;
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        RoutedEventHandler? loaded = null;
        loaded = (_, _) =>
        {
            Root.Loaded -= loaded;
            completion.TrySetResult();
        };
        Root.Loaded += loaded;
        using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        await completion.Task;
    }

    public event EventHandler? HideRequested;

    public bool AllowClose { get; set; }

    private void AppWindow_Closing(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (AllowClose) return;
        args.Cancel = true;
        AppWindow.Hide();
        HideRequested?.Invoke(this, EventArgs.Empty);
    }

    private void ActiveNavigation_Click(object sender, RoutedEventArgs e) => ShowPanel("active");
    private void ArchiveNavigation_Click(object sender, RoutedEventArgs e) => ShowPanel("archive");
    private void SettingsNavigation_Click(object sender, RoutedEventArgs e) => ShowPanel("settings");

    private async void Markdown_LinkRequested(object sender, MarkdownLinkRequestedEventArgs e)
    {
        if (_externalLinkLauncher is null) return;
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "打开外部链接？",
            Content = e.Target.AbsoluteUri,
            PrimaryButtonText = "打开",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await _externalLinkLauncher.OpenAsync(e.Target, CancellationToken.None);
    }

    private void ShowPanel(string panel)
    {
        ActivePanel.Visibility = panel == "active" ? Visibility.Visible : Visibility.Collapsed;
        ArchivePanel.Visibility = panel == "archive" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = panel == "settings" ? Visibility.Visible : Visibility.Collapsed;
        if (panel == "archive" && Root.DataContext is MainWindowViewModel viewModel)
        {
            viewModel.SearchArchiveCommand.Execute(null);
        }
    }

    private async void ActiveTasks_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Root.DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.LoadSelectedTaskDataAsync(CancellationToken.None);
        }
    }

    private async void ArchivedTasks_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Root.DataContext is MainWindowViewModel viewModel)
            await viewModel.LoadSelectedArchivedTaskAsync(CancellationToken.None);
    }

    private async void AddLinkedFile_Click(object sender, RoutedEventArgs e) => await PickAndAddFileAsync(managed: false);

    private async void AddManagedFile_Click(object sender, RoutedEventArgs e) => await PickAndAddFileAsync(managed: true);

    private async void RelocateResource_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is not null && Root.DataContext is MainWindowViewModel viewModel)
            await viewModel.RelocateSelectedResourceAsync(file.Path, CancellationToken.None);
    }

    private async void OpenResource_Click(object sender, RoutedEventArgs e)
    {
        if (_resourceLauncher is null || Root.DataContext is not MainWindowViewModel { SelectedResource: { } selected }) return;
        var target = selected.Url?.AbsoluteUri ?? selected.OriginalPath ?? selected.Resource.ManagedRelativePath ?? "不可用";
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = "打开资源？",
            Content = target,
            PrimaryButtonText = "打开",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            await _resourceLauncher.OpenAsync(selected.Resource, CancellationToken.None);
    }

    private async Task PickAndAddFileAsync(bool managed)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is not null && Root.DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.AddSelectedFileAsync(file.Path, managed, CancellationToken.None);
        }
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileSavePicker { SuggestedFileName = $"DeskManager-{DateTimeOffset.Now:yyyyMMdd-HHmm}" };
        picker.FileTypeChoices.Add("DeskManager backup", [".zip"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSaveFileAsync();
        if (file is not null && Root.DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.ExportBackupAsync(file.Path, CancellationToken.None);
        }
    }

    private async void PreviewImport_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".zip");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file = await picker.PickSingleFileAsync();
        if (file is not null && Root.DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.PreviewImportAsync(file.Path, CancellationToken.None);
        }
    }

    private void ProviderApiKeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (Root.DataContext is MainWindowViewModel viewModel && sender is PasswordBox passwordBox)
        {
            viewModel.ProviderApiKey = passwordBox.Password;
        }
    }

    private async void SaveProviderSettings_Click(object sender, RoutedEventArgs e)
    {
        if (Root.DataContext is MainWindowViewModel viewModel)
        {
            await viewModel.SavePlanningSettingsAsync(CancellationToken.None);
            ProviderApiKeyBox.Password = string.Empty;
        }
    }

    private async void ToggleStartup_Click(object sender, RoutedEventArgs e)
    {
        if (_startupService is null) return;
        var current = await _startupService.GetEnabledAsync(CancellationToken.None);
        if (current is null)
        {
            StartupStatusText.Text = "当前开发运行方式没有 MSIX 身份，无法配置登录启动。";
            return;
        }

        await _startupService.SetEnabledAsync(!current.Value, CancellationToken.None);
        await RefreshStartupStatusAsync(CancellationToken.None);
    }

    public async Task RefreshStartupStatusAsync(CancellationToken cancellationToken)
    {
        var enabled = _startupService is null ? null : await _startupService.GetEnabledAsync(cancellationToken);
        StartupStatusText.Text = enabled switch { true => "登录启动：已启用", false => "登录启动：未启用", null => "登录启动：需要 MSIX 安装身份" };
    }
}
