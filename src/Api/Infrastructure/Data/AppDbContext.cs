using Azure.Core;
using Azure.Identity;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PolishApp.Api.Infrastructure.Data;

/// <summary>
/// The app's PostgreSQL database. Features keep their entities and mappings next to their code
/// (<see cref="IEntityTypeConfiguration{TEntity}"/> in this assembly); the context only collects them.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>Data Protection keys (sign-in cookies), shared by all instances and kept across restarts.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        modelBuilder.Entity<DataProtectionKey>(key =>
        {
            key.ToTable("data_protection_keys");
            key.Property(k => k.Id).HasColumnName("id");
            key.Property(k => k.FriendlyName).HasColumnName("friendly_name");
            key.Property(k => k.Xml).HasColumnName("xml");
        });
    }
}

internal static class AppDataSetup
{
    public const string Connection = "App";

    /// <summary>True when a database is configured; without one, features keep their data in memory.</summary>
    public static bool HasDatabase(IConfiguration configuration) =>
        configuration.GetConnectionString(Connection) is { Length: > 0 };

    /// <summary>The token audience of Azure Database for PostgreSQL with Microsoft Entra authentication.</summary>
    private const string EntraScope = "https://ossrdbms-aad.database.windows.net/.default";

    public static IServiceCollection AddAppData(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(TimeProvider.System);
        if (configuration.GetConnectionString(Connection) is { Length: > 0 } connectionString)
        {
            var credential = configuration.GetValue<bool>("Database:EntraAuth") ? EntraCredential(configuration) : null;
            services.AddDbContextFactory<AppDbContext>(options => options.UseNpgsql(connectionString, npgsql =>
            {
                if (credential is not null)
                {
                    // No password anywhere: each new connection gets a fresh Entra token as its password.
                    npgsql.ConfigureDataSource(dataSource => dataSource.UsePeriodicPasswordProvider(
                        async (_, cancellationToken) =>
                            (await credential.GetTokenAsync(new TokenRequestContext([EntraScope]), cancellationToken)).Token,
                        successRefreshInterval: TimeSpan.FromMinutes(30),
                        failureRefreshInterval: TimeSpan.FromSeconds(10)));
                }
            }));
            services.AddDataProtection().SetApplicationName("JuzMowie").PersistKeysToDbContext<AppDbContext>();
            services.AddHealthChecks().AddDbContextCheck<AppDbContext>("db", tags: ["ready"]);
        }

        return services;
    }

    /// <summary>
    /// The app's user-assigned managed identity in Azure (AZURE_CLIENT_ID), or the developer's own sign-in
    /// (az login, Visual Studio) when run elsewhere.
    /// </summary>
    private static TokenCredential EntraCredential(IConfiguration configuration) =>
        configuration["AZURE_CLIENT_ID"] is { Length: > 0 } clientId
            ? new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(clientId))
            : new DefaultAzureCredential();

    /// <summary>Applies pending migrations, if a database is configured.</summary>
    public static async Task MigrateAppDataAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        if (services.GetService<IDbContextFactory<AppDbContext>>() is { } factory)
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await db.Database.MigrateAsync(cancellationToken);
        }
    }
}

/// <summary>
/// Lets <c>dotnet ef migrations add</c> build the context without a running database or app configuration.
/// The connection string is never opened while generating migrations.
/// </summary>
internal sealed class AppDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost;Database=design_time").Options);
}
