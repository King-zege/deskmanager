using DeskManager.Core.Windows;
using Windows.ApplicationModel;

namespace DeskManager.Platform.Windows.Windows;

public sealed class WindowsStartupService(string taskId = "DeskManagerStartup") : IStartupService
{
    public async Task<bool?> GetEnabledAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var task = await StartupTask.GetAsync(taskId);
            return task.State == StartupTaskState.Enabled;
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    public async Task<bool> SetEnabledAsync(bool enabled, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var task = await StartupTask.GetAsync(taskId);
            if (!enabled)
            {
                task.Disable();
                return false;
            }

            return await task.RequestEnableAsync() == StartupTaskState.Enabled;
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
