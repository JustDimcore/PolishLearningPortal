using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PolishApp.Api.Features.Claude;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> build the context without a running database or app configuration.
/// The connection string is never opened while generating migrations.
/// </summary>
internal sealed class ClaudeCacheDesignTimeFactory : IDesignTimeDbContextFactory<ClaudeCacheDbContext>
{
    public ClaudeCacheDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ClaudeCacheDbContext>().UseNpgsql("Host=localhost;Database=design_time").Options);
}
