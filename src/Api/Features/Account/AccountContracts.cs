namespace PolishApp.Api.Features.Account;

/// <summary>A way to sign in.</summary>
/// <param name="Id">The provider id used in <c>/api/account/login/{id}</c>.</param>
/// <param name="Name">The provider's name for a button.</param>
public sealed record SignInProvider(string Id, string Name);

/// <summary>Who is looking at the site and how they can sign in.</summary>
/// <param name="SignedIn">Whether the request carries a valid sign-in cookie.</param>
/// <param name="Name">The display name from the provider's token; lives in the cookie only, never stored.</param>
/// <param name="Provider">The provider the user signed in with.</param>
/// <param name="Providers">Configured sign-in providers; empty before any registration exists.</param>
public sealed record AccountStatus(bool SignedIn, string? Name, string? Provider, IReadOnlyList<SignInProvider> Providers);
