using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace PolishApp.Api.Features.Claude;

/// <summary>A cached answer of Claude. No user data: the key hashes the exercise, the answer and the prompt version.</summary>
public sealed class ClaudeCacheEntry
{
    public required string Kind { get; init; }

    public required string Key { get; init; }

    /// <summary>The answer as JSON (jsonb).</summary>
    public required string Value { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ClaudeCacheDbContext(DbContextOptions<ClaudeCacheDbContext> options) : DbContext(options)
{
    public DbSet<ClaudeCacheEntry> Entries => Set<ClaudeCacheEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var entry = modelBuilder.Entity<ClaudeCacheEntry>();
        entry.ToTable("claude_cache");
        entry.HasKey(e => new { e.Kind, e.Key });
        entry.Property(e => e.Kind).HasColumnName("kind").HasMaxLength(64);
        entry.Property(e => e.Key).HasColumnName("key").HasMaxLength(64);
        entry.Property(e => e.Value).HasColumnName("value").HasColumnType("jsonb");
        entry.Property(e => e.CreatedAt).HasColumnName("created_at");
    }
}

/// <summary>Claude cache in PostgreSQL, so answers survive restarts and are shared by all instances.</summary>
internal sealed class PostgresClaudeCache(IDbContextFactory<ClaudeCacheDbContext> contexts, TimeProvider clock) : IClaudeCache
{
    public async Task<T?> GetAsync<T>(string kind, string key, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var json = await db.Entries
            .Where(e => e.Kind == kind && e.Key == key)
            .Select(e => e.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return json is null ? default : JsonSerializer.Deserialize<T>(json);
    }

    public async Task SetAsync<T>(string kind, string key, T value, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var json = JsonSerializer.Serialize(value);
        var existing = await db.Entries.FindAsync([kind, key], cancellationToken);
        if (existing is null)
        {
            db.Entries.Add(new ClaudeCacheEntry { Kind = kind, Key = key, Value = json, CreatedAt = clock.GetUtcNow() });
        }
        else
        {
            existing.Value = json;
            existing.CreatedAt = clock.GetUtcNow();
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two requests cached the same answer at once; the first one wins, which is fine for a cache.
        }
    }
}
