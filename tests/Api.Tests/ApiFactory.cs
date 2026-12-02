using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PolishApp.Api.Features.Account;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

/// <summary>The API under test, with the fake Claude client: tests never start the CLI.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected virtual ClaudeMode Mode => ClaudeMode.Live;

    /// <summary>Tests check many answers from one address, so the limit is practically off.</summary>
    protected virtual int AnswersPerMinute => 10000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"{ClaudeOptions.Section}:{nameof(ClaudeOptions.UseFake)}", "true");
        builder.UseSetting($"{ClaudeOptions.Section}:{nameof(ClaudeOptions.Mode)}", Mode.ToString());
        builder.UseSetting("Auth:DevLogin", "true");
        builder.UseSetting("Auth:Passwords", "true");
        builder.UseSetting("RateLimits:CredentialsPerMinute", "10000");
        builder.UseSetting("RateLimits:AnswersPerMinute", AnswersPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The fake client; only in <see cref="ClaudeMode.Live"/>.</summary>
    public FakeClaudeClient Claude => Services.GetRequiredService<FakeClaudeClient>();

    public IUserAccounts Accounts => Services.GetRequiredService<IUserAccounts>();

    public IAnswerReviews Reviews => Services.GetRequiredService<IAnswerReviews>();
}

/// <summary>The API as the hosted site runs it: Claude never runs.</summary>
public sealed class OfflineApiFactory : ApiFactory
{
    protected override ClaudeMode Mode => ClaudeMode.Offline;
}

/// <summary>The API with a tiny answers limit, to test the rate limiter itself.</summary>
public sealed class RateLimitedApiFactory : ApiFactory
{
    protected override int AnswersPerMinute => 2;
}
