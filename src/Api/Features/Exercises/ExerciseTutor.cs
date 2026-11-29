using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;

namespace PolishApp.Api.Features.Exercises;

[JsonConverter(typeof(JsonStringEnumConverter<JudgedVerdict>))]
public enum JudgedVerdict
{
    [JsonStringEnumMemberName("correct")] Correct,
    [JsonStringEnumMemberName("almost")] Almost,
    [JsonStringEnumMemberName("wrong")] Wrong,
}

/// <summary>What Claude returns when checking a translation.</summary>
public sealed record TranslationJudgement(JudgedVerdict Verdict, string Corrected, string Explanation);

/// <summary>A finished "explain more" text, kept in the cache.</summary>
public sealed record CachedExplanation(string Text);

/// <summary>
/// The parts of exercise checking that need Claude: explaining on request (streamed) and judging free translations.
/// A wrong answer in a closed format just shows the correct one; Claude is asked only when the learner wants more.
/// Answers are cached by exercise, normalized answer and prompt version, so the same mistake is explained once
/// for everyone and later requests replay the stored text.
/// </summary>
internal sealed class ExerciseTutor(ExerciseBank bank, IClaudeClient claude, IClaudeCache cache, PromptLibrary prompts)
{
    public async IAsyncEnumerable<string> ExplainAsync(
        string id,
        IReadOnlyList<string> answers,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var key = ClaudeCacheExtensions.Key([prompts.Version(PromptLibrary.ExplainMore), id, .. Normalized(answers)]);
        if (await cache.GetAsync<CachedExplanation>(PromptLibrary.ExplainMore, key, cancellationToken) is { } cached)
        {
            yield return cached.Text;
            yield break;
        }

        // Stored only after Claude finished: a failed or abandoned stream throws before reaching the cache.
        var text = new StringBuilder();
        await foreach (var chunk in claude.StreamAsync(Prompt(PromptLibrary.ExplainMore, id, answers), cancellationToken))
        {
            text.Append(chunk);
            yield return chunk;
        }

        if (text.Length > 0)
        {
            await cache.SetAsync(PromptLibrary.ExplainMore, key, new CachedExplanation(text.ToString()), cancellationToken);
        }
    }

    /// <summary>Judges a translation that matched no reference. The verdict replaces the deterministic one.</summary>
    public async Task<CheckResponse> JudgeTranslationAsync(string id, string answer, CancellationToken cancellationToken)
    {
        var key = ClaudeCacheExtensions.Key([prompts.Version(PromptLibrary.TranslationCheck), id, .. Normalized([answer])]);
        var judgement = await cache.GetOrCreateAsync(
            PromptLibrary.TranslationCheck,
            key,
            ct => claude.CompleteAsync<TranslationJudgement>(Prompt(PromptLibrary.TranslationCheck, id, [answer]), ct),
            cancellationToken);

        var verdict = judgement.Verdict switch
        {
            JudgedVerdict.Correct => Verdict.Correct,
            JudgedVerdict.Almost => Verdict.Almost,
            _ => Verdict.Wrong,
        };
        var expected = string.IsNullOrWhiteSpace(judgement.Corrected) ? answer : judgement.Corrected.Trim();
        return new CheckResponse(verdict, [new AnswerCheck(answer, verdict == Verdict.Correct ? answer : expected, verdict, [])], RichText(judgement.Explanation));
    }

    private ClaudePrompt Prompt(string name, string id, IReadOnlyList<string> answers) =>
        prompts.Render(name, new Dictionary<string, string> { ["exercise"] = bank.Describe(id, answers) });

    /// <summary>Same normalization as matching: the same answer typed with another case or final dot shares the cache entry.</summary>
    private static string[] Normalized(IReadOnlyList<string> answers) => [.. answers.Select(PolishText.AnswerKey)];

    /// <summary>Claude may use *italic* for Polish words; anything else falls back to plain text.</summary>
    private static IReadOnlyList<InlineSpan> RichText(string text)
    {
        var errors = new List<ContentError>();
        var spans = MarkdownContentParser.ParseInline("claude", 0, text.Trim(), errors);
        return errors.Count == 0 ? spans : [new InlineSpan(text.Trim(), [])];
    }
}

/// <summary>Canned answers for Claude:UseFake=true (CI, machines without the CLI).</summary>
internal sealed class ExerciseFakeAnswers : IFakeClaudeAnswers
{
    public void Register(FakeClaudeClient fake) =>
        fake.Respond(_ => new TranslationJudgement(JudgedVerdict.Wrong, "Fake correction.", "This is a *fake* check."));
}
