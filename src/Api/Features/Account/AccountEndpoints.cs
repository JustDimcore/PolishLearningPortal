using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using PolishApp.Api.Infrastructure.Data;

namespace PolishApp.Api.Features.Account;

internal static class AccountEndpoints
{
    public const string DevProvider = "dev";
    public const string GoogleProvider = "google";
    public const string MicrosoftProvider = "microsoft";

    private const string CookieName = "jm.auth";
    private const string ProviderClaim = "provider";
    private const string DefaultReturnUrl = "/";
    private const string SignInErrorUrl = "/login?error=1";
    private const string AccountCheckedItem = ".account-checked";
    private static readonly TimeSpan AccountCheckInterval = TimeSpan.FromMinutes(10);

    public static IServiceCollection AddAccount(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var options = configuration.GetSection(AccountOptions.Section).Get<AccountOptions>() ?? new AccountOptions();
        if (options.DevLogin && !environment.IsDevelopment())
        {
            throw new InvalidOperationException("Auth:DevLogin signs in a fixed user without a password and is allowed in the Development environment only.");
        }

        var providers = new List<SignInProvider>();
        if (options.Google.Enabled)
        {
            providers.Add(new SignInProvider(GoogleProvider, "Google"));
        }

        if (options.Microsoft.Enabled)
        {
            providers.Add(new SignInProvider(MicrosoftProvider, "Microsoft"));
        }

        if (options.DevLogin)
        {
            providers.Add(new SignInProvider(DevProvider, "Dev"));
        }

        services.AddSingleton<IReadOnlyList<SignInProvider>>(providers);
        if (AppDataSetup.HasDatabase(configuration))
        {
            services.AddSingleton<IUserAccounts, PostgresUserAccounts>();
        }
        else
        {
            services.AddSingleton<IUserAccounts, InMemoryUserAccounts>();
        }

        var authentication = services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(cookie =>
            {
                cookie.Cookie.Name = CookieName;
                cookie.Cookie.HttpOnly = true;
                cookie.Cookie.SameSite = SameSiteMode.Lax;
                cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                cookie.ExpireTimeSpan = TimeSpan.FromDays(30);
                cookie.SlidingExpiration = true;
                // The API answers with status codes; only the client decides where the user goes.
                cookie.Events.OnRedirectToLogin = context => Reject(context, StatusCodes.Status401Unauthorized);
                cookie.Events.OnRedirectToAccessDenied = context => Reject(context, StatusCodes.Status403Forbidden);
                cookie.Events.OnValidatePrincipal = ValidateAccount;
            });

        if (options.Google.Enabled)
        {
            authentication.AddOpenIdConnect(GoogleProvider, "Google", oidc =>
                ConfigureOpenIdConnect(oidc, "https://accounts.google.com", options.Google.ClientId!, "/api/account/callback/google"));
        }

        if (options.Microsoft.Enabled)
        {
            authentication.AddOpenIdConnect(MicrosoftProvider, "Microsoft", oidc =>
            {
                ConfigureOpenIdConnect(oidc, "https://login.microsoftonline.com/common/v2.0", options.Microsoft.ClientId!, "/api/account/callback/microsoft");
                // The "common" metadata names a template issuer; a token carries its own tenant's issuer.
                oidc.TokenValidationParameters.IssuerValidator = MicrosoftIssuer.Validate;
            });
        }

        services.AddAuthorization();
        return services;
    }

    /// <summary>
    /// A cookie outlives an account deleted from another browser: now and then it is checked against the store, and the
    /// visitor of a deleted account is signed out.
    /// </summary>
    private static async Task ValidateAccount(CookieValidatePrincipalContext context)
    {
        var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        if (context.Properties.Items.TryGetValue(AccountCheckedItem, out var value)
            && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var checkedAt)
            && now - checkedAt < AccountCheckInterval)
        {
            return;
        }

        var accounts = context.HttpContext.RequestServices.GetRequiredService<IUserAccounts>();
        if (!Guid.TryParse(context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            || !await accounts.ExistsAsync(id, context.HttpContext.RequestAborted))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.Properties.Items[AccountCheckedItem] = now.ToString("O", CultureInfo.InvariantCulture);
        context.ShouldRenew = true;
    }

    private static Task Reject(RedirectContext<CookieAuthenticationOptions> context, int statusCode)
    {
        context.Response.StatusCode = statusCode;
        return Task.CompletedTask;
    }

    private static void ConfigureOpenIdConnect(OpenIdConnectOptions oidc, string authority, string clientId, string callbackPath)
    {
        oidc.Authority = authority;
        oidc.ClientId = clientId;
        // Sign-in only: the id_token comes straight back in a form post, so there is no code exchange and no client secret.
        oidc.ResponseType = OpenIdConnectResponseType.IdToken;
        oidc.ResponseMode = OpenIdConnectResponseMode.FormPost;
        oidc.Scope.Clear();
        oidc.Scope.Add("openid");
        oidc.Scope.Add("profile");
        oidc.CallbackPath = callbackPath;
        oidc.SaveTokens = false;
        oidc.MapInboundClaims = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.Events.OnTicketReceived = SignInOurUser;
        oidc.Events.OnRemoteFailure = context =>
        {
            context.Response.Redirect(SignInErrorUrl);
            context.HandleResponse();
            return Task.CompletedTask;
        };
    }

