using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using Microsoft.Extensions.Options;

namespace PolishApp.Api.Features.Claude;

/// <summary>
/// Runs <c>claude -p</c> per request: in an empty temporary directory, without tools or MCP servers,
/// with a timeout and a limit on parallel processes. Authentication is the user's subscription (OAuth);
/// <c>ANTHROPIC_API_KEY</c> is removed from the child environment so the CLI never switches to API billing.
/// </summary>
internal sealed partial class ClaudeCliClient(IOptions<ClaudeOptions> options, ILogger<ClaudeCliClient> logger)
    : IClaudeClient, IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // The schema exporter needs an explicit resolver.
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
    };

    private readonly ClaudeOptions _options = options.Value;
    private readonly SemaphoreSlim _slots = new(options.Value.MaxConcurrency, options.Value.MaxConcurrency);

    public void Dispose() => _slots.Dispose();

    public async Task<T> CompleteAsync<T>(ClaudePrompt prompt, CancellationToken cancellationToken)
    {
        var schema = SchemaFor<T>();
        var output = await RunAsync(prompt, ["--output-format", "json", "--json-schema", schema], cancellationToken);

        JsonNode? result;
        try
        {
            result = JsonNode.Parse(output);
        }
        catch (JsonException ex)
        {
            throw new ClaudeException(ClaudeFailure.InvalidResponse, "The CLI did not print JSON", ex);
        }

        ThrowIfError(result);

        // With --json-schema the validated object comes in "structured_output"; fall back to "result" text.
        var payload = result?["structured_output"] ?? ParseResultText(result?["result"]?.GetValue<string>());
        try
        {
            return payload.Deserialize<T>(Json)
                ?? throw new ClaudeException(ClaudeFailure.InvalidResponse, "Claude returned an empty answer");
        }
        catch (JsonException ex)
        {
            throw new ClaudeException(ClaudeFailure.InvalidResponse, "Claude's answer does not match the schema", ex);
        }
    }

    public async IAsyncEnumerable<string> StreamAsync(ClaudePrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            // An idle timeout, not a total one: a long answer that keeps arriving is fine, silence is not.
            // The total is still capped so a stuck process cannot hold a slot forever.
            var idle = TimeSpan.FromSeconds(_options.TimeoutSeconds);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(idle);
            using var cap = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            cap.CancelAfter(idle * StreamTotalTimeoutFactor);
            using var run = Start(prompt, ["--output-format", "stream-json", "--verbose", "--include-partial-messages"]);
            using var kill = cap.Token.Register(() => run.Kill());

            await run.WriteInputAsync(prompt.User);
            while (await ReadLineAsync(run, cap.Token, cancellationToken) is { } line)
            {
                timeout.CancelAfter(idle);

                JsonNode? message;
                try
                {
                    message = JsonNode.Parse(line);
                }
                catch (JsonException)
                {
                    continue;
                }

                if (message?["type"]?.GetValue<string>() == "result")
                {
                    ThrowIfError(message);
                    yield break;
                }

                var delta = message?["event"]?["delta"];
                if (message?["type"]?.GetValue<string>() == "stream_event"
                    && delta?["type"]?.GetValue<string>() == "text_delta"
                    && delta["text"]?.GetValue<string>() is { Length: > 0 } text)
                {
                    yield return text;
                }
            }

            await run.Process.WaitForExitAsync(cap.Token);
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>A stream may run this many idle timeouts in total.</summary>
    private const int StreamTotalTimeoutFactor = 4;

    private async Task<string> RunAsync(ClaudePrompt prompt, string[] arguments, CancellationToken cancellationToken)
    {
        await _slots.WaitAsync(cancellationToken);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
            using var run = Start(prompt, arguments);

            await run.WriteInputAsync(prompt.User);
            var stdout = run.Process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = run.Process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await run.Process.WaitForExitAsync(timeout.Token);
                var output = await stdout;
                if (run.Process.ExitCode != 0 && output.Length == 0)
                {
                    throw new ClaudeException(ClaudeFailure.Failed, $"The CLI exited with code {run.Process.ExitCode}: {Trim(await stderr)}");
                }

                return output;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                run.Kill();
                throw new ClaudeException(ClaudeFailure.Timeout, $"Claude did not answer within {_options.TimeoutSeconds} s");
            }
            catch (OperationCanceledException)
            {
                run.Kill();
                throw;
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    private CliRun Start(ClaudePrompt prompt, string[] arguments)
    {
        var workDir = Directory.CreateTempSubdirectory("polish-claude-");
        var info = new ProcessStartInfo(_options.ResolveExecutable())
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = workDir.FullName,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in (string[])["-p", "--model", _options.Model, "--no-session-persistence", "--tools", "", "--strict-mcp-config", "--system-prompt", prompt.System, .. arguments])
        {
            info.ArgumentList.Add(argument);
        }

        // Subscription only: an API key in the environment would switch the CLI to pay-per-use.
        info.Environment.Remove("ANTHROPIC_API_KEY");

        try
        {
            LogStarting(logger, _options.Model);
            return new CliRun(Process.Start(info) ?? throw new ClaudeException(ClaudeFailure.Unavailable, "The CLI did not start"), workDir);
        }
        catch (Win32Exception ex)
        {
            workDir.Delete(recursive: true);
            throw new ClaudeException(ClaudeFailure.Unavailable, $"Claude CLI not found at {info.FileName}", ex);
        }
    }

    private static async Task<string?> ReadLineAsync(CliRun run, CancellationToken timeout, CancellationToken caller)
    {
        try
        {
            return await run.Process.StandardOutput.ReadLineAsync(timeout);
        }
        catch (OperationCanceledException) when (!caller.IsCancellationRequested)
        {
            throw new ClaudeException(ClaudeFailure.Timeout, "Claude stopped answering");
        }
    }

    private static void ThrowIfError(JsonNode? result)
    {
        if (result?["is_error"]?.GetValue<bool>() != true)
        {
            return;
        }

        var message = result["result"]?.GetValue<string>() ?? "unknown error";
        var failure = message.Contains("authenticate", StringComparison.OrdinalIgnoreCase) || message.Contains("login", StringComparison.OrdinalIgnoreCase)
            ? ClaudeFailure.Unavailable
            : ClaudeFailure.Failed;
        throw new ClaudeException(failure, Trim(message));
    }

    private static JsonNode? ParseResultText(string? text)
    {
        try
        {
            return text is null ? null : JsonNode.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new ClaudeException(ClaudeFailure.InvalidResponse, "Claude's answer is not JSON", ex);
        }
    }

    /// <summary>JSON schema of a C# record, strict: every property required, no extra properties.</summary>
    internal static string SchemaFor<T>()
    {
        var exporter = new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (_, node) =>
            {
                if (node is JsonObject obj && obj["properties"] is JsonObject)
                {
                    obj["additionalProperties"] = false;
                }

                return node;
            },
        };
        return Json.GetJsonSchemaAsNode(typeof(T), exporter).ToJsonString();
    }

    private static string Trim(string text) => text.Length <= 300 ? text.Trim() : text[..300].Trim() + "…";

    [LoggerMessage(Level = LogLevel.Debug, Message = "Starting Claude CLI ({Model})")]
    private static partial void LogStarting(ILogger logger, string model);

    /// <summary>A running CLI process and its scratch directory; disposing kills the tree and cleans up.</summary>
    private sealed class CliRun(Process process, DirectoryInfo workDir) : IDisposable
    {
        public Process Process { get; } = process;

        public async Task WriteInputAsync(string text)
        {
            await Process.StandardInput.WriteAsync(text);
            Process.StandardInput.Close();
        }

        public void Kill()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                // Already exited.
            }
        }

        public void Dispose()
        {
            Kill();
            Process.Dispose();
            try
            {
                workDir.Delete(recursive: true);
            }
            catch (IOException)
            {
                // A file may still be locked right after the process exits; the temp folder is cleaned eventually.
            }
        }
    }
}
