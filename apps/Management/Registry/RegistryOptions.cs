namespace PS.Management.Registry;

public sealed class RegistryOptions
{
    public const string SectionName = "registry";

    /// <summary>The Entra tenant whose principals may register apps and look up memberships.</summary>
    public string TrustedTenantId { get; set; } = "";

    /// <summary>Object ids of the principals that may register apps.</summary>
    public string[] TrustedDeployers { get; set; } = [];

    /// <summary>Public address of this app; invitation links start with it.</summary>
    public string PublicBaseUrl { get; set; } = "";

    public int InvitationLifetimeMinutes { get; set; } = 10080; // 7 days

    /// <summary>
    /// Every problem with the settings; none in Development, where the registry API and the
    /// invitation links are optional. Ids must have the plain GUID form, because callers are compared
    /// with the text of the token claims.
    /// </summary>
    public static IEnumerable<string> Validate(RegistryOptions o, bool isDevelopment)
    {
        if (isDevelopment)
            yield break;

        if (!IsId(o.TrustedTenantId))
            yield return "trustedTenantId is required and must be a GUID.";
        if (o.TrustedDeployers.Length == 0 || !o.TrustedDeployers.All(IsId))
            yield return "trustedDeployers needs at least one value, and every value must be a GUID.";
        if (!Uri.TryCreate(o.PublicBaseUrl, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps)
            yield return "publicBaseUrl is required and must be an absolute https URL.";
        if (o.InvitationLifetimeMinutes is < 60 or > 43_200)
            yield return "invitationLifetimeMinutes must be between 60 and 43200 (30 days).";
    }

    private static bool IsId(string value) => Guid.TryParseExact(value, "D", out _);
}
