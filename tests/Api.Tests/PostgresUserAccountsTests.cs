using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Account;
using PolishApp.Api.Infrastructure.Data;
using Testcontainers.PostgreSql;

namespace PolishApp.Api.Tests;

/// <summary>Starts a real PostgreSQL in Docker (Testcontainers), applies the migrations and uses the account store.</summary>
public sealed class PostgresUserAccountsTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private ServiceProvider? _services;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync(TestContext.Current.CancellationToken);
        var services = new ServiceCollection()
            .AddDbContextFactory<AppDbContext>(o => o.UseNpgsql(_postgres.GetConnectionString()))
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IUserAccounts, PostgresUserAccounts>();
        services.AddDataProtection().PersistKeysToDbContext<AppDbContext>();
        _services = services.BuildServiceProvider();
        await _services.MigrateAppDataAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    private IUserAccounts Accounts => _services!.GetRequiredService<IUserAccounts>();

    [Fact]
    public async Task Finding_or_creating_the_same_user_twice_gives_one_account()
    {
        var token = TestContext.Current.CancellationToken;

        var first = await Accounts.FindOrCreateAsync("google", "sub-1", token);
        var second = await Accounts.FindOrCreateAsync("google", "sub-1", token);
        var other = await Accounts.FindOrCreateAsync("microsoft", "sub-1", token);

        Assert.Equal(first.Id, second.Id);
        Assert.NotEqual(first.Id, other.Id);
        Assert.True(second.LastSignInAt >= first.LastSignInAt);
    }

    [Fact]
    public async Task Parallel_first_sign_ins_create_one_account()
    {
        var token = TestContext.Current.CancellationToken;

        var accounts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Accounts.FindOrCreateAsync("google", "sub-race", token)));

        Assert.Single(accounts.Select(a => a.Id).Distinct());
    }

    [Fact]
    public async Task A_deleted_account_is_gone_and_a_new_sign_in_creates_a_new_one()
    {
        var token = TestContext.Current.CancellationToken;
        var user = await Accounts.FindOrCreateAsync("google", "sub-delete", token);

        Assert.True(await Accounts.DeleteAsync(user.Id, token));
        Assert.False(await Accounts.DeleteAsync(user.Id, token));

        var again = await Accounts.FindOrCreateAsync("google", "sub-delete", token);
        Assert.NotEqual(user.Id, again.Id);
    }

    [Fact]
    public async Task A_login_is_registered_once_even_in_parallel()
    {
        var token = TestContext.Current.CancellationToken;

        var accounts = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(i => Accounts.RegisterAsync("anna", $"hash-{i}", $"code-{i}", $"Anna {i}", token)));

        var registered = Assert.Single(accounts, a => a is not null)!;
        var found = await Accounts.FindByLoginAsync("anna", token);
        Assert.Equal((registered.Id, registered.PasswordHash, registered.DisplayName), (found!.Id, found.PasswordHash, found.DisplayName));
        Assert.Null(await Accounts.FindByLoginAsync("nobody", token));
    }

    [Fact]
    public async Task A_sign_in_with_a_password_is_recorded()
    {
        var token = TestContext.Current.CancellationToken;
        var user = (await Accounts.RegisterAsync("piotr", "hash", "code", "Piotr", token))!;

        await Accounts.RecordSignInAsync(user.Id, token);

        var found = await Accounts.FindByLoginAsync("piotr", token);
        Assert.True(found!.LastSignInAt > user.LastSignInAt);
    }

    [Fact]
    public async Task Credentials_change_once_for_the_same_seen_account()
    {
        var token = TestContext.Current.CancellationToken;
        var seen = (await Accounts.RegisterAsync("ewa", "hash", "code", "Ewa", token))!;
        var stamp = Guid.NewGuid();

        var updated = await Accounts.UpdateCredentialsAsync(seen, "new hash", "new code", stamp, token);
        var late = await Accounts.UpdateCredentialsAsync(seen, "late hash", "late code", Guid.NewGuid(), token);

        Assert.Equal(("new hash", "new code", stamp), (updated!.PasswordHash, updated.RecoveryHash, updated.SecurityStamp));
        Assert.Null(late);
        Assert.Equal("new hash", (await Accounts.FindAsync(seen.Id, token))!.PasswordHash);
    }

    [Fact]
    public async Task An_account_is_current_with_its_own_stamp_only()
    {
        var token = TestContext.Current.CancellationToken;
        var user = (await Accounts.RegisterAsync("ola", "hash", "code", "Ola", token))!;
        var google = await Accounts.FindOrCreateAsync("google", "sub-stamp", token);

        Assert.True(await Accounts.IsCurrentAsync(user.Id, user.SecurityStamp, token));
        Assert.False(await Accounts.IsCurrentAsync(user.Id, Guid.NewGuid(), token));
        Assert.False(await Accounts.IsCurrentAsync(user.Id, null, token));
        Assert.True(await Accounts.IsCurrentAsync(google.Id, null, token));
        Assert.False(await Accounts.IsCurrentAsync(Guid.NewGuid(), null, token));
    }

    [Fact]
    public async Task Data_protection_keys_are_kept_in_the_database()
    {
        var protector = _services!.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");
        var sealedText = protector.Protect("cookie");
        var contexts = _services!.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await contexts.CreateDbContextAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(await db.DataProtectionKeys.ToListAsync(TestContext.Current.CancellationToken));
        Assert.Equal("cookie", protector.Unprotect(sealedText));
    }
}
