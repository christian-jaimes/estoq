using Estoq.Core.Roles;
using Estoq.UseCases.Auditing;
using Estoq.UseCases.Security;

namespace Estoq.App.Services;

/// <summary>Replaces the database key on the owner's request (docs/technical/encryption.md, Settings > Security).</summary>
public interface IKeyRotationService
{
    /// <summary>Rotates the key. Throws <see cref="PermissionDeniedException"/> for anyone but the owner and <c>KeyRotationException</c> when the database is in use.</summary>
    void Rotate();
}

public sealed class KeyRotationService(IAppDatabase database, ActionGuard guard, IActorProvider actors, IAuditWriter audit) : IKeyRotationService
{
    public void Rotate()
    {
        guard.Require(actors.Current, Permission.SettingsData);
        database.RotateKey();

        // Written after the rotation, so the row lands in the database under the new key. The key itself is never logged.
        audit.Write([new AuditEvent(AuditEvents.DatabaseKeyRotated, "database", "key", null, null, null, actors.Current.UserId, null, DateTime.UtcNow)]);
    }
}
