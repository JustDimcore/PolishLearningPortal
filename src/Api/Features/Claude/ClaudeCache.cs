using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PolishApp.Api.Features.Claude;

/// <summary>
/// Answers of Claude keyed by what was asked, so the same mistake is analysed once. Not user data:
/// keys hash the exercise, the answer and the prompt version.
/// </summary>
public interface IClaudeCache
{
    Task<T?> GetAsync<T>(string kind, string key, CancellationToken cancellationToken);

    Task SetAsync<T>(string kind, string key, T value, CancellationToken cancellationToken);
}

public static class ClaudeCacheExtensions
{
    /// <summary>Returns the cached answer or asks for it and stores it. Failures are not cached.</summary>
    public static async Task<T> GetOrCreateAsync<T>(
        this IClaudeCache cache,
        string kind,
        string key,
        Func<CancellationToken, Task<T>> create,
        CancellationToken cancellationToken)
        where T : class
    {
        if (await cache.GetAsync<T>(kind, key, cancellationToken) is { } cached)
        {
            return cached;
        }

        var value = await create(cancellationToken);
        await cache.SetAsync(kind, key, value, cancellationToken);
        return value;
    }

    /// <summary>A stable key from the parts of a request: SHA-256 of the parts joined by a separator.</summary>
    public static string Key(params string[] parts) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f', parts))));
}

/// <summary>Process-local cache, used when no database is configured (development without Postgres, tests).</summary>
internal sealed class InMemoryClaudeCache : IClaudeCache
{
    private const int Capacity = 2_000;

    private readonly ConcurrentDictionary<(string Kind, string Key), string> _entries = new();

    public Task<T?> GetAsync<T>(string kind, string key, CancellationToken cancellationToken) =>
        Task.FromResult(_entries.TryGetValue((kind, key), out var json) ? JsonSerializer.Deserialize<T>(json) : default);

    public Task SetAsync<T>(string kind, string key, T value, CancellationToken cancellationToken)
    {
        if (_entries.Count >= Capacity)
        {
            _entries.Clear();
        }

        _entries[(kind, key)] = JsonSerializer.Serialize(value);
        return Task.CompletedTask;
    }
}
