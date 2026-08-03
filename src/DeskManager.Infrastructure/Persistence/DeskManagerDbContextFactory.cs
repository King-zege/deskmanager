using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DeskManager.Infrastructure.Persistence;

public sealed class DeskManagerDbContextFactory
{
    private readonly string _connectionString;

    public DeskManagerDbContextFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            ForeignKeys = true,
            Pooling = false,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
    }

    public DeskManagerDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<DeskManagerDbContext>()
            .UseSqlite(_connectionString)
            .Options;
        return new DeskManagerDbContext(options);
    }
}
