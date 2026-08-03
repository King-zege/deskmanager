using System.Numerics;
using System.Collections.Specialized;
using DeskManager.App.ViewModels;
using DeskManager.Core.Persistence;
using DeskManager.Core.Windows;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Microsoft.UI.Dispatching;
using Windows.UI.ViewManagement;

namespace DeskManager.App;

public sealed partial class IslandWindow : Window
{
    private IslandViewModel? _viewModel;
    private IIslandWindowController? _controller;
    private bool _animationsEnabled;
    private DispatcherQueueTimer? _holdTimer;
    private Windows.Foundation.Point _reorderOrigin;
    private bool _isReordering;

    public IslandWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.ButtonBackgroundColor = Microsoft.UI.Colors.Transparent;
        var ui = new UISettings();
        _animationsEnabled = ui.AnimationsEnabled;
        var accessibility = new AccessibilitySettings();
        if (ui.AdvancedEffectsEnabled && !accessibility.HighContrast)
            SystemBackdrop = new DesktopAcrylicBackdrop();
        else
            IslandSurface.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 17, 18, 22));
        Activated += (_, _) => Root.Focus(FocusState.Programmatic);
    }

    public void InitializeRuntime(IslandViewModel viewModel, IIslandWindowController controller)
    {
        _viewModel = viewModel;
        _controller = controller;
        Root.DataContext = viewModel;
        controller.StateChanged += Controller_StateChanged;
        UpdateEmptyState();
        viewModel.ActiveTasks.CollectionChanged += ActiveTasks_CollectionChanged;
    }

    public event EventHandler? OpenMainRequested;

    private void Controller_StateChanged(object? sender, IslandStateChanged e) => DispatcherQueue.TryEnqueue(() => ApplyState(e.State));

    private void ApplyState(IslandPresentationState state)
    {
        CollapsedPanel.Visibility = state == IslandPresentationState.Collapsed ? Visibility.Visible : Visibility.Collapsed;
        ExpandedPanel.Visibility = state == IslandPresentationState.Expanded ? Visibility.Visible : Visibility.Collapsed;
        QuickDetailPanel.Visibility = state == IslandPresentationState.QuickDetail ? Visibility.Visible : Visibility.Collapsed;
        AnimateTransition(state == IslandPresentationState.Collapsed);
    }

    private void AnimateTransition(bool collapsing)
    {
        var visual = ElementCompositionPreview.GetElementVisual(IslandSurface);
        var compositor = visual.Compositor;
        var duration = _animationsEnabled ? TimeSpan.FromMilliseconds(collapsing ? 200 : 240) : TimeSpan.FromMilliseconds(100);
        var opacity = compositor.CreateScalarKeyFrameAnimation();
        opacity.InsertKeyFrame(0, 0.72f);
        opacity.InsertKeyFrame(1, 1f);
        opacity.Duration = duration;
        var scale = compositor.CreateVector3KeyFrameAnimation();
        scale.InsertKeyFrame(0, _animationsEnabled ? new Vector3(0.98f, 0.98f, 1) : Vector3.One);
        scale.InsertKeyFrame(1, Vector3.One);
        scale.Duration = duration;
        visual.CenterPoint = new Vector3((float)IslandSurface.ActualWidth / 2, 0, 0);
        visual.StartAnimation(nameof(Visual.Opacity), opacity);
        visual.StartAnimation(nameof(Visual.Scale), scale);
    }

    private void Root_PointerEntered(object sender, PointerRoutedEventArgs e) => _controller?.NotifyPointerEntered();
    private void Root_PointerExited(object sender, PointerRoutedEventArgs e) => _controller?.NotifyPointerLeft();

    private async void Root_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var controller = _controller;
        if (controller?.State == IslandPresentationState.Collapsed)
            await controller.ExpandFromExplicitInputAsync(CancellationToken.None);
        else if (controller is not null)
            await controller.ActivateForInteractionAsync(CancellationToken.None);
    }

    private async void Root_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        var controller = _controller;
        if (controller?.State == IslandPresentationState.Collapsed && e.Cumulative.Translation.Y >= 24)
            await controller.ExpandFromExplicitInputAsync(CancellationToken.None);
    }

    private async void Root_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            if (_controller is not null) await _controller.HandleEscapeAsync(CancellationToken.None);
            e.Handled = true;
        }
        else if ((Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0
                 && e.Key is Windows.System.VirtualKey.Left or Windows.System.VirtualKey.Right)
        {
            if (_viewModel is not null) (e.Key == Windows.System.VirtualKey.Left ? _viewModel.MoveSelectedLeftCommand : _viewModel.MoveSelectedRightCommand).Execute(null);
            e.Handled = true;
        }
    }

    private async void TaskCards_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TaskSummary task && _viewModel is not null) await _viewModel.OpenTaskAsync(task, CancellationToken.None);
    }

    private void TaskCards_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TaskCards.SelectedItem is not null)
            TaskCards.ScrollIntoView(TaskCards.SelectedItem, ScrollIntoViewAlignment.Leading);
    }

    private void ActiveTasks_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => UpdateEmptyState();

    private void UpdateEmptyState() => EmptyState.Visibility = _viewModel?.ActiveTasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    private async void Timeline_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is TimelineNodeDetails node && _viewModel is not null) await _viewModel.CycleNodeStatusAsync(node.Id, CancellationToken.None);
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e) => OpenMainRequested?.Invoke(this, EventArgs.Empty);

    private void TaskCards_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.Pointer.PointerDeviceType != Microsoft.UI.Input.PointerDeviceType.Touch || _viewModel?.SortMode != DeskManager.Core.Domain.SortMode.Custom) return;
        if (FindTask(e.OriginalSource as DependencyObject) is not { } task) return;
        _viewModel.SelectTask(task);
        _reorderOrigin = e.GetCurrentPoint(TaskCards).Position;
        TaskCards.CapturePointer(e.Pointer);
        _holdTimer?.Stop();
        _holdTimer = DispatcherQueue.CreateTimer();
        _holdTimer.Interval = TimeSpan.FromMilliseconds(450);
        _holdTimer.IsRepeating = false;
        _holdTimer.Tick += async (_, _) => await BeginReorderAsync();
        _holdTimer.Start();
    }

    private void DragHandle_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_viewModel?.SortMode != DeskManager.Core.Domain.SortMode.Custom || sender is not FrameworkElement element || element.DataContext is not TaskSummary task) return;
        _viewModel.SelectTask(task);
        _reorderOrigin = e.GetCurrentPoint(TaskCards).Position;
        TaskCards.CapturePointer(e.Pointer);
        _ = BeginReorderAsync();
        e.Handled = true;
    }

    private async Task BeginReorderAsync()
    {
        _isReordering = true;
        ScrollViewer.SetHorizontalScrollMode(TaskCards, ScrollMode.Disabled);
        if (_controller is not null) await _controller.SetInteractionLockAsync(true, CancellationToken.None);
    }

    private void TaskCards_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(TaskCards).Position;
        var delta = point.X - _reorderOrigin.X;
        if (!_isReordering)
        {
            if (Math.Abs(delta) > 8) _holdTimer?.Stop();
            return;
        }

        if (Math.Abs(delta) < 118 || _viewModel is null) return;
        (delta < 0 ? _viewModel.MoveSelectedLeftCommand : _viewModel.MoveSelectedRightCommand).Execute(null);
        _reorderOrigin = point;
    }

    private async void TaskCards_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        _holdTimer?.Stop();
        TaskCards.ReleasePointerCapture(e.Pointer);
        if (!_isReordering) return;
        _isReordering = false;
        ScrollViewer.SetHorizontalScrollMode(TaskCards, ScrollMode.Enabled);
        if (_controller is not null) await _controller.SetInteractionLockAsync(false, CancellationToken.None);
    }

    private TaskSummary? FindTask(DependencyObject? source)
    {
        while (source is not null && source != TaskCards)
        {
            if (source is FrameworkElement { DataContext: TaskSummary task }) return task;
            source = VisualTreeHelper.GetParent(source);
        }

        return null;
    }
}
