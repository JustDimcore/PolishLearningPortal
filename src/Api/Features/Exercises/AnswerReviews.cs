using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Infrastructure.Data;

namespace PolishApp.Api.Features.Exercises;

[JsonConverter(typeof(JsonStringEnumConverter<ReviewStatus>))]
public enum ReviewStatus
{
    /// <summary>Waiting for Claude: the local worker (or "Explain more" on a local run) will review it.</summary>
    [JsonStringEnumMemberName("pending")] Pending,

    [JsonStringEnumMemberName("done")] Done,
}

/// <summary>What Claude wrote about one answer.</summary>
/// <param name="Verdict">For translations only: Claude's verdict. Closed formats are judged by the bank.</param>
/// <param name="Corrected">For translations only: the learner's answer corrected.</param>
/// <param name="Details">The answer-specific explanation, shown after the bank's general one.</param>
/// <param name="ExerciseVersion">The exercise the review was written for; a changed exercise needs a new review.</param>
/// <param name="PromptVersion">The prompt that produced it, so reviews from an older prompt can be refreshed.</param>
public sealed record ReviewResult(JudgedVerdict? Verdict, string? Corrected, string Details, string ExerciseVersion, string PromptVersion);

/// <summary>
/// One answer to one exercise, as reviewed by Claude or waiting for it. Not user data: learners giving the same
/// answer share the review, and <see cref="Requests"/> only counts how often it was asked for.
/// </summary>
public sealed record AnswerReview(
    string ExerciseId,
    string AnswerKey,
    IReadOnlyList<string> Answers,
    ReviewStatus Status,
    int Requests,
    ReviewResult? Result)
{
    /// <summary>A finished review written for this version of the exercise.</summary>
    public ReviewResult? FreshResult(string exerciseVersion) =>
        Status == ReviewStatus.Done && Result?.ExerciseVersion == exerciseVersion ? Result : null;

    /// <summary>
    /// The key answers are reviewed under: each answer normalized like for matching (case, spaces, commas and a final
    /// dot ignored), so the same answer typed differently shares one review.
    /// </summary>
    public static string KeyOf(IReadOnlyList<string> answers) => string.Join('\u001f', answers.Select(PolishText.AnswerKey));
}

/// <summary>Reviews of learners' answers: read by the check, filled by Claude where it runs (locally).</summary>
public interface IAnswerReviews
{
    Task<AnswerReview?> FindAsync(string exerciseId, string answerKey, CancellationToken cancellationToken);

    /// <summary>
    /// Asks for a review: queues the answer, or counts one more request for an answer already queued.
    /// A review written for another version of the exercise goes back to the queue.
    /// </summary>
    Task RequestAsync(string exerciseId, IReadOnlyList<string> answers, string exerciseVersion, CancellationToken cancellationToken);

    /// <summary>Stores a finished review, replacing a queued or outdated one.</summary>
    Task SaveAsync(string exerciseId, IReadOnlyList<string> answers, ReviewResult result, CancellationToken cancellationToken);
}

/// <summary>Process-local reviews, used when no database is configured (development without Postgres, tests).</summary>
internal sealed class InMemoryAnswerReviews : IAnswerReviews
{
    private readonly ConcurrentDictionary<(string ExerciseId, string AnswerKey), AnswerReview> _reviews = new();

    public Task<AnswerReview?> FindAsync(string exerciseId, string answerKey, CancellationToken cancellationToken) =>
        Task.FromResult(_reviews.GetValueOrDefault((exerciseId, answerKey)));

    public Task RequestAsync(string exerciseId, IReadOnlyList<string> answers, string exerciseVersion, CancellationToken cancellationToken)
    {
        _reviews.AddOrUpdate(
            (exerciseId, AnswerReview.KeyOf(answers)),
            key => new AnswerReview(key.ExerciseId, key.AnswerKey, answers, ReviewStatus.Pending, 1, null),
            (_, existing) => existing with
            {
                Requests = existing.Requests + 1,
                Status = existing.FreshResult(exerciseVersion) is null ? ReviewStatus.Pending : existing.Status,
            });
        return Task.CompletedTask;
    }

    public Task SaveAsync(string exerciseId, IReadOnlyList<string> answers, ReviewResult result, CancellationToken cancellationToken)
    {
        _reviews.AddOrUpdate(
            (exerciseId, AnswerReview.KeyOf(answers)),
            key => new AnswerReview(key.ExerciseId, key.AnswerKey, answers, ReviewStatus.Done, 0, result),
            (_, existing) => existing with { Status = ReviewStatus.Done, Result = result });
        return Task.CompletedTask;
    }
}

