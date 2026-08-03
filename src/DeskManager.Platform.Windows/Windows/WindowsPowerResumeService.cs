using DeskManager.Core.Windows;
using Microsoft.Win32;

namespace DeskManager.Platform.Windows.Windows;

public sealed class WindowsPowerResumeService : IPowerResumeService
{
    private bool _disposed;

    public WindowsPowerResumeService() => SystemEvents.PowerModeChanged += OnPowerModeChanged;

    public event EventHandler? Resumed;

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) Resumed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }
}
