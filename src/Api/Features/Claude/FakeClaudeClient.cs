using System.Runtime.CompilerServices;

namespace PolishApp.Api.Features.Claude;

/// <summary>Registers a feature's canned answers on the fake client (Claude:UseFake=true).</summary>
public interface IFakeClaudeAnswers
{
    void Register(FakeClaudeClient fake);
}

/// <summary>
/// Stand-in for the CLI in tests and CI. Answers come from <see cref="Respond"/>, which features register
/// per answer type; streaming yields <see cref="StreamText"/> word by word.
/// </summary>
public sealed class FakeClaudeClient : IClaudeClient
{
    private readonly Dictionary<Type, Func<ClaudePrompt, object>> _responders = [];

    /// <summary>Prompts received, newest last; tests assert on them.</summary>
    public List<ClaudePrompt> Prompts { get; } = [];

    public string StreamText { get; set; } = "Fake streamed explanation.";

    /// <summary>When set, every call fails with this failure.</summary>
    public ClaudeFailure? FailWith { get; set; }

    public FakeClaudeClient Respond<T>(Func<ClaudePrompt, T> responder)
        where T : notnull
    {
        _responders[typeof(T)] = prompt => responder(prompt);
        return this;
    }

    public Task<T> CompleteAsync<T>(ClaudePrompt prompt, CancellationToken cancellationToken)
    {
        Prompts.Add(prompt);
        ThrowIfFailing();
        return _responders.TryGetValue(typeof(T), out var responder)
            ? Task.FromResult((T)responder(prompt))
            : throw new ClaudeException(ClaudeFailure.Failed, $"No fake answer registered for {typeof(T).Name}");
    }

    public async IAsyncEnumerable<string> StreamAsync(ClaudePrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Prompts.Add(prompt);
        ThrowIfFailing();
        foreach (var word in StreamText.Split(' '))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return word + " ";
        }
    }

    private void ThrowIfFailing()
    {
        if (FailWith is { } failure)
        {
            throw new ClaudeException(failure, $"Fake failure: {failure}");
        }
    }
}
