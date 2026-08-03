using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace DeskManager.Infrastructure.Persistence;

public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<DeskManagerDbContext>
{
    public DeskManagerDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<DeskManagerDbContext>()
            .UseSqlite("Data Source=deskmanager.design.db;Foreign Keys=True;Pooling=False")
            .Options;
        return new DeskManagerDbContext(options);
    }
}
