using System.Runtime.InteropServices;
using DeskManager.Core.Windows;

namespace DeskManager.Platform.Windows.Windows;

public sealed partial class WindowsIslandWindowController(nint windowHandle) : IIslandWindowController
{
    private const int GwlExStyle = -20;
    private const nint WsExToolWindow = 0x00000080;
    private const nint WsExAppWindow = 0x00040000;
    private const nint WsExNoActivate = 0x08000000;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private readonly IslandInteractionStateMachine _stateMachine = new();
    private readonly object _sync = new();
    private System.Threading.Timer? _timer;
    private bool _manualPause;

    public event EventHandler<IslandStateChanged>? StateChanged;
    public IslandPresentationState State { get { lock (_sync) return _stateMachine.State; } }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var style = NativeMethods.GetWindowLongPtr(windowHandle, GwlExStyle);
        _ = NativeMethods.SetWindowLongPtr(windowHandle, GwlExStyle, (style | WsExToolWindow | WsExNoActivate) & ~WsExAppWindow);
        ApplyState(IslandPresentationState.Collapsed, false);
        _timer = new System.Threading.Timer(Poll, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(50));
        return Task.CompletedTask;
    }

    public Task ExpandFromExplicitInputAsync(CancellationToken cancellationToken) => ChangeAsync(() => _stateMachine.ActivateExpanded(), true, cancellationToken);
    public Task ActivateForInteractionAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ApplyState(State, true);
        return Task.CompletedTask;
    }
    public Task OpenQuickDetailAsync(CancellationToken cancellationToken) => ChangeAsync(() => _stateMachine.OpenQuickDetail(), true, cancellationToken);
    public Task HandleEscapeAsync(CancellationToken cancellationToken) => ChangeAsync(() => _stateMachine.Escape(), false, cancellationToken);

    public Task SetInteractionLockAsync(bool locked, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_sync) _stateMachine.SetInteractionLock(locked);
        return Task.CompletedTask;
    }

    public Task PauseAsync(bool paused, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool changed;
        lock (_sync) { _manualPause = paused; changed = _stateMachine.SetFullscreen(paused); }
        if (changed) Publish(false);
        return Task.CompletedTask;
    }

    public void NotifyPointerEntered() { lock (_sync) _stateMachine.PointerEntered(); }
    public void NotifyPointerLeft() { lock (_sync) _stateMachine.PointerLeft(DateTimeOffset.UtcNow); }

    public ValueTask DisposeAsync()
    {
        _timer?.Dispose();
        _timer = null;
        _ = NativeMethods.ShowWindow(windowHandle, 0);
        return ValueTask.CompletedTask;
    }

    private Task ChangeAsync(Func<bool> change, bool activate, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        bool changed;
        lock (_sync) changed = change();
        if (changed) Publish(activate);
        return Task.CompletedTask;
    }

    private void Poll(object? state)
    {
        bool changed = false;
        lock (_sync)
        {
            if (!_manualPause)
            {
                var fullscreen = IsTrueFullscreenForeground();
                changed = _stateMachine.SetFullscreen(fullscreen);
                if (!fullscreen)
                {
                    if (_stateMachine.State == IslandPresentationState.Collapsed && IsCursorInHotspot())
                        _stateMachine.HotspotEntered(DateTimeOffset.UtcNow);
                    else if (_stateMachine.State is IslandPresentationState.Expanded or IslandPresentationState.QuickDetail)
                    {
                        if (IsCursorInsideSafetyBoundary()) _stateMachine.PointerEntered();
                        else _stateMachine.PointerLeft(DateTimeOffset.UtcNow);
                    }

                    changed |= _stateMachine.Tick(DateTimeOffset.UtcNow);
                }
            }
        }

        if (changed) Publish(false);
    }

    private void Publish(bool activate)
    {
        var state = State;
        ApplyState(state, activate);
        StateChanged?.Invoke(this, new IslandStateChanged(state, activate));
    }

    private void ApplyState(IslandPresentationState state, bool activate)
    {
        if (state == IslandPresentationState.Suspended) { _ = NativeMethods.ShowWindow(windowHandle, 0); return; }
        var dpi = Math.Max(96u, NativeMethods.GetDpiForWindow(windowHandle));
        var scale = dpi / 96d;
        var info = GetPrimaryMonitor();
        var widthLogical = state == IslandPresentationState.Collapsed ? 96 : Math.Min(760, (int)((info.Work.Right - info.Work.Left) / scale * 0.8));
        var heightLogical = state switch
        {
            IslandPresentationState.Collapsed => 6,
            IslandPresentationState.Expanded => Math.Min(280, (int)((info.Work.Bottom - info.Work.Top) / scale * 0.45)),
            _ => Math.Min(520, (int)((info.Work.Bottom - info.Work.Top) / scale * 0.7)),
        };
        var width = (int)Math.Round(Math.Max(state == IslandPresentationState.Collapsed ? 96 : 560, widthLogical) * scale);
        var height = (int)Math.Round(heightLogical * scale);
        var x = info.Monitor.Left + ((info.Monitor.Right - info.Monitor.Left - width) / 2);
        var y = state == IslandPresentationState.Collapsed ? info.Monitor.Top - (int)Math.Round(2 * scale) : info.Work.Top + (int)Math.Round(8 * scale);
        _ = NativeMethods.SetWindowPos(windowHandle, -1, x, y, width, height, SwpShowWindow | (activate ? 0u : SwpNoActivate));
        var radius = state == IslandPresentationState.Collapsed ? height : (int)Math.Round(56 * scale);
        var region = NativeMethods.CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius);
        if (NativeMethods.SetWindowRgn(windowHandle, region, true) == 0) _ = NativeMethods.DeleteObject(region);
        var style = NativeMethods.GetWindowLongPtr(windowHandle, GwlExStyle);
        _ = NativeMethods.SetWindowLongPtr(windowHandle, GwlExStyle, activate ? style & ~WsExNoActivate : style | WsExNoActivate);
        if (activate) _ = NativeMethods.SetForegroundWindow(windowHandle);
    }

    private bool IsCursorInHotspot()
    {
        if (!NativeMethods.GetCursorPos(out var cursor)) return false;
        var info = GetPrimaryMonitor();
        var scale = Math.Max(96u, NativeMethods.GetDpiForWindow(windowHandle)) / 96d;
        var halfWidth = (int)Math.Round(60 * scale);
        var center = info.Monitor.Left + ((info.Monitor.Right - info.Monitor.Left) / 2);
        return cursor.X >= center - halfWidth && cursor.X <= center + halfWidth
            && cursor.Y >= info.Monitor.Top && cursor.Y <= info.Monitor.Top + (int)Math.Round(10 * scale);
    }

    private bool IsCursorInsideSafetyBoundary()
    {
        if (!NativeMethods.GetCursorPos(out var cursor) || !NativeMethods.GetWindowRect(windowHandle, out var rect)) return false;
        var margin = (int)Math.Round(12 * Math.Max(96u, NativeMethods.GetDpiForWindow(windowHandle)) / 96d);
        return cursor.X >= rect.Left - margin && cursor.X <= rect.Right + margin
            && cursor.Y >= rect.Top - margin && cursor.Y <= rect.Bottom + margin;
    }

    private bool IsTrueFullscreenForeground()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == 0 || foreground == windowHandle || foreground == NativeMethods.GetShellWindow()) return false;
        if (NativeMethods.IsZoomed(foreground)) return false;
        if (!NativeMethods.GetWindowRect(foreground, out var rect)) return false;
        var info = MonitorInfo.Create();
        if (!NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromWindow(foreground, 2), ref info)) return false;
        return rect.Left <= info.Monitor.Left && rect.Top <= info.Monitor.Top
            && rect.Right >= info.Monitor.Right && rect.Bottom >= info.Monitor.Bottom;
    }

    private static MonitorInfo GetPrimaryMonitor()
    {
        var info = MonitorInfo.Create();
        _ = NativeMethods.GetMonitorInfo(NativeMethods.MonitorFromPoint(new Point(0, 0), 1), ref info);
        return info;
    }

    [StructLayout(LayoutKind.Sequential)] private readonly record struct Point(int X, int Y);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public uint Size; public Rect Monitor; public Rect Work; public uint Flags;
        public static MonitorInfo Create() => new() { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
    }

    private static partial class NativeMethods
    {
        [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)] internal static partial nint GetWindowLongPtr(nint window, int index);
        [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)] internal static partial nint SetWindowLongPtr(nint window, int index, nint value);
        [LibraryImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
        [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool ShowWindow(nint window, int command);
        [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool SetForegroundWindow(nint window);
        [LibraryImport("user32.dll")] internal static partial uint GetDpiForWindow(nint window);
        [LibraryImport("user32.dll")] internal static partial nint GetForegroundWindow();
        [LibraryImport("user32.dll")] internal static partial nint GetShellWindow();
        [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool IsZoomed(nint window);
        [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool GetCursorPos(out Point point);
        [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool GetWindowRect(nint window, out Rect rect);
        [LibraryImport("user32.dll")] internal static partial nint MonitorFromPoint(Point point, uint flags);
        [LibraryImport("user32.dll")] internal static partial nint MonitorFromWindow(nint window, uint flags);
        [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
        [LibraryImport("gdi32.dll")] internal static partial nint CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);
        [LibraryImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static partial bool DeleteObject(nint value);
        [LibraryImport("user32.dll")] internal static partial int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    }
}
