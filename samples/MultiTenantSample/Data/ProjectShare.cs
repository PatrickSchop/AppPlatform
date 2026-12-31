using PS.AppPlatform.Data;

namespace MultiTenantSample.Data;

/// <summary>
/// A share link to one project. Application-wide (Entity, not TenantEntity) so an
/// anonymous caller can be looked up before any tenant is known; TenantId and ProjectId
/// are plain fields here, not navigations, so the tenant query filter never hides them.
/// </summary>
public class ProjectShare : Entity
{
    public string TokenHash { get; set; } = string.Empty;
    public Guid TenantId { get; set; }
    public Guid ProjectId { get; set; }
}
