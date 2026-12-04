using Estoq.UseCases.Security;

namespace Estoq.App.Services;

/// <summary>The signed-in person as the permission checks see them.</summary>
public interface IActorProvider
{
    Actor Current { get; }
}

public sealed class SessionActorProvider(ISessionService session) : IActorProvider
{
    public Actor Current => session.CurrentUser is { } user ? new Actor(user.StaffId, user.Name, user.Role) : Actor.None;
}