/// <summary>A row of <c>answer_reviews</c>.</summary>
public sealed class AnswerReviewEntry
{
    public required string ExerciseId { get; init; }

    public required string AnswerKey { get; init; }

    /// <summary>The answers as first given (the key is normalized), for the prompt.</summary>
    public required List<string> Answers { get; set; }

    public ReviewStatus Status { get; set; }

    public int Requests { get; set; }

    public JudgedVerdict? Verdict { get; set; }

    public string? Corrected { get; set; }

    public string? Details { get; set; }

    public string? ExerciseVersion { get; set; }

    public string? PromptVersion { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    internal AnswerReview ToReview() => new(
        ExerciseId,
        AnswerKey,
        Answers,
        Status,
        Requests,
        Details is null ? null : new ReviewResult(Verdict, Corrected, Details, ExerciseVersion ?? "", PromptVersion ?? ""));

    internal void Apply(ReviewResult result, DateTimeOffset now)
    {
        Status = ReviewStatus.Done;
        Verdict = result.Verdict;
        Corrected = result.Corrected;
        Details = result.Details;
        ExerciseVersion = result.ExerciseVersion;
        PromptVersion = result.PromptVersion;
        ReviewedAt = now;
    }
}

internal sealed class AnswerReviewEntryConfiguration : IEntityTypeConfiguration<AnswerReviewEntry>
{
    public void Configure(EntityTypeBuilder<AnswerReviewEntry> entry)
    {
        entry.ToTable("answer_reviews");
        entry.HasKey(e => new { e.ExerciseId, e.AnswerKey });
        entry.Property(e => e.ExerciseId).HasColumnName("exercise_id").HasMaxLength(64);
        entry.Property(e => e.AnswerKey).HasColumnName("answer_key");
        entry.Property(e => e.Answers).HasColumnName("answers");
        entry.Property(e => e.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        entry.Property(e => e.Requests).HasColumnName("requests");
        entry.Property(e => e.Verdict).HasColumnName("verdict").HasConversion<string>().HasMaxLength(16);
        entry.Property(e => e.Corrected).HasColumnName("corrected");
        entry.Property(e => e.Details).HasColumnName("details");
        entry.Property(e => e.ExerciseVersion).HasColumnName("exercise_version").HasMaxLength(16);
        entry.Property(e => e.PromptVersion).HasColumnName("prompt_version").HasMaxLength(16);
        entry.Property(e => e.CreatedAt).HasColumnName("created_at");
        entry.Property(e => e.ReviewedAt).HasColumnName("reviewed_at");

        // The worker takes the most requested pending answers first.
        entry.HasIndex(e => new { e.Status, e.Requests });
    }
}

/// <summary>Reviews in PostgreSQL: they survive restarts and are shared by all instances.</summary>
internal sealed class PostgresAnswerReviews(IDbContextFactory<AppDbContext> contexts, TimeProvider clock) : IAnswerReviews
{
    public async Task<AnswerReview?> FindAsync(string exerciseId, string answerKey, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var entry = await db.Set<AnswerReviewEntry>()
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.ExerciseId == exerciseId && e.AnswerKey == answerKey, cancellationToken);
        return entry?.ToReview();
    }

    public Task RequestAsync(string exerciseId, IReadOnlyList<string> answers, string exerciseVersion, CancellationToken cancellationToken) =>
        UpsertAsync(exerciseId, answers, entry =>
        {
            entry.Requests++;
            if (entry.ToReview().FreshResult(exerciseVersion) is null)
            {
                entry.Status = ReviewStatus.Pending;
            }
        }, cancellationToken);

    public Task SaveAsync(string exerciseId, IReadOnlyList<string> answers, ReviewResult result, CancellationToken cancellationToken) =>
        UpsertAsync(exerciseId, answers, entry => entry.Apply(result, clock.GetUtcNow()), cancellationToken);

    private async Task UpsertAsync(string exerciseId, IReadOnlyList<string> answers, Action<AnswerReviewEntry> change, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var key = AnswerReview.KeyOf(answers);
        var entry = await db.Set<AnswerReviewEntry>().FindAsync([exerciseId, key], cancellationToken);
        if (entry is null)
        {
            entry = new AnswerReviewEntry
            {
                ExerciseId = exerciseId,
                AnswerKey = key,
                Answers = [.. answers],
                Status = ReviewStatus.Pending,
                CreatedAt = clock.GetUtcNow(),
            };
            db.Add(entry);
        }

        change(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two requests added the same answer at once; the first one wins. A lost request count is fine:
            // it only orders the queue.
        }
    }
}
