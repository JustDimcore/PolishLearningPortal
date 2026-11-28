using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;

namespace PolishApp.Api.Features.Exercises;

/// <summary>What Claude returns for a mistake (the JSON schema is derived from this record).</summary>
public sealed record MistakeAnalysis(string Summary, string Explanation);

[JsonConverter(typeof(JsonStringEnumConverter<JudgedVerdict>))]
public enum JudgedVerdict
{
    [JsonStringEnumMemberName("correct")] Correct,
    [JsonStringEnumMemberName("almost")] Almost,
    [JsonStringEnumMemberName("wrong")] Wrong,
}

/// <summary>What Claude returns when checking a translation.</summary>
public sealed record TranslationJudgement(JudgedVerdict Verdict, string Corrected, string Explanation);

/// <summary>
/// The parts of exercise checking that need Claude: analysing a mistake, explaining in more detail (streamed),
/// and judging free translations. Answers are cached by exercise, answer and prompt version.
/// </summary>
internal sealed class ExerciseTutor(ExerciseBank bank, IClaudeClient claude, IClaudeCache cache, PromptLibrary prompts)
{
    public async Task<MistakeAnalysisResponse> AnalyzeAsync(string id, IReadOnlyList<string> answers, CancellationToken cancellationToken)
    {
        var key = ClaudeCacheExtensions.Key([prompts.Version(PromptLibrary.MistakeAnalysis), id, .. Normalized(answers)]);
        var analysis = await cache.GetOrCreateAsync(
            PromptLibrary.MistakeAnalysis,
            key,
            ct => claude.CompleteAsync<MistakeAnalysis>(Prompt(PromptLibrary.MistakeAnalysis, id, answers), ct),
            cancellationToken);
        return new MistakeAnalysisResponse(analysis.Summary.Trim(), RichText(analysis.Explanation));
    }

    public IAsyncEnumerable<string> ExplainAsync(string id, IReadOnlyList<string> answers, CancellationToken cancellationToken) =>
        claude.StreamAsync(Prompt(PromptLibrary.ExplainMore, id, answers), cancellationToken);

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
        return new CheckResponse(verdict, [new AnswerCheck(answer, verdict == Verdict.Correct ? answer : expected, verdict)], RichText(judgement.Explanation));
    }

    private ClaudePrompt Prompt(string name, string id, IReadOnlyList<string> answers) =>
        prompts.Render(name, new Dictionary<string, string> { ["exercise"] = bank.Describe(id, answers) });

    private static string[] Normalized(IReadOnlyList<string> answers) => [.. answers.Select(PolishText.Canonical)];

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
    public void Register(FakeClaudeClient fake)
    {
        fake.Respond(_ => new MistakeAnalysis("Fake analysis", "This is a *fake* analysis of the mistake."));
        fake.Respond(_ => new TranslationJudgement(JudgedVerdict.Wrong, "Fake correction.", "This is a *fake* check."));
    }
}