    /// <summary>Replaces the provider's identity with ours: the account id, the display name and the provider.</summary>
    private static async Task SignInOurUser(TicketReceivedContext context)
    {
        var subject = context.Principal?.FindFirstValue("sub");
        if (subject is null)
        {
            context.Fail("The token has no subject.");
            return;
        }

        var accounts = context.HttpContext.RequestServices.GetRequiredService<IUserAccounts>();
        var user = await accounts.FindOrCreateAsync(context.Scheme.Name, subject, context.HttpContext.RequestAborted);
        context.Principal = CreatePrincipal(user, context.Principal!.FindFirstValue("name"));
        context.Properties ??= new AuthenticationProperties();
        context.Properties.IsPersistent = true;
    }

    internal static ClaimsPrincipal CreatePrincipal(UserAccount user, string? name)
    {
        var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme, ClaimTypes.Name, ClaimTypes.Role);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ProviderClaim, user.Provider));
        if (!string.IsNullOrWhiteSpace(name))
        {
            identity.AddClaim(new Claim(ClaimTypes.Name, name.Trim()));
        }

        return new ClaimsPrincipal(identity);
    }

    /// <summary>A path inside this site, or "/": anything else would let a sign-in link send people elsewhere.</summary>
    internal static string LocalReturnUrl(string? returnUrl) =>
        returnUrl is { Length: > 0 } && returnUrl[0] == '/' && !(returnUrl.Length > 1 && returnUrl[1] is '/' or '\\')
            ? returnUrl
            : DefaultReturnUrl;

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder routes)
    {
        var account = routes.MapGroup("/account").WithTags("Account");

        account.MapGet("/", GetStatus)
            .WithName("GetAccount")
            .WithSummary("Whether the visitor is signed in, and the ways to sign in");

        account.MapGet("/login/{provider}", Login)
            .WithName("Login")
            .ExcludeFromDescription();

        account.MapPost("/logout", (Delegate)Logout)
            .Produces(StatusCodes.Status204NoContent)
            .WithName("Logout")
            .WithSummary("Signs out");

        account.MapDelete("/", DeleteAccount)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .RequireAuthorization()
            .WithName("DeleteAccount")
            .WithSummary("Deletes the signed-in user's account and signs out");

        return routes;
    }

    private static AccountStatus GetStatus(ClaimsPrincipal user, IReadOnlyList<SignInProvider> providers) =>
        user.Identity?.IsAuthenticated == true
            ? new AccountStatus(true, user.FindFirstValue(ClaimTypes.Name), user.FindFirstValue(ProviderClaim), providers)
            : new AccountStatus(false, null, null, providers);

    private static async Task<IResult> Login(
        string provider,
        string? returnUrl,
        HttpContext context,
        IReadOnlyList<SignInProvider> providers,
        IUserAccounts accounts,
        CancellationToken cancellationToken)
    {
        if (!providers.Any(p => p.Id == provider))
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown sign-in provider");
        }

        var target = LocalReturnUrl(returnUrl);
        if (provider == DevProvider)
        {
            var user = await accounts.FindOrCreateAsync(DevProvider, "dev-user", cancellationToken);
            await context.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                CreatePrincipal(user, "Dev"),
                new AuthenticationProperties { IsPersistent = true });
            return Results.Redirect(target);
        }

        return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [provider]);
    }

    private static async Task Logout(HttpContext context)
    {
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        context.Response.StatusCode = StatusCodes.Status204NoContent;
    }

    private static async Task<IResult> DeleteAccount(HttpContext context, ClaimsPrincipal user, IUserAccounts accounts, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            return Results.Unauthorized();
        }

        await accounts.DeleteAsync(id, cancellationToken);
        await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }
}

/// <summary>Issuer check for Microsoft's multi-tenant endpoint.</summary>
internal static class MicrosoftIssuer
{
    /// <summary>Accepts exactly <c>https://login.microsoftonline.com/{tid}/v2.0</c> for the token's own <c>tid</c>.</summary>
    public static string Validate(string issuer, SecurityToken token, TokenValidationParameters parameters)
    {
        if (token is JsonWebToken jwt && jwt.TryGetPayloadValue<string>("tid", out var tenant) && IsIssuerOf(issuer, tenant))
        {
            return issuer;
        }

        throw new SecurityTokenInvalidIssuerException("The token's issuer does not match its tenant.") { InvalidIssuer = issuer };
    }

    internal static bool IsIssuerOf(string issuer, string? tenant) =>
        !string.IsNullOrEmpty(tenant) && issuer == $"https://login.microsoftonline.com/{tenant}/v2.0";
}
