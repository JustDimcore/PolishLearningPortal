using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Exercises;
using PolishApp.Api.Infrastructure.Data;
using Testcontainers.PostgreSql;

namespace PolishApp.Api.Tests;

/// <summary>Starts a real PostgreSQL in Docker (Testcontainers), applies the migrations and uses the review store.</summary>
public sealed class PostgresAnswerReviewsTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private ServiceProvider? _services;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync(TestContext.Current.CancellationToken);
        _services = new ServiceCollection()
            .AddDbContextFactory<AppDbContext>(o => o.UseNpgsql(_postgres.GetConnectionString()))
            .AddSingleton(TimeProvider.System)
            .AddSingleton<IAnswerReviews, PostgresAnswerReviews>()
            .BuildServiceProvider();
        await _services.MigrateAppDataAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_services is not null)
        {
            await _services.DisposeAsync();
        }

        await _postgres.DisposeAsync();
    }

    private IAnswerReviews Reviews => _services!.GetRequiredService<IAnswerReviews>();

    [Fact]
    public async Task Requests_queue_an_answer_once_and_count_repeats()
    {
        var token = TestContext.Current.CancellationToken;

        await Reviews.RequestAsync("ex", ["Sklepem"], "v1", token);
        await Reviews.RequestAsync("ex", [" sklepem. "], "v1", token);

        var review = await Reviews.FindAsync("ex", AnswerReview.KeyOf(["sklepem"]), token);
        Assert.Equal((ReviewStatus.Pending, 2, null), (review!.Status, review.Requests, review.Result));
        Assert.Equal(["Sklepem"], review.Answers);
    }

    [Fact]
    public async Task A_saved_review_is_found_across_store_instances()
    {
        var token = TestContext.Current.CancellationToken;
        var result = new ReviewResult(JudgedVerdict.Almost, "Nie mam mleka.", "Genitive after *nie*.", "v1", "p1");

        await Reviews.RequestAsync("tr", ["Nie mam mleko"], "v1", token);
        await Reviews.SaveAsync("tr", ["Nie mam mleko"], result, token);
        // A new store over the same database, as after an app restart.
        var restarted = new PostgresAnswerReviews(_services!.GetRequiredService<IDbContextFactory<AppDbContext>>(), TimeProvider.System);
        var review = await restarted.FindAsync("tr", AnswerReview.KeyOf(["nie mam mleko"]), token);

        Assert.Equal(ReviewStatus.Done, review!.Status);
        Assert.Equal(result, review.FreshResult("v1"));
        Assert.Null(review.FreshResult("v2"));
    }

    [Fact]
    public async Task A_request_for_a_changed_exercise_requeues_its_review()
    {
        var token = TestContext.Current.CancellationToken;
        await Reviews.SaveAsync("gap", ["a", "b"], new ReviewResult(null, null, "Details.", "v1", "p1"), token);

        await Reviews.RequestAsync("gap", ["a", "b"], "v1", token);
        Assert.Equal(ReviewStatus.Done, (await Reviews.FindAsync("gap", AnswerReview.KeyOf(["a", "b"]), token))!.Status);

        await Reviews.RequestAsync("gap", ["a", "b"], "v2", token);
        Assert.Equal(ReviewStatus.Pending, (await Reviews.FindAsync("gap", AnswerReview.KeyOf(["a", "b"]), token))!.Status);
    }
}
