using DeskManager.Core.Windows;

namespace DeskManager.Platform.Windows.Windows;

public sealed class WindowsExternalLinkLauncher : IExternalLinkLauncher
{
    public async Task<bool> OpenAsync(Uri target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(target);
        cancellationToken.ThrowIfCancellationRequested();
        if (!target.IsAbsoluteUri ||
            (!string.Equals(target.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(target.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            return false;
        return await global::Windows.System.Launcher.LaunchUriAsync(target);
    }
}
