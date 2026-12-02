namespace PolishApp.Api.Features.Claude;

/// <summary>A request to Claude: the system prompt and the user message (sent via stdin).</summary>
public sealed record ClaudePrompt(string System, string User);

/// <summary>
/// The only way the app talks to Claude. The browser never calls Claude: the server runs the local Claude CLI
/// (the user's subscription, no API key). Tests and CI use <see cref="FakeClaudeClient"/>.
/// </summary>
public interface IClaudeClient
{
    /// <summary>Asks for a structured answer validated against the JSON schema of <typeparamref name="T"/>.</summary>
    /// <exception cref="ClaudeException">Claude is unavailable, timed out or returned an invalid answer.</exception>
    Task<T> CompleteAsync<T>(ClaudePrompt prompt, CancellationToken cancellationToken);

    /// <summary>Streams a plain-text answer as it is generated.</summary>
    /// <exception cref="ClaudeException">Claude is unavailable or failed mid-stream.</exception>
    IAsyncEnumerable<string> StreamAsync(ClaudePrompt prompt, CancellationToken cancellationToken);
}

public enum ClaudeFailure
{
    /// <summary>The CLI is missing or not signed in.</summary>
    Unavailable,

    /// <summary>No answer within the configured timeout.</summary>
    Timeout,

    /// <summary>The answer did not match the requested schema.</summary>
    InvalidResponse,

    /// <summary>Claude reported an error.</summary>
    Failed,

    /// <summary>This server does not run Claude (<see cref="ClaudeMode.Offline"/>).</summary>
    Disabled,
}

/// <summary>The client of an offline server: every call fails with <see cref="ClaudeFailure.Disabled"/>.</summary>
internal sealed class DisabledClaudeClient : IClaudeClient
{
    public Task<T> CompleteAsync<T>(ClaudePrompt prompt, CancellationToken cancellationToken) =>
        throw Disabled();

    public IAsyncEnumerable<string> StreamAsync(ClaudePrompt prompt, CancellationToken cancellationToken) =>
        throw Disabled();

    private static ClaudeException Disabled() => new(ClaudeFailure.Disabled, "Claude does not run on this server");
}

public sealed class ClaudeException(ClaudeFailure failure, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public ClaudeFailure Failure { get; } = failure;
}
