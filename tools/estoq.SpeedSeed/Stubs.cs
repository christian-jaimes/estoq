using Estoq.Core.Roles;
using Estoq.Infrastructure.Persistence;
using Estoq.UseCases.Security;

namespace Estoq.App.Services;

// Stand-ins for the app types the linked services depend on.
public interface IAppDatabase
{
    EstoqDbContext Open();

    void RotateKey();
}

public interface IActorProvider
{
    Actor Current { get; }
}

public interface IStoreSettingsTable
{
    string Value(string key, string fallback = "");
}

public static class StoreKeys
{
    public const string DefaultLocation = "default_location_code";
}

internal sealed class AppDatabase
{
    public static DateTime Local(DateTime stored) => DateTime.SpecifyKind(stored, DateTimeKind.Utc).ToLocalTime();
}

internal sealed class ToolDatabase(string path, string key) : IAppDatabase
{
    private readonly EstoqDatabase _db = EstoqDatabase.Open(path, key);

    public EstoqDbContext Open() => _db.CreateContext();

    public void RotateKey() => throw new NotSupportedException();
}

internal sealed class ToolActor(Actor actor) : IActorProvider
{
    public Actor Current => actor;
}
