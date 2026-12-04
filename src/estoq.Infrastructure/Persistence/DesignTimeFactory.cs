using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Estoq.Infrastructure.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without a key or a real database.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<EstoqDbContext>
{
    public EstoqDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<EstoqDbContext>().UseSqlite("Data Source=design-time.db").Options);
}
