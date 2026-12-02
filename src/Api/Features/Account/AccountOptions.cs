namespace PolishApp.Api.Features.Account;

/// <summary>
/// Sign-in settings (section <c>Auth</c>). Every way to sign in is off until it is configured. Client IDs are public identifiers, not secrets: both providers use the
/// implicit OpenID Connect flow (<c>id_token</c>, <c>form_post</c>) for sign-in only, so no client secret exists.
/// </summary>
public sealed class AccountOptions
{
    public const string Section = "Auth";

    public ProviderOptions Google { get; set; } = new();

    public ProviderOptions Microsoft { get; set; } = new();

    /// <summary>Registration and sign-in with a login and a password.</summary>
    public bool Passwords { get; set; }

    /// <summary>A fixed dev user without any third party. Allowed in the Development environment only.</summary>
    public bool DevLogin { get; set; }
}

public sealed class ProviderOptions
{
    public string? ClientId { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(ClientId);
}
