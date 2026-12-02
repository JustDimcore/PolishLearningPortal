using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using PolishApp.Api.Features.Account;

namespace PolishApp.Api.Tests;

/// <summary>Recovery codes and password changes.</summary>
public sealed partial class PasswordRecoveryTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Password = "correct horse";
    private const string NewPassword = "battery staple";

    [GeneratedRegex("^([0-9A-HJKMNP-TV-Z]{4}-){4}[0-9A-HJKMNP-TV-Z]{4}$")]
    private static partial Regex CodePattern();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HttpClient NewClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        client.PostAsJsonAsync($"/api/account/{path}", body, Token);

    private static async Task<string> CodeOf(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<RecoveryCodeResponse>(Token))!.RecoveryCode;
    }

    private static async Task<string> Register(HttpClient client, string login) =>
        await CodeOf(await Post(client, "register", new { login, password = Password, name = "Anna" }));

    private async Task<HttpStatusCode> SignIn(string login, string password) =>
        (await Post(NewClient(), "login", new { login, password })).StatusCode;

    private static async Task<AccountStatus> StatusOf(HttpClient client) =>
        (await client.GetFromJsonAsync<AccountStatus>("/api/account", Token))!;

    [Fact]
    public async Task Registration_gives_a_recovery_code_and_stores_only_its_hash()
    {
        var code = await Register(NewClient(), "coded");

        Assert.Matches(CodePattern(), code);
        var user = await factory.Accounts.FindByLoginAsync("coded", Token);
        Assert.Equal(RecoveryCode.Hash(code), user!.RecoveryHash);
        Assert.DoesNotContain(code, user.RecoveryHash!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_code_sets_a_new_password_signs_in_and_works_once()
    {
        var code = await Register(NewClient(), "forgetful");
        var client = NewClient();

        var newCode = await CodeOf(await Post(client, "recover", new { login = "Forgetful", code, newPassword = NewPassword }));

        Assert.NotEqual(code, newCode);
        Assert.Equal((true, "Anna"), ((await StatusOf(client)).SignedIn, (await StatusOf(client)).Name));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn("forgetful", Password));
        Assert.Equal(HttpStatusCode.NoContent, await SignIn("forgetful", NewPassword));
        var again = await Post(NewClient(), "recover", new { login = "forgetful", code, newPassword = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
        await CodeOf(await Post(NewClient(), "recover", new { login = "forgetful", code = newCode, newPassword = Password }));
    }

    [Fact]
    public async Task Recovery_signs_out_other_browsers()
    {
        var thief = NewClient();
        var code = await Register(thief, "stolen");

        await CodeOf(await Post(NewClient(), "recover", new { login = "stolen", code, newPassword = NewPassword }));

        Assert.False((await StatusOf(thief)).SignedIn);
    }

    [Theory]
    [InlineData("recover.wrong", "0000-0000-0000-0000-0000")]
    [InlineData("recover.wrong", "")]
    [InlineData("recover.wrong", null)]
    [InlineData("recover.nobody", "0000-0000-0000-0000-0000")]
    [InlineData("not a login", "0000-0000-0000-0000-0000")]
    [InlineData(null, "0000-0000-0000-0000-0000")]
    public async Task A_wrong_login_or_code_changes_nothing(string? login, string? code)
    {
        await Post(NewClient(), "register", new { login = "recover.wrong", password = Password });

        var response = await Post(NewClient(), "recover", new { login, code, newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEqual(HttpStatusCode.NoContent, await SignIn("recover.wrong", NewPassword));
    }

    [Fact]
    public async Task A_bad_new_password_does_not_use_up_the_code()
    {
        var code = await Register(NewClient(), "weakling");

        var weak = await Post(NewClient(), "recover", new { login = "weakling", code, newPassword = "short" });

        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        await CodeOf(await Post(NewClient(), "recover", new { login = "weakling", code, newPassword = NewPassword }));
    }

    [Fact]
    public void A_code_is_read_whatever_the_case_separators_and_look_alike_letters()
    {
        var hash = RecoveryCode.Hash("01AB-CDEF-GHJK-MNPQ-RSTV");

        Assert.True(RecoveryCode.Verify(hash, " oiab cdef ghjk mnpq rstv "));
        Assert.True(RecoveryCode.Verify(hash, "OLABCDEFGHJKMNPQRSTV"));
        Assert.False(RecoveryCode.Verify(hash, "01AB-CDEF-GHJK-MNPQ-RSTW"));
        Assert.False(RecoveryCode.Verify(null, "01AB-CDEF-GHJK-MNPQ-RSTV"));
    }

    [Fact]
    public async Task Changing_the_password_keeps_this_browser_and_signs_out_the_others()
    {
        var laptop = NewClient();
        var phone = NewClient();
        await Register(laptop, "changer");
        await Post(phone, "login", new { login = "changer", password = Password });

        var response = await Post(laptop, "password", new { currentPassword = Password, newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal((true, "Anna"), ((await StatusOf(laptop)).SignedIn, (await StatusOf(laptop)).Name));
        Assert.False((await StatusOf(phone)).SignedIn);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignIn("changer", Password));
        Assert.Equal(HttpStatusCode.NoContent, await SignIn("changer", NewPassword));
    }

    [Fact]
    public async Task An_outdated_cookie_that_was_checked_recently_cannot_change_anything()
    {
        var laptop = NewClient();
        var phone = NewClient();
        await Register(laptop, "outdated");
        await Post(phone, "login", new { login = "outdated", password = Password });
        // The check is now remembered in the phone's cookie for a while.
        Assert.True((await StatusOf(phone)).SignedIn);
        await Post(laptop, "password", new { currentPassword = Password, newPassword = NewPassword });

        var response = await Post(phone, "password", new { currentPassword = NewPassword, newPassword = "another password" });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, await SignIn("outdated", NewPassword));
    }

    [Fact]
    public async Task The_recovery_code_survives_a_password_change()
    {
        var client = NewClient();
        var code = await Register(client, "survivor");
        await Post(client, "password", new { currentPassword = Password, newPassword = NewPassword });

        await CodeOf(await Post(NewClient(), "recover", new { login = "survivor", code, newPassword = Password }));
    }

    [Fact]
    public async Task A_wrong_current_password_or_a_bad_new_one_changes_nothing()
    {
        var client = NewClient();
        await Register(client, "unchanged");

        var wrong = await Post(client, "password", new { currentPassword = "wrong password", newPassword = NewPassword });
        var missing = await Post(client, "password", new { newPassword = NewPassword });
        var weak = await Post(client, "password", new { currentPassword = Password, newPassword = "short" });
        var login = await Post(client, "password", new { currentPassword = Password, newPassword = "Unchanged" });

        Assert.Equal(
            [HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.BadRequest, HttpStatusCode.BadRequest],
            [wrong.StatusCode, missing.StatusCode, weak.StatusCode, login.StatusCode]);
        Assert.Equal(HttpStatusCode.NoContent, await SignIn("unchanged", Password));
    }

    [Fact]
    public async Task A_new_recovery_code_replaces_the_previous_one_and_keeps_the_sign_in()
    {
        var client = NewClient();
        var first = await Register(client, "recoder");

        var second = await CodeOf(await Post(client, "recovery-code", new { password = Password }));

        Assert.True((await StatusOf(client)).SignedIn);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await Post(NewClient(), "recover", new { login = "recoder", code = first, newPassword = NewPassword })).StatusCode);
        await CodeOf(await Post(NewClient(), "recover", new { login = "recoder", code = second, newPassword = NewPassword }));
    }

    [Fact]
    public async Task A_new_recovery_code_needs_the_password()
    {
        var client = NewClient();
        var code = await Register(client, "keeper");

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(client, "recovery-code", new { password = "wrong password" })).StatusCode);
        await CodeOf(await Post(NewClient(), "recover", new { login = "keeper", code, newPassword = NewPassword }));
    }

    [Fact]
    public async Task Anonymous_visitors_and_accounts_of_providers_have_no_password_to_change()
    {
        var dev = NewClient();
        await dev.GetAsync("/api/account/login/dev", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(NewClient(), "password", new { currentPassword = Password, newPassword = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Post(NewClient(), "recovery-code", new { password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(dev, "password", new { currentPassword = Password, newPassword = NewPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(dev, "recovery-code", new { password = Password })).StatusCode);
    }

    [Fact]
    public async Task Guessing_the_password_of_a_signed_in_browser_is_limited_but_the_code_still_works()
    {
        using var api = new LimitedAttemptsFactory();
        var client = api.CreateClient();
        var code = await Register(client, "limited");
        await Post(client, "password", new { currentPassword = "wrong password", newPassword = NewPassword });
        await Post(client, "recovery-code", new { password = "wrong password" });

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(client, "password", new { currentPassword = Password, newPassword = NewPassword })).StatusCode);
        await CodeOf(await Post(api.CreateClient(), "recover", new { login = "limited", code, newPassword = NewPassword }));
    }

    private sealed class LimitedAttemptsFactory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("RateLimits:PasswordAttemptsPer15Minutes", "2");
        }
    }
}
