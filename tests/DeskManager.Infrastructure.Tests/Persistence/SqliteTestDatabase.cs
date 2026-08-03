using DeskManager.Infrastructure.Persistence;

namespace DeskManager.Infrastructure.Tests.Persistence;

internal sealed class SqliteTestDatabase : IAsyncDisposable
{
    private readonly string _directoryPath = Path.Combine(Path.GetTempPath(), "DeskManager.Tests", Guid.NewGuid().ToString("N"));

    public SqliteTestDatabase()
    {
        Directory.CreateDirectory(_directoryPath);
        DatabasePath = Path.Combine(_directoryPath, "deskmanager.db");
        ContextFactory = new DeskManagerDbContextFactory(DatabasePath);
    }

    public string DatabasePath { get; }

    public string RootPath => _directoryPath;

    public string LibraryPath
    {
        get
        {
            var path = Path.Combine(_directoryPath, "library");
            Directory.CreateDirectory(path);
            return path;
        }
    }

    public DeskManagerDbContextFactory ContextFactory { get; }

    public async Task InitializeAsync()
    {
        var result = await new DatabaseInitializer(ContextFactory).InitializeAsync(CancellationToken.None);
        Assert.False(result.IsReadOnly);
    }

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(_directoryPath))
        {
            Directory.Delete(_directoryPath, recursive: true);
        }

        return ValueTask.CompletedTask;
    }
}
