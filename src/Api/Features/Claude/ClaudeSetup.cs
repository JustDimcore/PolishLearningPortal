using System.Diagnostics;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace PolishApp.Api.Features.Claude;

internal static class ClaudeSetup
{
    public static IServiceCollection AddClaude(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(ClaudeOptions.Section);
        services.Configure<ClaudeOptions>(section);
        var settings = section.Get<ClaudeOptions>() ?? new ClaudeOptions();

        services.AddSingleton(sp => PromptLibrary.Load(Content.ContentPaths.Root(configuration)));

        if (settings.Mode == ClaudeMode.Offline)
        {
            // The hosted site: no CLI, no health check for it.
            services.AddSingleton<IClaudeClient, DisabledClaudeClient>();
        }
        else if (settings.UseFake)
        {
            // Features contribute canned answers for their own answer types.
            services.AddSingleton(sp =>
            {
                var fake = new FakeClaudeClient();
                foreach (var answers in sp.GetServices<IFakeClaudeAnswers>())
                {
                    answers.Register(fake);
                }

                return fake;
            });
            services.AddSingleton<IClaudeClient>(sp => sp.GetRequiredService<FakeClaudeClient>());
        }
        else
        {
            services.AddSingleton<IClaudeClient, ClaudeCliClient>();
            services.AddHealthChecks().AddCheck<ClaudeCliHealthCheck>("claude-cli", HealthStatus.Degraded, ["ready"]);
        }

        return services;
    }
}

/// <summary>
/// Reports whether <c>claude --version</c> runs. Degraded, not unhealthy: lessons and closed exercises work
/// without Claude. Sign-in is not checked here; an expired session shows up as an error on the first request.
/// </summary>
internal sealed class ClaudeCliHealthCheck(IOptions<ClaudeOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var executable = options.Value.ResolveExecutable();
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            });
            if (process is null)
            {
                return HealthCheckResult.Degraded("Claude CLI did not start");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var version = (await process.StandardOutput.ReadToEndAsync(timeout.Token)).Trim();
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode == 0
                ? HealthCheckResult.Healthy(version)
                : HealthCheckResult.Degraded($"claude --version exited with {process.ExitCode}");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or OperationCanceledException or InvalidOperationException)
        {
            return HealthCheckResult.Degraded($"Claude CLI unavailable at {executable}", ex);
        }
    }
}
