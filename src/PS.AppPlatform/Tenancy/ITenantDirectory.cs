namespace PS.AppPlatform.Tenancy;

public sealed record IdentityKey(string ObjectId, string IssuerTenantId);

/// <summary>A team of a tenant, with the name it has in the directory.</summary>
public sealed record TeamInfo(Guid Id, string Name);

public sealed record TenantMembership(
    Guid TenantId,
    string TenantName,
    IReadOnlyList<Guid> TeamIds,
    IReadOnlyList<string> Roles)
{
    /// <summary>The teams of TeamIds with their names, ordered by name. Empty when the directory gives no names.</summary>
    public IReadOnlyList<TeamInfo> Teams { get; init; } = [];
}

public sealed record UserMemberships(
    Guid UserId,
    string DisplayName,
    IReadOnlyList<TenantMembership> Tenants);

public interface ITenantDirectory
{
    /// <summary>Null when the identity is not a registered, enabled user of this application.</summary>
    Task<UserMemberships?> GetMembershipsAsync(IdentityKey identity, CancellationToken ct);
}
