using System.IO.Compression;
using System.Net;
using System.Text;
using DeskManager.Core.Domain;
using DeskManager.Core.Resources;
using DeskManager.Infrastructure.Resources;

namespace DeskManager.Infrastructure.Tests.Resources;

public sealed class ResourceSecurityTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "DeskManager.ResourceTests", Guid.NewGuid().ToString("N"));

    public ResourceSecurityTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task ManagedStore_CopiesToGuidPathAndDetectsTampering()
    {
        var source = Path.Combine(_root, "source.txt");
        await File.WriteAllTextAsync(source, "approved content");
        var library = Path.Combine(_root, "library");
        var store = new ManagedFileStore(library);

        var resource = await store.CopyAsync(Guid.NewGuid(), source, "notes.txt", CancellationToken.None);

        Assert.Equal(ResourceKind.ManagedFile, resource.Kind);
        Assert.True(Guid.TryParseExact(resource.ManagedRelativePath!.Split('/')[0], "N", out _));
        Assert.True(await store.VerifyAsync(resource, CancellationToken.None));
        await File.AppendAllTextAsync(Path.Combine(library, resource.ManagedRelativePath.Replace('/', Path.DirectorySeparatorChar)), "changed");
        Assert.False(await store.VerifyAsync(resource, CancellationToken.None));
    }

    [Fact]
    public async Task LocalReader_RequiresApprovalForTheCurrentSessionAndTruncates()
    {
        var path = Path.Combine(_root, "notes.txt");
        await File.WriteAllTextAsync(path, "0123456789");
        var resource = LinkedResource(path);
        var session = new ResourceAuthorizationSession(Guid.NewGuid(), [resource.Id]);
        var reader = new LocalResourceContentReader(_root, session);

        await Assert.ThrowsAsync<DomainRuleException>(() => reader.ReadApprovedAsync(
            new ApprovedResource(Guid.NewGuid(), resource, true, 5), CancellationToken.None));

        var result = await reader.ReadApprovedAsync(
            new ApprovedResource(session.SessionId, resource, true, 5), CancellationToken.None);
        Assert.Equal("01234", result.Content);
        Assert.True(result.IsTruncated);
    }

    [Fact]
    public async Task LocalReader_ExtractsSyntheticDocxWithoutExecutingActiveContent()
    {
        var path = Path.Combine(_root, "document.docx");
        await using (var output = File.Create(path))
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("word/document.xml");
            await using var stream = entry.Open();
            var bytes = Encoding.UTF8.GetBytes("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Hello DOCX</w:t></w:r></w:p></w:body></w:document>");
            await stream.WriteAsync(bytes);
        }

        var resource = LinkedResource(path);
        var session = new ResourceAuthorizationSession(Guid.NewGuid(), [resource.Id]);
        var result = await new LocalResourceContentReader(_root, session).ReadApprovedAsync(
            new ApprovedResource(session.SessionId, resource, true, 100), CancellationToken.None);

        Assert.Equal("Hello DOCX", result.Content);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12::1")]
    public void PublicWebReader_RejectsNonPublicAddressRanges(string value) =>
        Assert.True(PublicWebResourceReader.IsNonPublicAddress(IPAddress.Parse(value)));

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700:4700::1111")]
    public void PublicWebReader_AllowsPublicAddressRanges(string value) =>
        Assert.False(PublicWebResourceReader.IsNonPublicAddress(IPAddress.Parse(value)));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static TaskResource LinkedResource(string path)
    {
        var file = new FileInfo(path);
        var now = DateTimeOffset.UtcNow;
        return new TaskResource(Guid.NewGuid(), Guid.NewGuid(), ResourceKind.LinkedFile, file.Name, null,
            file.FullName, null, file.Extension, file.Length, null, file.LastWriteTimeUtc,
            ResourceAvailability.Available, now, now);
    }
}
