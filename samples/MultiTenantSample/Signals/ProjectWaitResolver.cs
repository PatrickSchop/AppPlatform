using Microsoft.AspNetCore.Http;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tenancy;

namespace MultiTenantSample.Signals;

/// <summary>
/// Says which project a request may wait for. A share token opens one project, whoever holds it;
/// a signed-in user of a tenant may wait for a project of that tenant when the app names it.
/// </summary>
public sealed class ProjectWaitResolver(ITenantContext tenantContext, ProjectAccess access)
    : ISignalResourceResolver
{
    /// <summary>The header with the token of a share link.</summary>
    public const string ShareTokenHeader = "X-Share-Token";

    /// <summary>The header with the id of the project a signed-in user waits for.</summary>
    public const string ProjectIdHeader = "X-Project-Id";

    public async Task<Guid?> ResolveAsync(HttpRequest request, SignalTopic topic, CancellationToken ct)
    {
        if (topic.Name != Topics.ProjectStatus.Name)
        {
            return null;
        }

        if (request.Headers.TryGetValue(ShareTokenHeader, out var token))
        {
            var share = await access.FindShareAsync(token.ToString(), ct);
            return share?.ProjectId;
        }

        var tenantId = tenantContext.TenantId;
        if (tenantId is Guid id
            && request.Headers.TryGetValue(ProjectIdHeader, out var projectId)
            && Guid.TryParse(projectId.ToString(), out var wanted))
        {
            // The platform does not check the tenant of the resource: the app does.
            return await access.OwnsAsync(id, wanted, ct) ? wanted : null;
        }

        return null;
    }
}
