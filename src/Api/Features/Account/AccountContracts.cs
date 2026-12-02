namespace PolishApp.Api.Features.Account;

/// <summary>A way to sign in.</summary>
/// <param name="Id">The provider id used in <c>/api/account/login/{id}</c>.</param>
/// <param name="Name">The provider's name for a button.</param>
public sealed record SignInProvider(string Id, string Name);

/// <summary>Who is looking at the site and how they can sign in.</summary>
/// <param name="SignedIn">Whether the request carries a valid sign-in cookie.</param>
/// <param name="Name">The display name: from the provider's token (never stored) or chosen at registration.</param>
/// <param name="Provider">The provider the user signed in with; "password" for a login and password.</param>
/// <param name="Providers">Configured providers that sign in on their own site.</param>
/// <param name="Passwords">Whether a login and password can be registered and used here.</param>
public sealed record AccountStatus(bool SignedIn, string? Name, string? Provider, IReadOnlyList<SignInProvider> Providers, bool Passwords);
