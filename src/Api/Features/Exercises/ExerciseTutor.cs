using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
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

/// <summary>
/// Checks answers and adds what is known about the particular answer. The bank decides closed formats; a wrong
/// answer gets the bank's general explanation plus details: a typical mistake from the bank, or a stored review by
/// Claude. An answer without details is queued for review. Claude itself runs only where <see cref="ClaudeMode.Live"/>
/// (a local run): it judges unknown translations at once and writes details on "Explain more". On the hosted site
/// (<see cref="ClaudeMode.Offline"/>) the local worker reviews the queue later.
/// </summary>
internal sealed partial class ExerciseTutor(
    ExerciseBank bank,
    IClaudeClient claude,
    IAnswerReviews reviews,
    PromptLibrary prompts,
    IOptions<ClaudeOptions> options,
    ILogger<ExerciseTutor> logger)
{
    private bool Live => options.Value.Mode == ClaudeMode.Live;

    public async Task<CheckResponse> CheckAsync(string id, IReadOnlyList<string> answers, CancellationToken cancellationToken)
    {
        var result = bank.Check(id, answers, out var settled);
        if (!settled)
        {
            return await CheckTranslationAsync(id, answers[0], result, cancellationToken);
        }

        // Only a plain "wrong" lacks details: "almost" names the letters, a typical mistake brings its own.
        if (result.Verdict != Verdict.Wrong || result.Details is not null)
        {
            return result;
        }

        // Garbage in a wrong gap is not worth a review: it is not queued and gets no details.
        var accepted = bank.Accepted(id);
        for (var i = 0; i < result.Answers.Count; i++)
        {
            if (result.Answers[i].Verdict == Verdict.Wrong && !AnswerAttempt.IsAttempt(answers[i], accepted[i]))
            {
                LogNotAnAttempt(id);
                return result;
            }
        }

        var version = bank.Version(id);
        var review = await reviews.FindAsync(id, AnswerReview.KeyOf(answers), cancellationToken);
        if (review?.FreshResult(version) is { } done)
        {
            return result with { Details = RichText(done.Details) };
        }

        await reviews.RequestAsync(id, answers, version, cancellationToken);
        return result with { CanExplain = Live };
    }

    /// <summary>
    /// A translation the bank does not know: a stored review if there is one; garbage is wrong at once; otherwise
    /// Claude judges it now (local run) or later (the site: "pending").
    /// </summary>
    private async Task<CheckResponse> CheckTranslationAsync(string id, string answer, CheckResponse byBank, CancellationToken cancellationToken)
    {
        var version = bank.Version(id);
        var review = await reviews.FindAsync(id, AnswerReview.KeyOf([answer]), cancellationToken);
        if (review?.FreshResult(version) is { Verdict: { } verdict } done)
        {
            return Judged(byBank, answer, verdict, done.Corrected, done.Details);
        }

        var references = bank.References(id);
        if (!AnswerAttempt.IsAttempt(answer, references))
        {
            LogNotAnAttempt(id);
            return byBank;
        }

        if (Live)
        {
            try
            {
                var judgement = await claude.CompleteAsync<TranslationJudgement>(Prompt(PromptLibrary.TranslationCheck, id, [answer]), cancellationToken);
                await reviews.SaveAsync(
                    id,
                    [answer],
                    new ReviewResult(judgement.Verdict, judgement.Corrected, judgement.Explanation, version, prompts.Version(PromptLibrary.TranslationCheck)),
                    cancellationToken);
                return Judged(byBank, answer, judgement.Verdict, judgement.Corrected, judgement.Explanation);
            }
            catch (ClaudeException ex)
            {
                // The answer is not lost: it waits in the queue like on the site.
                LogClaudeFailed(ex, id, ex.Failure);
            }
        }

        await reviews.RequestAsync(id, [answer], version, cancellationToken);
        return byBank with
        {
            Verdict = Verdict.Pending,
            Answers = [new AnswerCheck(answer, references[0], Verdict.Pending, [])],
        };
    }

    private static CheckResponse Judged(CheckResponse byBank, string answer, JudgedVerdict judged, string? corrected, string details)
    {
        var verdict = judged switch
        {
            JudgedVerdict.Correct => Verdict.Correct,
            JudgedVerdict.Almost => Verdict.Almost,
            _ => Verdict.Wrong,
        };
        var expected = verdict == Verdict.Correct || string.IsNullOrWhiteSpace(corrected) ? answer : corrected.Trim();
        return byBank with
        {
            Verdict = verdict,
            Answers = [new AnswerCheck(answer, expected, verdict, [])],
            Details = RichText(details),
        };
    }

    /// <summary>
    /// "Explain more" on a local run: the details of this answer, streamed as Claude writes them and stored as its
    /// review, so the site shows them too once synced. A stored review is replayed instead.
    /// </summary>
    public async IAsyncEnumerable<string> ExplainAsync(
        string id,
        IReadOnlyList<string> answers,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var version = bank.Version(id);
        var review = await reviews.FindAsync(id, AnswerReview.KeyOf(answers), cancellationToken);
        if (review?.FreshResult(version) is { } done)
        {
            yield return done.Details;
            yield break;
        }

        // Stored only after Claude finished: a failed or abandoned stream throws before reaching the store.
        var text = new StringBuilder();
        await foreach (var chunk in claude.StreamAsync(Prompt(PromptLibrary.AnswerDetails, id, answers), cancellationToken))
        {
            text.Append(chunk);
            yield return chunk;
        }

        if (text.Length > 0)
        {
            await reviews.SaveAsync(
                id,
                answers,
                new ReviewResult(null, null, text.ToString().Trim(), version, prompts.Version(PromptLibrary.AnswerDetails)),
                cancellationToken);
        }
    }

    private ClaudePrompt Prompt(string name, string id, IReadOnlyList<string> answers) =>
        prompts.Render(name, new Dictionary<string, string> { ["exercise"] = bank.Describe(id, answers) });

    /// <summary>Claude may use *italic* for Polish words; anything else falls back to plain text.</summary>
    private static IReadOnlyList<InlineSpan> RichText(string text)
    {
        // Details are shown as one paragraph.
        var flat = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var errors = new List<ContentError>();
        var spans = MarkdownContentParser.ParseInline("claude", 0, flat, errors);
        return errors.Count == 0 ? spans : [new InlineSpan(flat, [])];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Answer for {ExerciseId} is not an attempt; marked wrong without review")]
    private partial void LogNotAnAttempt(string exerciseId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude failed to judge a translation for {ExerciseId} ({Failure}); queued instead")]
    private partial void LogClaudeFailed(Exception exception, string exerciseId, ClaudeFailure failure);
}

/// <summary>Canned answers for Claude:UseFake=true (CI, machines without the CLI).</summary>
internal sealed class ExerciseFakeAnswers : IFakeClaudeAnswers
{
    public void Register(FakeClaudeClient fake) =>
        fake.Respond(_ => new TranslationJudgement(JudgedVerdict.Wrong, "Fake correction.", "This is a *fake* check."));
}
