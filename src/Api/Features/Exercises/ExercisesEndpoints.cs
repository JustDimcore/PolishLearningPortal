using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Lessons;
using PolishApp.Api.Infrastructure.Data;

namespace PolishApp.Api.Features.Exercises;

internal static class ExercisesEndpoints
{
    /// <summary>Per-IP limit on the endpoints that check or explain answers (the ones that fill the review queue).</summary>
    private const string AnswersRateLimit = "answers";

    public static IServiceCollection AddExercises(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(sp => ExerciseBank.Load(ContentPaths.Root(configuration), sp.GetRequiredService<LessonCatalog>()));
        services.AddSingleton<ExerciseTutor>();
        if (AppDataSetup.HasDatabase(configuration))
        {
            services.AddSingleton<IAnswerReviews, PostgresAnswerReviews>();
        }
        else
        {
            services.AddSingleton<IAnswerReviews, InMemoryAnswerReviews>();
        }

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(AnswersRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = configuration.GetValue("RateLimits:AnswersPerMinute", 60),
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                }));
            options.OnRejected = async (context, _) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new ProblemDetails { Status = StatusCodes.Status429TooManyRequests, Title = "Too many requests" },
                });
            };
        });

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

                return TypedResults.Ok(await tutor.CheckAsync(id, request.Answers, cancellationToken));
            })
            .WithName("CheckAnswer")
            .WithSummary("Check answers: closed formats by the bank, with details of the answer when known; translations unlike the references are judged by Claude (at once on a local run, later on the site). An empty list means \"I don't know\"")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(AnswersRateLimit);

        exercises.MapGet("/{id}/explanation", Results<ServerSentEventsResult<string>, ProblemHttpResult> (
                string id, [FromQuery(Name = "answer")] string[]? answers, ExerciseBank bank, ExerciseTutor tutor, CancellationToken cancellationToken) =>
            {
                var given = answers ?? [];
                if (Validate(bank, id, given) is { } problem)
                {
                    return problem;
                }

                if (given.Length == 0)
                {
                    return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Pass the answer to explain");
                }

                return TypedResults.ServerSentEvents(Stream(tutor.ExplainAsync(id, given, cancellationToken), cancellationToken));
            })
            .WithName("ExplainExercise")
            .WithSummary("\"Explain more\" (local runs only): details of a wrong answer streamed as server-sent events ('start', text chunks, then 'done' or 'error'); stored as the answer's review, which later requests replay")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(AnswersRateLimit);

        return routes;
    }

    /// <summary>Longest answer accepted: a sentence at A1–A2 is far shorter; anything longer is not an answer.</summary>
    internal const int MaxAnswerLength = 200;

    private static ProblemHttpResult? Validate(ExerciseBank bank, string id, IReadOnlyList<string> answers)
    {
        if (!bank.TryGet(id, out var gaps))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Exercise not found");
        }

        if (answers.Any(a => a.Length > MaxAnswerLength))
        {
            return TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Answer too long",
                detail: $"An answer may have at most {MaxAnswerLength} characters.");
        }

        return answers.Count != 0 && answers.Count != gaps
            ? TypedResults.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Wrong number of answers",
                detail: $"This exercise expects {gaps} answer(s), or none to skip it.")
            : null;
    }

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
