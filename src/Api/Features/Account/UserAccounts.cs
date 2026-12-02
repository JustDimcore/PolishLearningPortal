using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;
using PolishApp.Api.Infrastructure.Data;

namespace PolishApp.Api.Features.Account;

/// <summary>
/// A person who signed in at least once. For Google and Microsoft only the provider's anonymous id (<c>sub</c>)
/// is stored; for a login and password — the login, the display name and the hashes of the password and of the
/// recovery code. No email either way.
/// </summary>
public sealed class UserAccount
{
    public Guid Id { get; init; }

    public required string Provider { get; init; }

    /// <summary>The provider's user id; the normalized login for <see cref="AccountEndpoints.PasswordProvider"/>.</summary>
    public required string Subject { get; init; }

    /// <summary>Set for accounts with a password only.</summary>
    public string? PasswordHash { get; init; }

    /// <summary>Hash of the one-time code that replaces a forgotten password. Set for accounts with a password only.</summary>
    public string? RecoveryHash { get; init; }

    /// <summary>
    /// Changes with the password. A cookie carries it, so the cookies issued before the change stop working.
    /// Set for accounts with a password only.
    /// </summary>
    public Guid? SecurityStamp { get; init; }

    /// <summary>Set for accounts with a password only: a provider's name comes with its token and is never stored.</summary>
    public string? DisplayName { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset LastSignInAt { get; set; }

    internal static UserAccount WithPassword(
        string normalizedLogin, string passwordHash, string recoveryHash, string displayName, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Provider = AccountEndpoints.PasswordProvider,
        Subject = normalizedLogin,
        PasswordHash = passwordHash,
        RecoveryHash = recoveryHash,
        SecurityStamp = Guid.NewGuid(),
        DisplayName = displayName,
        CreatedAt = now,
        LastSignInAt = now,
    };
}

internal sealed class UserAccountConfiguration : IEntityTypeConfiguration<UserAccount>
{
    public void Configure(EntityTypeBuilder<UserAccount> user)
    {
        user.ToTable("users");
        user.HasKey(u => u.Id);
        user.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        user.Property(u => u.Provider).HasColumnName("provider").HasMaxLength(32);
        user.Property(u => u.Subject).HasColumnName("subject").HasMaxLength(256);
        user.Property(u => u.PasswordHash).HasColumnName("password_hash").HasMaxLength(256);
        user.Property(u => u.RecoveryHash).HasColumnName("recovery_hash").HasMaxLength(64);
        user.Property(u => u.SecurityStamp).HasColumnName("security_stamp");
        user.Property(u => u.DisplayName).HasColumnName("display_name").HasMaxLength(Credentials.MaxNameLength);
        user.Property(u => u.CreatedAt).HasColumnName("created_at");
        user.Property(u => u.LastSignInAt).HasColumnName("last_sign_in_at");
        user.HasIndex(u => new { u.Provider, u.Subject }).IsUnique();
    }
}

/// <summary>Accounts of signed-in users.</summary>
public interface IUserAccounts
{
    /// <summary>The account of a provider's user, created on first sign-in; records the sign-in time.</summary>
    Task<UserAccount> FindOrCreateAsync(string provider, string subject, CancellationToken cancellationToken);

    /// <summary>Creates an account with a password, or returns null when the login is taken.</summary>
    Task<UserAccount?> RegisterAsync(
        string normalizedLogin, string passwordHash, string recoveryHash, string displayName, CancellationToken cancellationToken);

    Task<UserAccount?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The account with this login, or null.</summary>
    Task<UserAccount?> FindByLoginAsync(string normalizedLogin, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces the hashes and the stamp of an account with a password. Returns null when the account is gone or its stamp
    /// is no longer the one of <paramref name="seen"/>: the password was changed meanwhile.
    /// </summary>
    Task<UserAccount?> UpdateCredentialsAsync(
        UserAccount seen, string passwordHash, string recoveryHash, Guid securityStamp, CancellationToken cancellationToken);

    /// <summary>Records the time of a sign-in.</summary>
    Task RecordSignInAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Removes the account. Returns false when there was none.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Whether the account exists and its stamp is still this one.</summary>
    Task<bool> IsCurrentAsync(Guid id, Guid? securityStamp, CancellationToken cancellationToken);
}

/// <summary>Process-local accounts, used when no database is configured (development without Postgres, tests).</summary>
internal sealed class InMemoryUserAccounts(TimeProvider clock) : IUserAccounts
{
    private readonly ConcurrentDictionary<Guid, UserAccount> _users = new();
    private readonly Lock _gate = new();

    public Task<UserAccount> FindOrCreateAsync(string provider, string subject, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            var user = _users.Values.FirstOrDefault(u => u.Provider == provider && u.Subject == subject);
            if (user is null)
            {
                user = new UserAccount { Id = Guid.NewGuid(), Provider = provider, Subject = subject, CreatedAt = now, LastSignInAt = now };
                _users[user.Id] = user;
            }
            else
            {
                user.LastSignInAt = now;
            }

            return Task.FromResult(user);
        }
    }

