using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http.HttpResults;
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

    /// <summary>The provider of accounts with a login and a password; not in the list of redirect providers.</summary>
    public const string PasswordProvider = "password";

    /// <summary>Per-IP limit on registration and on sign-in with a password.</summary>
    private const string CredentialsRateLimit = "credentials";

    private const string CookieName = "jm.auth";
    private const string ProviderClaim = "provider";
    private const string StampClaim = "stamp";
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

        services.AddSingleton(options);
        services.AddSingleton<PasswordHashing>();
        services.AddSingleton<PasswordAttempts>();
        services.AddRateLimiter(limits => limits.AddPolicy(CredentialsRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = configuration.GetValue("RateLimits:CredentialsPerMinute", 10),
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            })));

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
    /// A cookie outlives an account deleted, or a password changed, from another browser: now and then it is checked
    /// against the store, and the visitor with an outdated cookie is signed out.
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
            || !await accounts.IsCurrentAsync(id, StampOf(context.Principal!), context.HttpContext.RequestAborted))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        context.Properties.Items[AccountCheckedItem] = now.ToString("O", CultureInfo.InvariantCulture);
        context.ShouldRenew = true;
    }

    private static Guid? StampOf(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(StampClaim), out var stamp) ? stamp : null;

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
        if (user.SecurityStamp is { } stamp)
        {
            identity.AddClaim(new Claim(StampClaim, stamp.ToString()));
        }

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

        account.MapPost("/register", Register)
            .AddEndpointFilter(RequirePasswords)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(CredentialsRateLimit)
            .WithName("Register")
            .WithSummary("Creates an account with a login and a password, signs in and returns the recovery code; 409 when the login is taken");

        account.MapPost("/recover", Recover)
            .AddEndpointFilter(RequirePasswords)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(CredentialsRateLimit)
            .WithName("Recover")
            .WithSummary("Sets a new password by the recovery code, signs in and returns a new code; 401 when the login and code do not match");

        account.MapPost("/password", ChangePassword)
            .AddEndpointFilter(RequirePasswords)
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(CredentialsRateLimit)
            .WithName("ChangePassword")
            .WithSummary("Changes the password and signs out the other browsers; 403 when the current password is wrong");

        account.MapPost("/recovery-code", NewRecoveryCode)
            .AddEndpointFilter(RequirePasswords)
            .RequireAuthorization()
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(CredentialsRateLimit)
            .WithName("NewRecoveryCode")
            .WithSummary("Replaces the recovery code; 403 when the password is wrong");

        account.MapPost("/login", SignIn)
            .AddEndpointFilter(RequirePasswords)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .RequireRateLimiting(CredentialsRateLimit)
            .WithName("SignIn")
            .WithSummary("Signs in with a login and a password; 401 when they do not match");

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

    private static AccountStatus GetStatus(ClaimsPrincipal user, IReadOnlyList<SignInProvider> providers, AccountOptions options) =>
        user.Identity?.IsAuthenticated == true
            ? new AccountStatus(true, user.FindFirstValue(ClaimTypes.Name), user.FindFirstValue(ProviderClaim), providers, options.Passwords)
            : new AccountStatus(false, null, null, providers, options.Passwords);

    /// <summary>The endpoints are always mapped, so the OpenAPI document does not depend on the configuration.</summary>
    private static async ValueTask<object?> RequirePasswords(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        context.HttpContext.RequestServices.GetRequiredService<AccountOptions>().Passwords
            ? await next(context)
            : TypedResults.Problem(statusCode: StatusCodes.Status404NotFound, title: "Sign-in with a password is not enabled");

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
            await SignInWithCookie(context, user, "Dev");
            return Results.Redirect(target);
        }

        return Results.Challenge(new AuthenticationProperties { RedirectUri = target }, [provider]);
    }

    private static async Task<Results<Ok<RecoveryCodeResponse>, ValidationProblem, ProblemHttpResult>> Register(
        RegisterRequest request, HttpContext context, IUserAccounts accounts, PasswordHashing passwords, CancellationToken cancellationToken)
    {
        var errors = Credentials.Validate(request);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var name = string.IsNullOrWhiteSpace(request.Name) ? request.Login : request.Name.Trim();
        var code = RecoveryCode.Create();
        var user = await accounts.RegisterAsync(
            Credentials.Normalize(request.Login), passwords.Hash(request.Password), RecoveryCode.Hash(code), name, cancellationToken);
        if (user is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "The login is taken");
        }

        await SignInWithCookie(context, user, user.DisplayName);
        return TypedResults.Ok(new RecoveryCodeResponse(code));
    }

    private static async Task<Results<Ok<RecoveryCodeResponse>, ValidationProblem, ProblemHttpResult>> Recover(
        RecoverRequest request, HttpContext context, IUserAccounts accounts, PasswordHashing passwords, CancellationToken cancellationToken)
    {
        if (Credentials.PasswordProblem(request.Login, request.NewPassword) is { } problem)
        {
            return NewPasswordProblem(problem);
        }

        var user = Credentials.IsLogin(request.Login)
            ? await accounts.FindByLoginAsync(Credentials.Normalize(request.Login), cancellationToken)
            : null;
        if (!RecoveryCode.Verify(user?.RecoveryHash, request.Code))
        {
            return WrongCode();
        }

        // The code works once: a new one replaces it. The new stamp signs out whoever else knows the old password.
        var code = RecoveryCode.Create();
        var updated = await accounts.UpdateCredentialsAsync(
            user!, passwords.Hash(request.NewPassword), RecoveryCode.Hash(code), Guid.NewGuid(), cancellationToken);
        if (updated is null)
        {
            return WrongCode();
        }

        await accounts.RecordSignInAsync(updated.Id, cancellationToken);
        await SignInWithCookie(context, updated, updated.DisplayName);
        return TypedResults.Ok(new RecoveryCodeResponse(code));

        static ProblemHttpResult WrongCode() =>
            TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong login or recovery code");
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> ChangePassword(
        ChangePasswordRequest request,
        HttpContext context,
        ClaimsPrincipal principal,
        IUserAccounts accounts,
        PasswordHashing passwords,
        PasswordAttempts attempts,
        CancellationToken cancellationToken)
    {
        var (user, refusal) = await ConfirmPassword(principal, request.CurrentPassword, accounts, passwords, attempts, cancellationToken);
        if (user is null)
        {
            return refusal!;
        }

        if (Credentials.PasswordProblem(user.Subject, request.NewPassword) is { } problem)
        {
            return NewPasswordProblem(problem);
        }

        var updated = await accounts.UpdateCredentialsAsync(
            user, passwords.Hash(request.NewPassword), user.RecoveryHash!, Guid.NewGuid(), cancellationToken);
        if (updated is null)
        {
            return WrongPassword();
        }

        // A fresh cookie with the new stamp keeps this browser signed in.
        await SignInWithCookie(context, updated, updated.DisplayName);
        return TypedResults.NoContent();
    }

    private static async Task<Results<Ok<RecoveryCodeResponse>, ProblemHttpResult>> NewRecoveryCode(
        NewRecoveryCodeRequest request,
        ClaimsPrincipal principal,
        IUserAccounts accounts,
        PasswordHashing passwords,
        PasswordAttempts attempts,
        CancellationToken cancellationToken)
    {
        var (user, refusal) = await ConfirmPassword(principal, request.Password, accounts, passwords, attempts, cancellationToken);
        if (user is null)
        {
            return refusal!;
        }

        var code = RecoveryCode.Create();
        var updated = await accounts.UpdateCredentialsAsync(
            user, user.PasswordHash!, RecoveryCode.Hash(code), user.SecurityStamp!.Value, cancellationToken);
        return updated is null ? WrongPassword() : TypedResults.Ok(new RecoveryCodeResponse(code));
    }

    /// <summary>The signed-in user, if the password is theirs; otherwise the answer to give.</summary>
    private static async Task<(UserAccount? User, ProblemHttpResult? Refusal)> ConfirmPassword(
        ClaimsPrincipal principal,
        string? password,
        IUserAccounts accounts,
        PasswordHashing passwords,
        PasswordAttempts attempts,
        CancellationToken cancellationToken)
    {
        // An outdated cookie may live for a few more minutes; it must not change anything.
        var user = Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? await accounts.FindAsync(id, cancellationToken)
            : null;
        if (user?.PasswordHash is null
            || user.SecurityStamp != StampOf(principal)
            || password is not { Length: > 0 and <= Credentials.MaxPasswordLength })
        {
            return (null, WrongPassword());
        }

        if (!attempts.TryUse(user.Subject))
        {
            return (null, TooManyAttempts());
        }

        return passwords.Verify(user, password) ? (user, null) : (null, WrongPassword());
    }

    private static ProblemHttpResult WrongPassword() =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Wrong password");

    private static ProblemHttpResult TooManyAttempts() =>
        TypedResults.Problem(statusCode: StatusCodes.Status429TooManyRequests, title: "Too many attempts for this login");

    private static ValidationProblem NewPasswordProblem(string problem) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["newPassword"] = [problem] });

    private static async Task<Results<NoContent, ProblemHttpResult>> SignIn(
        PasswordSignInRequest request,
        HttpContext context,
        IUserAccounts accounts,
        PasswordHashing passwords,
        PasswordAttempts attempts,
        CancellationToken cancellationToken)
    {
        // Such a login or password cannot belong to an account, so there is nothing to look up or to hash.
        if (!Credentials.IsLogin(request.Login) || request.Password is not { Length: > 0 and <= Credentials.MaxPasswordLength })
        {
            return WrongCredentials();
        }

        var login = Credentials.Normalize(request.Login);
        if (!attempts.TryUse(login))
        {
            return TooManyAttempts();
        }

        var user = await accounts.FindByLoginAsync(login, cancellationToken);
        if (!passwords.Verify(user, request.Password))
        {
            return WrongCredentials();
        }

        await accounts.RecordSignInAsync(user!.Id, cancellationToken);
        await SignInWithCookie(context, user, user.DisplayName);
        return TypedResults.NoContent();

        // One answer for an unknown login and a wrong password: it does not tell which logins exist.
        static ProblemHttpResult WrongCredentials() =>
            TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong login or password");
    }

    private static Task SignInWithCookie(HttpContext context, UserAccount user, string? name) => context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        CreatePrincipal(user, name),
        new AuthenticationProperties { IsPersistent = true });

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
