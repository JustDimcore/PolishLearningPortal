using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Exercises;
using Testcontainers.PostgreSql;

namespace PolishApp.Api.Tests;

/// <summary>Starts a real PostgreSQL in Docker (Testcontainers), applies the migrations and uses the cache.</summary>
public sealed class PostgresClaudeCacheTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private ServiceProvider? _services;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync(TestContext.Current.CancellationToken);
        _services = new ServiceCollection()
            .AddDbContextFactory<ClaudeCacheDbContext>(o => o.UseNpgsql(_postgres.GetConnectionString()))
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IClaudeCache, PostgresClaudeCache>()
            .BuildServiceProvider();
        await _services.MigrateClaudeCacheAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    private IClaudeCache Cache => _services!.GetRequiredService<IClaudeCache>();

    [Fact]
    public async Task Stores_and_reads_answers_as_jsonb()
    {
        var token = TestContext.Current.CancellationToken;

        await Cache.SetAsync("analysis", "k1", new CachedExplanation("Wrong ending: *sklepu*"), token);

        Assert.Equal(new CachedExplanation("Wrong ending: *sklepu*"), await Cache.GetAsync<CachedExplanation>("analysis", "k1", token));
        Assert.Null(await Cache.GetAsync<CachedExplanation>("analysis", "other", token));
        Assert.Null(await Cache.GetAsync<CachedExplanation>("other-kind", "k1", token));
    }

    [Fact]
    public async Task Overwrites_an_existing_entry()
    {
        var token = TestContext.Current.CancellationToken;

        await Cache.SetAsync("analysis", "k2", new CachedExplanation("first"), token);
        await Cache.SetAsync("analysis", "k2", new CachedExplanation("second"), token);

        Assert.Equal("second", (await Cache.GetAsync<CachedExplanation>("analysis", "k2", token))!.Text);
    }

    [Fact]
    public async Task Get_or_create_asks_claude_once_across_cache_instances()
    {
        var token = TestContext.Current.CancellationToken;
        var calls = 0;
        Task<CachedExplanation> Ask(CancellationToken _)
        {
            calls++;
            return Task.FromResult(new CachedExplanation("text"));
        }

        await Cache.GetOrCreateAsync("analysis", "k3", Ask, token);
        // A new cache object over the same database, as after an app restart.
        var restarted = new PostgresClaudeCache(_services!.GetRequiredService<IDbContextFactory<ClaudeCacheDbContext>>(), TimeProvider.System);
        await restarted.GetOrCreateAsync("analysis", "k3", Ask, token);

        Assert.Equal(1, calls);
    }
}
