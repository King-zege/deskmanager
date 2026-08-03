using DeskManager.Infrastructure.Persistence;

namespace DeskManager.Infrastructure;

public static class DeskManagerInfrastructure
{
    public static DeskManagerDbContextFactory CreateDefaultContextFactory()
    {
        var dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DeskManager",
            "data");
        Directory.CreateDirectory(dataDirectory);
        return new DeskManagerDbContextFactory(Path.Combine(dataDirectory, "deskmanager.db"));
    }
}
