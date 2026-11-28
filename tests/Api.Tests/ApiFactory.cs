using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Claude;

namespace PolishApp.Api.Tests;

/// <summary>The API under test, with the fake Claude client: tests never start the CLI.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting($"{ClaudeOptions.Section}:{nameof(ClaudeOptions.UseFake)}", "true");

    public FakeClaudeClient Claude => Services.GetRequiredService<FakeClaudeClient>();
}
