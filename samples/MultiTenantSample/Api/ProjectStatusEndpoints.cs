using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MultiTenantSample.Data;
using MultiTenantSample.Signals;
using PS.AppPlatform.Data;
using PS.AppPlatform.Signals;

namespace MultiTenantSample.Api;

/// <summary>
/// The share links of the sample: an editor gives one project a link, and everyone who holds the
/// link may see the name and the status of that project, without signing in.
/// </summary>
public class ProjectStatusEndpoints(
    IDbContextFactory<AppDbContext> factory,
    IScopedDbContextFactory<AppDbContext> scopedFactory,
    ProjectAccess access,
    ISignalPublisher signals)
{
    /// <summary>The header with the token of a share link.</summary>
    private const string ShareTokenHeader = "X-Share-Token";

    /// <summary>Makes a share link for one project and answers its token, the only time a token is returned.</summary>
    public async Task<IActionResult> ShareAsync(HttpRequest req, Guid id, CancellationToken ct)
    {
        // The factory of the request is filtered to its tenant, so a project of another tenant is
        // not found and the answer is the same as for a project that does not exist.
        await using var db = await factory.CreateDbContextAsync(ct);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return new NotFoundResult();
        }

        var token = NewToken();

        // Only the hash of the token goes into the database: someone who reads the table cannot
        // open the links.
        db.ProjectShares.Add(new ProjectShare
        {
            TokenHash = ProjectAccess.HashToken(token),
            TenantId = project.TenantId,
            ProjectId = project.Id
        });
        await db.SaveChangesAsync(ct);

        return new OkObjectResult(new { token });
    }

    /// <summary>Sets the status of one project and tells the people who wait for it.</summary>
    public async Task<IActionResult> SetStatusAsync(HttpRequest req, Guid id, CancellationToken ct)
    {
        using var reader = new StreamReader(req.Body);
        var json = await reader.ReadToEndAsync(ct);
        SetProjectStatusRequest? request;
        try
        {
            request = System.Text.Json.JsonSerializer.Deserialize<SetProjectStatusRequest>(
                json, System.Text.Json.JsonSerializerOptions.Web);
        }
        catch (System.Text.Json.JsonException)
        {
            // A body that is not JSON is a bad request, not a server error. The platform's own
            // endpoints answer the same way.
            return new BadRequestResult();
        }
        var status = request?.Status?.Trim();
        if (string.IsNullOrEmpty(status) || status.Length > 200)
        {
            return new BadRequestResult();
        }

        await using var db = await factory.CreateDbContextAsync(ct);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
        {
            return new NotFoundResult();
        }

        project.Status = status;
        await db.SaveChangesAsync(ct);

        // After the commit: the people who wait for the project and the people who wait for the
        // list of projects both hear of the change.
        await signals.RaiseAsync(Topics.ProjectStatus, SignalTarget.Resource(id), ct);
        await signals.RaiseAsync(Topics.Projects, ct);

        return new OkResult();
    }

    /// <summary>The name and the status of the project that a share token opens.</summary>
    public async Task<IActionResult> GetPublicStatusAsync(HttpRequest req, CancellationToken ct)
    {
        // The answer holds the status of a project: it must not be kept by a cache.
        req.HttpContext.Response.Headers.CacheControl = "no-store";

        var token = req.Headers[ShareTokenHeader].ToString();
        var share = await access.FindShareAsync(token, ct);
        if (share is null)
        {
            return new NotFoundResult();
        }

        // The share knows its tenant, so the project is read with that tenant and not with the
        // tenant of the request: the caller has none.
        await using var db = scopedFactory.CreateForTenant(share.TenantId);
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == share.ProjectId, ct);
        if (project is null)
        {
            return new NotFoundResult();
        }

        return new OkObjectResult(new { name = project.Name, status = project.Status });
    }

    /// <summary>32 random bytes as base64url: a token that nobody can guess.</summary>
    private static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }
}

public sealed record SetProjectStatusRequest(string Status);
