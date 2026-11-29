using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

/// <summary>The Claude-backed endpoints, with the fake client standing in for the CLI.</summary>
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

    private Task<HttpResponseMessage> Post(string url, params string[] answers) =>
        _client.PostAsJsonAsync(url, new CheckRequest(answers), Json, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Translation_matching_a_reference_is_accepted_without_claude()
    {
        var before = _factory.Claude.Prompts.Count;

        var result = await (await Post("/api/exercises/dop-16/check", "nie mam mleka")).Content.ReadFromJsonAsync<CheckResponse>(Json, TestContext.Current.CancellationToken);

        Assert.Equal(Verdict.Correct, result!.Verdict);
        Assert.Equal(before, _factory.Claude.Prompts.Count);
    }

    [Fact]
    public async Task Other_translations_are_judged_by_claude()
    {
        _factory.Claude.Respond(_ => new TranslationJudgement(JudgedVerdict.Correct, "Mleka nie mam.", "Word order may *change*."));

        var result = await (await Post("/api/exercises/dop-16/check", "Mleka nie mam")).Content.ReadFromJsonAsync<CheckResponse>(Json, TestContext.Current.CancellationToken);

        Assert.Equal(Verdict.Correct, result!.Verdict);
        Assert.Equal("Mleka nie mam", Assert.Single(result.Answers).Expected);
        Assert.Contains(result.Explanation, s => s.Marks.Contains(InlineMark.Italic));
        Assert.Contains("Learner's answer: Mleka nie mam", _factory.Claude.Prompts[^1].User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_translation_typed_with_another_case_or_final_dot_reuses_the_cached_verdict()
    {
        _factory.Claude.Respond(_ => new TranslationJudgement(JudgedVerdict.Correct, "Mleka, nie mam.", "Fine."));
        var before = _factory.Claude.Prompts.Count;

        await Post("/api/exercises/dop-18/check", "Z domu wychodzę");
        var again = await (await Post("/api/exercises/dop-18/check", " z domu, wychodzę. ")).Content.ReadFromJsonAsync<CheckResponse>(Json, TestContext.Current.CancellationToken);

        Assert.Equal(before + 1, _factory.Claude.Prompts.Count);
        Assert.Equal(Verdict.Correct, again!.Verdict);
    }

    [Fact]
    public async Task Explanation_of_the_same_mistake_is_replayed_from_the_cache()
    {
        _factory.Claude.StreamText = "Cached words";
        var before = _factory.Claude.Prompts.Count;

        var first = await _client.GetStringAsync("/api/exercises/dop-07/explanation?answer=mleku", TestContext.Current.CancellationToken);
        _factory.Claude.StreamText = "Different words";
        var second = await _client.GetStringAsync("/api/exercises/dop-07/explanation?answer=%20Mleku%20", TestContext.Current.CancellationToken);

        Assert.Equal(before + 1, _factory.Claude.Prompts.Count);
        Assert.Contains("Cached", first, StringComparison.Ordinal);
        Assert.Contains("data: Cached words \n", second, StringComparison.Ordinal);
        Assert.Contains("Lessons covered so far: Mianownik", _factory.Claude.Prompts[^1].User, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Claude_failures_become_503_problem_details()
    {
        _factory.Claude.FailWith = ClaudeFailure.Unavailable;

        var response = await Post("/api/exercises/mian-15/check", "Kawa albo herbata?");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("Unavailable", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explanation_streams_as_server_sent_events()
    {
        _factory.Claude.StreamText = "One two three";

        var body = await _client.GetStringAsync("/api/exercises/dop-01/explanation?answer=sklepa", TestContext.Current.CancellationToken);

        Assert.StartsWith("event: start\n", body, StringComparison.Ordinal);
        Assert.Contains("event: chunk\ndata: One \n", body, StringComparison.Ordinal);
        Assert.Contains("data: three \n", body, StringComparison.Ordinal);
        Assert.EndsWith("event: done\ndata: \n\n", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explanation_reports_failures_as_an_error_event()
    {
        _factory.Claude.FailWith = ClaudeFailure.Timeout;

        var body = await _client.GetStringAsync("/api/exercises/dop-01/explanation", TestContext.Current.CancellationToken);

        Assert.Contains("event: error\ndata: Timeout", body, StringComparison.Ordinal);
    }
}
