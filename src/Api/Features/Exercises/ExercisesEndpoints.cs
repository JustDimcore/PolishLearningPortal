using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Lessons;

namespace PolishApp.Api.Features.Exercises;

internal static class ExercisesEndpoints
{
    public static IServiceCollection AddExercises(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(sp => ExerciseBank.Load(ContentPaths.Root(configuration), sp.GetRequiredService<LessonCatalog>()));
        services.AddSingleton<ExerciseTutor>();
        services.AddSingleton<IFakeClaudeAnswers, ExerciseFakeAnswers>();
        return services;
    }

    public static IEndpointRouteBuilder MapExercisesEndpoints(this IEndpointRouteBuilder routes)
    {
        var exercises = routes.MapGroup("/exercises").WithTags("Exercises");

        exercises.MapGet("/", (ExerciseBank bank) => TypedResults.Ok(bank.Sets))
            .WithName("GetExerciseSets")
            .WithSummary("Lessons that have exercises");

        exercises.MapGet("/session", Results<Ok<SessionResponse>, ProblemHttpResult> (string? lesson, string? ids, ExerciseBank bank) =>
            {
                if (!string.IsNullOrWhiteSpace(ids))
                {
                    var session = bank.CustomSession(ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                    return session is null
                        ? TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown exercise id")
                        : TypedResults.Ok(session);
                }

                if (string.IsNullOrWhiteSpace(lesson))
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Pass 'lesson' or 'ids'");
                }

                return bank.HasLesson(lesson)
                    ? TypedResults.Ok(bank.LessonSession(lesson))
                    : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "No exercises for this lesson");
            })
            .WithName("StartSession")
            .WithSummary("Up to 10 exercises of a lesson, or the given exercises (ids=a,b,c), in random order")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        exercises.MapPost("/{id}/check", async Task<Results<Ok<CheckResponse>, ProblemHttpResult>> (
                string id, CheckRequest request, ExerciseBank bank, ExerciseTutor tutor, CancellationToken cancellationToken) =>
            {
                if (Validate(bank, id, request.Answers) is { } problem)
                {
                    return problem;
                }

                var result = bank.Check(id, request.Answers);

                // A free translation that matches no reference may still be right: Claude decides.
                if (bank.IsOpenEnded(id) && result.Verdict is Verdict.Wrong or Verdict.Almost)
                {
                    try
                    {
                        result = await tutor.JudgeTranslationAsync(id, request.Answers[0], cancellationToken);
                    }
                    catch (ClaudeException ex)
                    {
                        return ClaudeProblem(ex);
                    }
                }

                return TypedResults.Ok(result);
            })
            .WithName("CheckAnswer")
            .WithSummary("Check answers; closed formats deterministically, free translations with Claude. An empty list means \"I don't know\"")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        exercises.MapPost("/{id}/analysis", async Task<Results<Ok<MistakeAnalysisResponse>, ProblemHttpResult>> (
                string id, CheckRequest request, ExerciseBank bank, ExerciseTutor tutor, CancellationToken cancellationToken) =>
            {
                if (Validate(bank, id, request.Answers) is { } problem)
                {
                    return problem;
                }

                try
                {
                    return TypedResults.Ok(await tutor.AnalyzeAsync(id, request.Answers, cancellationToken));
                }
                catch (ClaudeException ex)
                {
                    return ClaudeProblem(ex);
                }
            })
            .WithName("AnalyzeMistake")
            .WithSummary("Claude's analysis of a wrong answer")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        exercises.MapGet("/{id}/explanation", Results<ServerSentEventsResult<string>, ProblemHttpResult> (
                string id, [FromQuery(Name = "answer")] string[]? answers, ExerciseBank bank, ExerciseTutor tutor, CancellationToken cancellationToken) =>
            {
                var given = answers ?? [];
                if (Validate(bank, id, given) is { } problem)
                {
                    return problem;
                }

                return TypedResults.ServerSentEvents(Stream(tutor.ExplainAsync(id, given, cancellationToken), cancellationToken));
            })
            .WithName("ExplainExercise")
            .WithSummary("\"Explain more\": Claude's explanation streamed as server-sent events (text chunks, then 'done' or 'error')")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static ProblemHttpResult? Validate(ExerciseBank bank, string id, IReadOnlyList<string> answers)
    {
        if (!bank.TryGet(id, out var gaps))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Exercise not found");
        }

        return answers.Count != 0 && answers.Count != gaps
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Wrong number of answers",
                detail: $"This exercise expects {gaps} answer(s), or none to skip it.")
            : null;
    }

    private static ProblemHttpResult ClaudeProblem(ClaudeException ex) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Claude is unavailable",
            detail: ex.Message,
            extensions: new Dictionary<string, object?> { ["failure"] = ex.Failure.ToString() });

    /// <summary>
    /// "start" at once (so the response begins before Claude writes anything — the CLI takes seconds to start),
    /// then text chunks as "chunk" events and "done"; a failure becomes an "error" event with its kind.
    /// A client that disconnects just ends the stream.
    /// </summary>
    private static async IAsyncEnumerable<SseItem<string>> Stream(IAsyncEnumerable<string> chunks, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new SseItem<string>("", "start");

        await using var enumerator = chunks.GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            string chunk;
            try
            {
                if (!await enumerator.MoveNextAsync())
                {
                    break;
                }

                chunk = enumerator.Current;
            }
            catch (ClaudeException ex)
            {
                // A yield cannot sit inside a catch block, so the error event is produced after it.
                chunk = ErrorMarker + ex.Failure;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                yield break;
            }

            if (chunk.StartsWith(ErrorMarker, StringComparison.Ordinal))
            {
                yield return new SseItem<string>(chunk[ErrorMarker.Length..], "error");
                yield break;
            }

            yield return new SseItem<string>(chunk, "chunk");
        }

        yield return new SseItem<string>("", "done");
    }

    private const string ErrorMarker = "\u0000error:";
}
