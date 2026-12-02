using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Npgsql;
using PolishApp.Api.Infrastructure.Data;

namespace PolishApp.Api.Features.Account;

/// <summary>
/// A person who signed in at least once. Only the provider's pairwise anonymous id (<c>sub</c>) is stored:
/// no email and no name.
/// </summary>
public sealed class UserAccount
{
    public Guid Id { get; init; }

    public required string Provider { get; init; }

    public required string Subject { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset LastSignInAt { get; set; }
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

    /// <summary>Removes the account. Returns false when there was none.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);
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

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(_users.TryRemove(id, out _));

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(_users.ContainsKey(id));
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

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().Where(u => u.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.Set<UserAccount>().AnyAsync(u => u.Id == id, cancellationToken);
    }
}
