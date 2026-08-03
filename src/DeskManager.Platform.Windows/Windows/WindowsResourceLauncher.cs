using DeskManager.Core.Domain;
using DeskManager.Core.Resources;
using DeskManager.Core.Windows;

namespace DeskManager.Platform.Windows.Windows;

public sealed class WindowsResourceLauncher(string libraryRoot) : IResourceLauncher
{
    private readonly string _libraryRoot = Path.GetFullPath(libraryRoot);

    public async Task<bool> OpenAsync(TaskResource resource, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resource);
        cancellationToken.ThrowIfCancellationRequested();
        if (resource.Kind == ResourceKind.Url && resource.Url is { IsAbsoluteUri: true } url &&
            (string.Equals(url.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            return await global::Windows.System.Launcher.LaunchUriAsync(url);

        var path = resource.Kind switch
        {
            ResourceKind.LinkedFile => resource.OriginalPath,
            ResourceKind.ManagedFile when resource.ManagedRelativePath is not null => Path.Combine(_libraryRoot, resource.ManagedRelativePath),
            _ => null,
        };
        if (path is null) return false;
        var fullPath = Path.GetFullPath(path);
        if (resource.Kind == ResourceKind.ManagedFile &&
            !fullPath.StartsWith(_libraryRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            return false;
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(fullPath);
        return await global::Windows.System.Launcher.LaunchFileAsync(file);
    }
}
