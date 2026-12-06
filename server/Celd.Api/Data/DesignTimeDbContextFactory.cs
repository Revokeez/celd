using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Celd.Api.Data;

/// <summary>
/// Used only by the `dotnet ef` tools to build the model when adding migrations or generating SQL.
/// `dotnet ef migrations add` never opens this connection; `dotnet ef database update` would, so pass
/// the real one with `--connection` (never commit it).
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CeldDbContext>
{
    public CeldDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<CeldDbContext>()
            .UseNpgsql("Host=localhost;Database=celd_design_time")
            .Options);
}
