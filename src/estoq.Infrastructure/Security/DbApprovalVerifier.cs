using Estoq.UseCases.Security;
using Estoq.Core.Roles;
using Estoq.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Estoq.Infrastructure.Security;

/// <summary>Resolves an approval code to an active manager or owner in the users table. The code itself is never stored or logged here.</summary>
public sealed class DbApprovalVerifier(Func<EstoqDbContext> openContext) : IApprovalVerifier
{
    public Approver? Verify(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return null;
        }

        using var context = openContext();
        var key = code.Trim();
        var user = context.Users.AsNoTracking().FirstOrDefault(u => u.UserCode == key && u.IsActive);
        if (user is null || !Enum.TryParse<UserRole>(user.Role, out var role) || role == UserRole.Cashier)
        {
            return null;
        }

        return new Approver(user.UserId, user.FullName, role);
    }
}