    public Task<UserAccount?> RegisterAsync(
        string normalizedLogin, string passwordHash, string recoveryHash, string displayName, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (FindByLogin(normalizedLogin) is not null)
            {
                return Task.FromResult<UserAccount?>(null);
            }

            var user = UserAccount.WithPassword(normalizedLogin, passwordHash, recoveryHash, displayName, clock.GetUtcNow());
            _users[user.Id] = user;
            return Task.FromResult<UserAccount?>(user);
        }
    }

    public Task<UserAccount?> FindByLoginAsync(string normalizedLogin, CancellationToken cancellationToken) =>
        Task.FromResult(FindByLogin(normalizedLogin));

    public Task<UserAccount?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(_users.GetValueOrDefault(id));

    public Task<UserAccount?> UpdateCredentialsAsync(
        UserAccount seen, string passwordHash, string recoveryHash, Guid securityStamp, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (!_users.TryGetValue(seen.Id, out var user) || user.SecurityStamp != seen.SecurityStamp)
            {
                return Task.FromResult<UserAccount?>(null);
            }

            // A new object: the caller's copy must not change under it.
            var updated = new UserAccount
            {
                Id = user.Id,
                Provider = user.Provider,
                Subject = user.Subject,
                PasswordHash = passwordHash,
                RecoveryHash = recoveryHash,
                SecurityStamp = securityStamp,
                DisplayName = user.DisplayName,
                CreatedAt = user.CreatedAt,
                LastSignInAt = user.LastSignInAt,
            };
            _users[user.Id] = updated;
            return Task.FromResult<UserAccount?>(updated);
        }
    }

    public Task RecordSignInAsync(Guid id, CancellationToken cancellationToken)
    {
        if (_users.TryGetValue(id, out var user))
        {
            user.LastSignInAt = clock.GetUtcNow();
        }

        return Task.CompletedTask;
    }

    private UserAccount? FindByLogin(string normalizedLogin) =>
        _users.Values.FirstOrDefault(u => u.Provider == AccountEndpoints.PasswordProvider && u.Subject == normalizedLogin);

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(_users.TryRemove(id, out _));

    public Task<bool> IsCurrentAsync(Guid id, Guid? securityStamp, CancellationToken cancellationToken) =>
        Task.FromResult(_users.TryGetValue(id, out var user) && user.SecurityStamp == securityStamp);
}

/// <summary>Accounts in PostgreSQL.</summary>
internal sealed class PostgresUserAccounts(IDbContextFactory<AppDbContext> contexts, TimeProvider clock) : IUserAccounts
{
    public async Task<UserAccount> FindOrCreateAsync(string provider, string subject, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var users = db.Set<UserAccount>();
        var user = await users.FirstOrDefaultAsync(u => u.Provider == provider && u.Subject == subject, cancellationToken);
        if (user is not null)
        {
            user.LastSignInAt = now;
            await db.SaveChangesAsync(cancellationToken);
            return user;
        }

        user = new UserAccount { Id = Guid.NewGuid(), Provider = provider, Subject = subject, CreatedAt = now, LastSignInAt = now };
        users.Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return user;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel first sign-in created the account between our read and write.
            await using var retry = await contexts.CreateDbContextAsync(cancellationToken);
            return await retry.Set<UserAccount>().AsNoTracking().SingleAsync(u => u.Provider == provider && u.Subject == subject, cancellationToken);
        }
    }

    public async Task<UserAccount?> RegisterAsync(
        string normalizedLogin, string passwordHash, string recoveryHash, string displayName, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var user = UserAccount.WithPassword(normalizedLogin, passwordHash, recoveryHash, displayName, clock.GetUtcNow());
        db.Set<UserAccount>().Add(user);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return user;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
    }

    public async Task<UserAccount?> FindByLoginAsync(string normalizedLogin, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().AsNoTracking().SingleOrDefaultAsync(
            u => u.Provider == AccountEndpoints.PasswordProvider && u.Subject == normalizedLogin, cancellationToken);
    }

    public async Task<UserAccount?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<UserAccount?> UpdateCredentialsAsync(
        UserAccount seen, string passwordHash, string recoveryHash, Guid securityStamp, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var id = seen.Id;
        var seenStamp = seen.SecurityStamp;
        var updated = await db.Set<UserAccount>().Where(u => u.Id == id && u.SecurityStamp == seenStamp).ExecuteUpdateAsync(
            update => update
                .SetProperty(u => u.PasswordHash, passwordHash)
                .SetProperty(u => u.RecoveryHash, recoveryHash)
                .SetProperty(u => u.SecurityStamp, securityStamp),
            cancellationToken);
        return updated == 0 ? null : await FindAsync(id, cancellationToken);
    }

    public async Task RecordSignInAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        await db.Set<UserAccount>().Where(u => u.Id == id)
            .ExecuteUpdateAsync(update => update.SetProperty(u => u.LastSignInAt, now), cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().Where(u => u.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task<bool> IsCurrentAsync(Guid id, Guid? securityStamp, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().AnyAsync(u => u.Id == id && u.SecurityStamp == securityStamp, cancellationToken);
    }
}
