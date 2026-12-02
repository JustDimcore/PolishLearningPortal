using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PolishApp.Api.Features.Account;

namespace PolishApp.Api.Tests;

public sealed class PasswordSignInTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Password = "correct horse";

    private HttpClient NewClient() => NewClient(factory);

    private static HttpClient NewClient(ApiFactory api) =>
        api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static Task<HttpResponseMessage> Register(HttpClient client, string? login, string? password = Password, string? name = null) =>
        client.PostAsJsonAsync("/api/account/register", new { login, password, name }, TestContext.Current.CancellationToken);

    private static Task<HttpResponseMessage> SignIn(HttpClient client, string? login, string? password = Password) =>
        client.PostAsJsonAsync("/api/account/login", new { login, password }, TestContext.Current.CancellationToken);

    private static async Task<AccountStatus> StatusOf(HttpClient client) =>
        (await client.GetFromJsonAsync<AccountStatus>("/api/account", TestContext.Current.CancellationToken))!;

    [Fact]
    public async Task Registration_signs_in_under_the_display_name()
    {
        var client = NewClient();

        var response = await Register(client, "anna", name: "  Anna K.  ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var status = await StatusOf(client);
        Assert.Equal((true, "Anna K.", "password"), (status.SignedIn, status.Name, status.Provider));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task Without_a_display_name_the_login_is_shown(string? name)
    {
        var client = NewClient();
        var login = name is null ? "NoName" : "BlankName";

        await Register(client, login, name: name);

        Assert.Equal(login, (await StatusOf(client)).Name);
    }

    [Fact]
    public async Task A_registered_user_signs_in_again_whatever_the_case_of_the_login()
    {
        await Register(NewClient(), "Piotr", name: "Piotr");
        var client = NewClient();

        var response = await SignIn(client, "pIOTR");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Piotr", (await StatusOf(client)).Name);
    }

    [Fact]
    public async Task A_taken_login_is_a_conflict_and_keeps_the_first_password()
    {
        await Register(NewClient(), "taken");
        var client = NewClient();

        var response = await Register(client, "TAKEN", "another password");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.False((await StatusOf(client)).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, "taken", "another password")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignIn(client, "taken")).StatusCode);
    }

    [Theory]
    [InlineData("ab", Password, null, "login")]
    [InlineData("anna@example.com", Password, null, "login")]
    [InlineData("żaba", Password, null, "login")]
    [InlineData("two words", Password, null, "login")]
    [InlineData("newline\n", Password, null, "login")]
    [InlineData(null, Password, null, "login")]
    [InlineData("shortpass", "1234567", null, "password")]
    [InlineData("samepassword", "SamePassword", null, "password")]
    [InlineData("nopass", null, null, "password")]
    [InlineData("badname", Password, "a\u0000b", "name")]
    public async Task A_bad_registration_names_the_field(string? login, string? password, string? name, string field)
    {
        var client = NewClient();

        var response = await Register(client, login, password, name);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains($"\"{field}\":", body, StringComparison.Ordinal);
        Assert.False((await StatusOf(client)).SignedIn);
    }

    [Fact]
    public async Task Too_long_a_password_or_name_is_refused()
    {
        var client = NewClient();

        Assert.Equal(HttpStatusCode.BadRequest, (await Register(client, "longpass", new string('x', 129))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Register(client, "longname", name: new string('x', 51))).StatusCode);
    }

    [Theory]
    [InlineData("wrongpass", "wrong password")]
    [InlineData("nobody", Password)]
    [InlineData("not a login", Password)]
    [InlineData("wrongpass", "")]
    [InlineData("wrongpass", null)]
    [InlineData(null, Password)]
    public async Task Wrong_credentials_get_the_same_answer(string? login, string? password)
    {
        await Register(NewClient(), "wrongpass");
        var client = NewClient();

        var response = await SignIn(client, login, password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Wrong login or password", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.False((await StatusOf(client)).SignedIn);
    }

    [Fact]
    public async Task An_account_of_a_provider_cannot_be_entered_with_a_password()
    {
        var token = TestContext.Current.CancellationToken;
        await factory.Accounts.FindOrCreateAsync("google", "sub-1", token);
        await factory.Accounts.FindOrCreateAsync("dev", "dev-user", token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(NewClient(), "sub-1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(NewClient(), "dev-user")).StatusCode);
    }

    [Fact]
    public async Task A_deleted_account_frees_the_login()
    {
        var client = NewClient();
        await Register(client, "leaving");

        await client.DeleteAsync("/api/account", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(client, "leaving")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Register(client, "leaving", "a new password")).StatusCode);
    }

    [Fact]
    public async Task A_form_from_another_site_cannot_sign_in()
    {
        await Register(NewClient(), "formuser");
        var client = NewClient();
        using var form = new FormUrlEncodedContent([new("login", "formuser"), new("password", Password)]);

        // Only JSON is accepted, which a page of another site cannot send without this site's permission (CORS).
        var response = await client.PostAsync("/api/account/login", form, TestContext.Current.CancellationToken);

        Assert.False(response.IsSuccessStatusCode);
        Assert.False((await StatusOf(client)).SignedIn);
    }

    [Fact]
    public async Task The_password_itself_is_not_stored()
    {
        await Register(NewClient(), "hashed");

        var user = await factory.Accounts.FindByLoginAsync("hashed", TestContext.Current.CancellationToken);

        Assert.DoesNotContain(Password, user!.PasswordHash!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_many_attempts_for_a_login_are_refused_even_with_the_right_password()
    {
        using var api = new LimitedAttemptsFactory();
        await Register(NewClient(api), "guessed");
        await Register(NewClient(api), "other");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await SignIn(NewClient(api), "guessed", "wrong password")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignIn(NewClient(api), "Guessed")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SignIn(NewClient(api), "other")).StatusCode);
    }

    [Fact]
    public async Task Too_many_requests_from_one_address_are_refused()
    {
        using var api = new LimitedAddressFactory();
        await Register(NewClient(api), "first");
        await Register(NewClient(api), "second");

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Register(NewClient(api), "third")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SignIn(NewClient(api), "first")).StatusCode);
    }

    [Fact]
    public async Task Without_the_setting_nobody_registers_or_signs_in()
    {
        using var api = new NoPasswordsFactory();
        var client = NewClient(api);

        Assert.Equal(HttpStatusCode.NotFound, (await Register(client, "anna")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SignIn(client, "anna")).StatusCode);
        Assert.False((await StatusOf(client)).Passwords);
        Assert.True((await StatusOf(NewClient())).Passwords);
    }

    private sealed class NoPasswordsFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Auth:Passwords", "false");
        }
    }

    private sealed class LimitedAttemptsFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("RateLimits:PasswordAttemptsPer15Minutes", "3");
        }
    }

    private sealed class LimitedAddressFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("RateLimits:CredentialsPerMinute", "2");
        }
    }
}
