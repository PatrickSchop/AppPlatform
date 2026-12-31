using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using MultiTenantSample.Api;

namespace MultiTenantSample.Generated;

public class ProjectStatusFunctions(ProjectStatusEndpoints inner)
{
    [Function("ShareProject")]
    [Authorize(Roles = "editor")]
    public Task<IActionResult> ShareProject(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "api/projects/{id:guid}/share")] HttpRequest req,
        Guid id)
        => inner.ShareAsync(req, id, req.HttpContext.RequestAborted);

    [Function("SetProjectStatus")]
    [Authorize(Roles = "editor")]
    public Task<IActionResult> SetProjectStatus(
        [HttpTrigger(AuthorizationLevel.Anonymous, "put", Route = "api/projects/{id:guid}/status")] HttpRequest req,
        Guid id)
        => inner.SetStatusAsync(req, id, req.HttpContext.RequestAborted);

    [Function("GetPublicProjectStatus")]
    // Anonymous: the share token in the header is what opens the project. The endpoint checks the
    // token itself and the answer of an unknown or refused token is the same as for no token.
    [AllowAnonymous]
    public Task<IActionResult> GetPublicProjectStatus(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "api/public/project-status")] HttpRequest req)
        => inner.GetPublicStatusAsync(req, req.HttpContext.RequestAborted);
}
