using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

/// <summary>Checking with reviews on a local run (Claude:Mode=Live), with the fake client standing in for the CLI.</summary>
public sealed class ExerciseTutorEndpointsTests : IClassFixture<ApiFactory>, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ApiFactory _factory;
    private readonly HttpClient _client;

    public ExerciseTutorEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        factory.Claude.FailWith = null;
    }

    public void Dispose() => _factory.Claude.FailWith = null;

    private async Task<CheckResponse> Check(string id, params string[] answers)
    {
        var response = await _client.PostAsJsonAsync($"/api/exercises/{id}/check", new CheckRequest(answers), Json, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CheckResponse>(Json, TestContext.Current.CancellationToken))!;
    }

    private Task<AnswerReview?> Review(string id, params string[] answers) =>
        _factory.Reviews.FindAsync(id, AnswerReview.KeyOf(answers), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Translation_matching_a_reference_is_accepted_without_claude()
    {
        var before = _factory.Claude.Prompts.Count;

        var result = await Check("dop-16", "nie mam mleka");

        Assert.Equal(Verdict.Correct, result.Verdict);
        Assert.Equal(before, _factory.Claude.Prompts.Count);
    }

    [Fact]
    public async Task Other_translations_are_judged_by_claude_and_stored()
    {
        _factory.Claude.Respond(_ => new TranslationJudgement(JudgedVerdict.Correct, "Mleka nie mam.", "Word order may *change*."));

        var result = await Check("dop-16", "Mleka nie mam");

        Assert.Equal(Verdict.Correct, result.Verdict);
        Assert.Equal("Mleka nie mam", Assert.Single(result.Answers).Expected);
        Assert.Contains(result.Details!, s => s.Marks.Contains(InlineMark.Italic));
        Assert.NotEmpty(result.Explanation);
        Assert.Contains("Learner's answer: Mleka nie mam", _factory.Claude.Prompts[^1].User, StringComparison.Ordinal);
        Assert.Equal(ReviewStatus.Done, (await Review("dop-16", "Mleka nie mam"))!.Status);
    }

    [Fact]
    public async Task A_translation_typed_with_another_case_or_final_dot_reuses_the_stored_verdict()
    {
        _factory.Claude.Respond(_ => new TranslationJudgement(JudgedVerdict.Correct, "Z domu wychodzę.", "Fine."));
        var before = _factory.Claude.Prompts.Count;

        await Check("dop-18", "Z domu wychodzę");
        var again = await Check("dop-18", " z domu, wychodzę. ");

        Assert.Equal(before + 1, _factory.Claude.Prompts.Count);
        Assert.Equal(Verdict.Correct, again.Verdict);
    }

    [Theory]
    [InlineData("Кофе или чай?")]
    [InlineData("asdf qwer")]
    [InlineData("Kawa czy herbata i mleko i woda i sok i chleb?")]
    public async Task Garbage_translations_are_wrong_at_once_and_never_queued(string answer)
    {
        var before = _factory.Claude.Prompts.Count;

        var result = await Check("mian-15", answer);

        Assert.Equal(Verdict.Wrong, result.Verdict);
        Assert.Equal("Kawa czy herbata?", Assert.Single(result.Answers).Expected);
        Assert.Null(result.Details);
        Assert.False(result.CanExplain);
        Assert.Equal(before, _factory.Claude.Prompts.Count);
        Assert.Null(await Review("mian-15", answer));
    }

    [Fact]
    public async Task When_claude_fails_the_translation_waits_in_the_queue()
    {
        _factory.Claude.FailWith = ClaudeFailure.Unavailable;

        var result = await Check("mian-15", "Herbata czy kawa?");

        Assert.Equal(Verdict.Pending, result.Verdict);
        var check = Assert.Single(result.Answers);
        Assert.Equal(("Herbata czy kawa?", "Kawa czy herbata?", Verdict.Pending), (check.Given, check.Expected, check.Verdict));
        Assert.NotEmpty(result.Explanation);
        Assert.Equal(ReviewStatus.Pending, (await Review("mian-15", "Herbata czy kawa?"))!.Status);
    }

    [Fact]
    public async Task A_typical_mistake_shows_its_details_after_the_general_explanation()
    {
        var result = await Check("dop-01", "sklepa");

        Assert.Equal(Verdict.Wrong, result.Verdict);
        Assert.NotNull(result.Details);
        Assert.NotEqual(result.Explanation, result.Details);
        Assert.False(result.CanExplain);
        Assert.Null(await Review("dop-01", "sklepa"));
    }

    [Fact]
    public async Task An_unknown_wrong_answer_is_queued_and_can_be_explained_on_a_local_run()
    {
        var first = await Check("dop-01", "sklepem");
        await Check("dop-01", "Sklepem.");

        Assert.Null(first.Details);
        Assert.True(first.CanExplain);
        var review = await Review("dop-01", "sklepem");
        Assert.Equal((ReviewStatus.Pending, 2), (review!.Status, review.Requests));
    }

    [Fact]
    public async Task A_garbage_answer_in_a_closed_exercise_is_wrong_and_never_queued()
    {
        var result = await Check("dop-02", "asdf");

        Assert.Equal(Verdict.Wrong, result.Verdict);
        Assert.False(result.CanExplain);
        Assert.Null(result.Details);
        Assert.Null(await Review("dop-02", "asdf"));
    }

    [Fact]
    public async Task Explain_more_stores_the_details_which_later_checks_show()
    {
        _factory.Claude.StreamText = "Instrumental, not *genitive*.";
        var before = _factory.Claude.Prompts.Count;

        var first = await _client.GetStringAsync("/api/exercises/dop-07/explanation?answer=mlekiem", TestContext.Current.CancellationToken);
        _factory.Claude.StreamText = "Different words";
        var second = await _client.GetStringAsync("/api/exercises/dop-07/explanation?answer=%20Mlekiem%20", TestContext.Current.CancellationToken);
        var check = await Check("dop-07", "mlekiem");

        Assert.Equal(before + 1, _factory.Claude.Prompts.Count);
        Assert.Contains("Instrumental", first, StringComparison.Ordinal);
        Assert.Contains("data: Instrumental, not *genitive*.\n", second, StringComparison.Ordinal);
        Assert.Contains("Lessons covered so far: Mianownik", _factory.Claude.Prompts[^1].User, StringComparison.Ordinal);
        Assert.Contains(check.Details!, s => s.Text == "genitive" && s.Marks.Contains(InlineMark.Italic));
        Assert.False(check.CanExplain);
    }

    [Fact]
    public async Task Explanation_streams_as_server_sent_events()
    {
        _factory.Claude.StreamText = "One two three";

        var body = await _client.GetStringAsync("/api/exercises/dop-02/explanation?answer=xyz", TestContext.Current.CancellationToken);

        Assert.StartsWith("event: start\n", body, StringComparison.Ordinal);
        Assert.Contains("event: chunk\ndata: One \n", body, StringComparison.Ordinal);
        Assert.Contains("data: three \n", body, StringComparison.Ordinal);
        Assert.EndsWith("event: done\ndata: \n\n", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explanation_reports_failures_as_an_error_event()
    {
        _factory.Claude.FailWith = ClaudeFailure.Timeout;

        var body = await _client.GetStringAsync("/api/exercises/dop-03/explanation?answer=xyz", TestContext.Current.CancellationToken);

        Assert.Contains("event: error\ndata: Timeout", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explanation_needs_an_answer()
    {
        var response = await _client.GetAsync("/api/exercises/dop-01/explanation", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Overlong_answers_are_rejected()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/exercises/dop-16/check", new CheckRequest([new string('a', 201)]), Json, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

/// <summary>The hosted site (Claude:Mode=Offline): stored reviews are shown, everything else waits for the worker.</summary>
public sealed class OfflineExerciseTutorTests(OfflineApiFactory factory) : IClassFixture<OfflineApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _client = factory.CreateClient();

    private async Task<CheckResponse> Check(string id, params string[] answers)
    {
        var response = await _client.PostAsJsonAsync($"/api/exercises/{id}/check", new CheckRequest(answers), Json, TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CheckResponse>(Json, TestContext.Current.CancellationToken))!;
    }

    [Fact]
    public async Task Unknown_translations_are_pending_and_queued()
    {
        var result = await Check("dop-16", "Mleka nie mam");

        Assert.Equal(Verdict.Pending, result.Verdict);
        var review = await factory.Reviews.FindAsync("dop-16", AnswerReview.KeyOf(["Mleka nie mam"]), TestContext.Current.CancellationToken);
        Assert.Equal(ReviewStatus.Pending, review!.Status);
    }

    [Fact]
    public async Task A_stored_review_is_shown_without_claude()
    {
        var token = TestContext.Current.CancellationToken;
        var bank = (ExerciseBank)factory.Services.GetService(typeof(ExerciseBank))!;
        await factory.Reviews.SaveAsync("dop-18", ["Z domu wychodzę"], new ReviewResult(JudgedVerdict.Correct, null, "Word order is free.", bank.Version("dop-18"), "p1"), token);

        var result = await Check("dop-18", "z domu wychodzę.");

        Assert.Equal(Verdict.Correct, result.Verdict);
        Assert.Equal("Word order is free.", Assert.Single(result.Details!).Text);
    }

    [Fact]
    public async Task A_review_of_an_older_exercise_version_is_ignored_and_requeued()
    {
        var token = TestContext.Current.CancellationToken;
        await factory.Reviews.SaveAsync("dop-03", ["czasem"], new ReviewResult(null, null, "Old details.", "outdated", "p1"), token);

        var result = await Check("dop-03", "czasem");

        Assert.Null(result.Details);
        var review = await factory.Reviews.FindAsync("dop-03", AnswerReview.KeyOf(["czasem"]), token);
        Assert.Equal(ReviewStatus.Pending, review!.Status);
    }

    [Fact]
    public async Task Explain_more_is_not_offered_and_fails_as_disabled()
    {
        var result = await Check("dop-01", "sklepem");
        var body = await _client.GetStringAsync("/api/exercises/dop-01/explanation?answer=sklepem", TestContext.Current.CancellationToken);

        Assert.False(result.CanExplain);
        Assert.Contains("event: error\ndata: Disabled", body, StringComparison.Ordinal);
    }
}

/// <summary>The per-IP limit on checking answers.</summary>
public sealed class AnswersRateLimitTests(RateLimitedApiFactory factory) : IClassFixture<RateLimitedApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Requests_over_the_limit_get_a_429_problem()
    {
        var client = factory.CreateClient();
        var token = TestContext.Current.CancellationToken;
        HttpResponseMessage? last = null;
        for (var i = 0; i < 3; i++)
        {
            last = await client.PostAsJsonAsync("/api/exercises/dop-01/check", new CheckRequest(["sklepu"]), Json, token);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
        var problem = await last.Content.ReadFromJsonAsync<JsonElement>(Json, token);
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal("Too many requests", problem.GetProperty("title").GetString());
    }
}
