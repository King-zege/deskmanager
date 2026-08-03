using System.IO.Compression;
using System.Xml.Linq;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;
using UglyToad.PdfPig;

namespace DeskManager.Infrastructure.Resources;

public sealed class LocalResourceContentReader(
    string libraryRoot,
    ResourceAuthorizationSession authorizationSession) : IResourceContentReader
{
    private readonly string _libraryRoot = Path.GetFullPath(libraryRoot);

    public async Task<ResourceReadResult> ReadApprovedAsync(
        ApprovedResource approved,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(approved);
        if (!approved.IsApproved
            || !authorizationSession.IsApproved(approved.PlanningSessionId, approved.Resource.Id)
            || approved.MaximumCharacters is < 1 or > 200_000)
        {
            throw new DomainRuleException("ResourceNotApproved", "Resource is not approved for this planning session.");
        }

        if (approved.Resource.Kind == ResourceKind.Url)
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "URL resources require the public web reader.");
        }

        var path = ResolvePath(approved.Resource);
        var file = new FileInfo(path);
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.Directory) || file.LinkTarget is not null)
        {
            throw new FileNotFoundException("Approved resource is no longer an accessible regular file.", path);
        }

        var extension = file.Extension.ToLowerInvariant();
        var content = extension switch
        {
            ".txt" or ".md" or ".markdown" => await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false),
            ".docx" => await ReadDocxAsync(path, cancellationToken).ConfigureAwait(false),
            ".pdf" => await Task.Run(() => ReadPdf(path, cancellationToken), cancellationToken).ConfigureAwait(false),
            _ => null,
        };
        if (content is null)
        {
            return Result(approved, null, false, "Unsupported format; only metadata is available.", file);
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return Result(approved, null, false, "No extractable text was found.", file);
        }

        var truncated = content.Length > approved.MaximumCharacters;
        return Result(
            approved,
            truncated ? content[..approved.MaximumCharacters] : content,
            truncated,
            truncated ? "Content was truncated to the approved request budget." : null,
            file);
    }

    private string ResolvePath(TaskResource resource)
    {
        if (resource.Kind == ResourceKind.LinkedFile && resource.OriginalPath is not null)
        {
            return Path.GetFullPath(resource.OriginalPath);
        }

        if (resource.Kind != ResourceKind.ManagedFile || resource.ManagedRelativePath is null || Path.IsPathRooted(resource.ManagedRelativePath))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Resource path is invalid.");
        }

        var resolved = Path.GetFullPath(Path.Combine(_libraryRoot, resource.ManagedRelativePath));
        var prefix = _libraryRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!resolved.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException(DomainErrorCodes.ValidationFailed, "Managed resource path leaves the library root.");
        }

        return resolved;
    }

    private static async Task<string> ReadDocxAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        var document = archive.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("DOCX document body is missing.");
        await using var body = document.Open();
        var xml = await XDocument.LoadAsync(body, LoadOptions.None, cancellationToken).ConfigureAwait(false);
        XNamespace word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        return string.Join(Environment.NewLine, xml.Descendants(word + "p")
            .Select(paragraph => string.Concat(paragraph.Descendants(word + "t").Select(text => text.Value)))
            .Where(text => !string.IsNullOrWhiteSpace(text)));
    }

    private static string ReadPdf(string path, CancellationToken cancellationToken)
    {
        using var document = PdfDocument.Open(path);
        var pages = new List<string>();
        foreach (var page in document.GetPages())
        {
            cancellationToken.ThrowIfCancellationRequested();
            pages.Add(page.Text);
        }

        return string.Join(Environment.NewLine, pages);
    }

    private static ResourceReadResult Result(
        ApprovedResource approved,
        string? content,
        bool truncated,
        string? warning,
        FileInfo file) => new(
            approved.Resource.Id,
            content,
            truncated,
            warning,
            new Dictionary<string, string>
            {
                ["name"] = approved.Resource.DisplayName,
                ["extension"] = file.Extension,
                ["sizeBytes"] = file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
}
