using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PolishApp.Api.Features.Account;

namespace PolishApp.Api.Tests;

public sealed class AccountEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    /// <summary>A client with its own cookie jar that shows redirects instead of following them.</summary>
    private HttpClient NewClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<AccountStatus> StatusOf(HttpClient client) =>
        (await client.GetFromJsonAsync<AccountStatus>("/api/account", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task An_anonymous_visitor_sees_only_the_dev_provider()
    {
        var status = await StatusOf(NewClient());

        Assert.False(status.SignedIn);
        Assert.Null(status.Name);
        Assert.Equal([new SignInProvider("dev", "Dev")], status.Providers);
    }

    [Fact]
    public async Task Dev_login_redirects_to_a_local_path_and_signs_in()
    {
        var client = NewClient();

        var response = await client.GetAsync("/api/account/login/dev?returnUrl=/lessons/mianownik", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/lessons/mianownik", response.Headers.Location!.OriginalString);
        var status = await StatusOf(client);
        Assert.True(status.SignedIn);
        Assert.Equal(("Dev", "dev"), (status.Name, status.Provider));
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("evil.example")]
    public async Task A_return_url_outside_the_site_falls_back_to_the_root(string returnUrl)
    {
        var response = await NewClient().GetAsync(
            $"/api/account/login/dev?returnUrl={Uri.EscapeDataString(returnUrl)}", TestContext.Current.CancellationToken);

        Assert.Equal("/", response.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData("nope")]
    [InlineData("google")]
    [InlineData("microsoft")]
    public async Task An_unknown_or_unconfigured_provider_is_not_found(string provider)
    {
        var response = await NewClient().GetAsync($"/api/account/login/{provider}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Logout_clears_the_sign_in()
    {
        var client = NewClient();
        await client.GetAsync("/api/account/login/dev", TestContext.Current.CancellationToken);

        var response = await client.PostAsync("/api/account/logout", null, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False((await StatusOf(client)).SignedIn);
    }

    [Fact]
    public async Task Deleting_the_account_removes_it_and_signs_out()
    {
        var token = TestContext.Current.CancellationToken;
        var client = NewClient();
        await client.GetAsync("/api/account/login/dev", token);
        var before = await factory.Accounts.FindOrCreateAsync("dev", "dev-user", token);

        var response = await client.DeleteAsync("/api/account", token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False((await StatusOf(client)).SignedIn);
        await client.GetAsync("/api/account/login/dev", token);
        var after = await factory.Accounts.FindOrCreateAsync("dev", "dev-user", token);
        Assert.NotEqual(before.Id, after.Id);
    }

    [Fact]
    public async Task Deleting_the_account_signs_out_other_browsers()
    {
        var token = TestContext.Current.CancellationToken;
        var laptop = NewClient();
        var phone = NewClient();
        await laptop.GetAsync("/api/account/login/dev", token);
        await phone.GetAsync("/api/account/login/dev", token);

        await laptop.DeleteAsync("/api/account", token);

        // The phone's cookie was never checked against the store, so its first request checks it.
        Assert.False((await StatusOf(phone)).SignedIn);
    }

    [Fact]
    public async Task Deleting_the_account_requires_sign_in()
    {
        var response = await NewClient().DeleteAsync("/api/account", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Dev_login_is_refused_outside_development()
    {
        using var production = new ProductionDevLoginFactory();

        var error = Assert.ThrowsAny<Exception>(() => production.CreateClient());

        Assert.Contains("Development", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/9188040d/v2.0", "9188040d", true)]
    [InlineData("https://login.microsoftonline.com/other/v2.0", "9188040d", false)]
    [InlineData("https://login.microsoftonline.com/9188040d/v2.0/", "9188040d", false)]
    [InlineData("https://evil.example/9188040d/v2.0", "9188040d", false)]
    [InlineData("https://login.microsoftonline.com//v2.0", "", false)]
    public void The_microsoft_issuer_must_match_the_tenant_of_the_token(string issuer, string tenant, bool valid) =>
        Assert.Equal(valid, MicrosoftIssuer.IsIssuerOf(issuer, tenant));

    private sealed class ProductionDevLoginFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment("Production");
        }
    }
}
