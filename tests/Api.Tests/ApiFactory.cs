using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

/// <summary>The API under test, with the fake Claude client: tests never start the CLI.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected virtual ClaudeMode Mode => ClaudeMode.Live;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"{ClaudeOptions.Section}:{nameof(ClaudeOptions.UseFake)}", "true");
        builder.UseSetting($"{ClaudeOptions.Section}:{nameof(ClaudeOptions.Mode)}", Mode.ToString());
    }

    /// <summary>The fake client; only in <see cref="ClaudeMode.Live"/>.</summary>
    public FakeClaudeClient Claude => Services.GetRequiredService<FakeClaudeClient>();

    public IAnswerReviews Reviews => Services.GetRequiredService<IAnswerReviews>();
}

/// <summary>The API as the hosted site runs it: Claude never runs.</summary>
public sealed class OfflineApiFactory : ApiFactory
{
    protected override ClaudeMode Mode => ClaudeMode.Offline;
}
