using DeskManager.Core.Persistence;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;

namespace DeskManager.Core.Windows;

public enum IslandPresentationState { Collapsed = 0, Expanded = 1, QuickDetail = 2, Suspended = 3 }

public sealed class IslandInteractionStateMachine
{
    private DateTimeOffset? _hotspotEnteredAt;
    private DateTimeOffset? _pointerLeftAt;

    public IslandPresentationState State { get; private set; } = IslandPresentationState.Collapsed;
    public bool IsInteractionLocked { get; private set; }

    public void HotspotEntered(DateTimeOffset now)
    {
        if (State == IslandPresentationState.Collapsed) _hotspotEnteredAt ??= now;
        _pointerLeftAt = null;
    }

    public void PointerEntered() => _pointerLeftAt = null;

    public void PointerLeft(DateTimeOffset now)
    {
        if (State is IslandPresentationState.Expanded or IslandPresentationState.QuickDetail) _pointerLeftAt ??= now;
    }

    public bool Tick(DateTimeOffset now)
    {
        var previous = State;
        if (State == IslandPresentationState.Collapsed && _hotspotEnteredAt is { } entered && now - entered >= TimeSpan.FromMilliseconds(250))
        {
            State = IslandPresentationState.Expanded;
            _hotspotEnteredAt = null;
        }
        else if (State is IslandPresentationState.Expanded or IslandPresentationState.QuickDetail
                 && !IsInteractionLocked && _pointerLeftAt is { } left && now - left >= TimeSpan.FromMilliseconds(400))
        {
            State = IslandPresentationState.Collapsed;
            _pointerLeftAt = null;
        }

        return previous != State;
    }

    public bool ActivateExpanded()
    {
        if (State is IslandPresentationState.Suspended) return false;
        var changed = State != IslandPresentationState.Expanded;
        State = IslandPresentationState.Expanded;
        _hotspotEnteredAt = null;
        return changed;
    }

    public bool OpenQuickDetail()
    {
        if (State != IslandPresentationState.Expanded) return false;
        State = IslandPresentationState.QuickDetail;
        return true;
    }

    public bool Escape()
    {
        if (State == IslandPresentationState.QuickDetail) { State = IslandPresentationState.Expanded; return true; }
        if (State == IslandPresentationState.Expanded) { State = IslandPresentationState.Collapsed; return true; }
        return false;
    }

    public bool SetFullscreen(bool fullscreen)
    {
        if (fullscreen && State != IslandPresentationState.Suspended)
        {
            State = IslandPresentationState.Suspended;
            return true;
        }

        if (!fullscreen && State == IslandPresentationState.Suspended)
        {
            State = IslandPresentationState.Collapsed;
            return true;
        }

        return false;
    }

    public void SetInteractionLock(bool locked)
    {
        IsInteractionLocked = locked;
        if (locked) _pointerLeftAt = null;
    }
}

public sealed record IslandStateChanged(IslandPresentationState State, bool ShouldActivate);

public interface IIslandWindowController : IAsyncDisposable
{
    event EventHandler<IslandStateChanged>? StateChanged;
    IslandPresentationState State { get; }
    Task StartAsync(CancellationToken cancellationToken);
    Task ExpandFromExplicitInputAsync(CancellationToken cancellationToken);
    Task ActivateForInteractionAsync(CancellationToken cancellationToken);
    Task OpenQuickDetailAsync(CancellationToken cancellationToken);
    Task HandleEscapeAsync(CancellationToken cancellationToken);
    Task SetInteractionLockAsync(bool locked, CancellationToken cancellationToken);
    Task PauseAsync(bool paused, CancellationToken cancellationToken);
    void NotifyPointerEntered();
    void NotifyPointerLeft();
}

public interface ITaskDetailsQuery
{
    Task<TaskDetails?> GetAsync(Guid taskId, CancellationToken cancellationToken);
}

public interface IStartupService
{
    Task<bool?> GetEnabledAsync(CancellationToken cancellationToken);
    Task<bool> SetEnabledAsync(bool enabled, CancellationToken cancellationToken);
}

public sealed record AppPreferences(bool FirstRunCompleted, bool? StartupEnabled, bool IslandPaused, SortMode SortMode, IReadOnlyList<TimeSpan> DefaultReminderOffsets);

public interface IAppPreferencesService
{
    Task<AppPreferences> LoadAsync(CancellationToken cancellationToken);
    Task SaveFirstRunAsync(bool? startupEnabled, CancellationToken cancellationToken);
    Task SetIslandPausedAsync(bool paused, CancellationToken cancellationToken);
    Task SetSortModeAsync(SortMode sortMode, CancellationToken cancellationToken);
    Task SetDefaultReminderOffsetsAsync(IReadOnlyList<TimeSpan> offsets, CancellationToken cancellationToken);
}

public interface IPowerResumeService : IDisposable
{
    event EventHandler? Resumed;
}

public interface IDiagnosticEventSink
{
    void RecordStartupStage(string stage);
    void RecordStartupFailure(Exception exception);
}

public interface IExternalLinkLauncher
{
    Task<bool> OpenAsync(Uri target, CancellationToken cancellationToken);
}

public interface IResourceLauncher
{
    Task<bool> OpenAsync(TaskResource resource, CancellationToken cancellationToken);
}

public interface ITrayService : IDisposable
{
    event EventHandler? OpenRequested;
    event EventHandler? ToggleIslandRequested;
    event EventHandler? ExitRequested;
    void Show();
}
