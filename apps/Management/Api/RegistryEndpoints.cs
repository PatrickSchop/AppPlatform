using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Auth;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Tenancy;
using PS.Management.Registry;

namespace PS.Management.Api;

public sealed record RegistrationBody(
    string Key,
    string DisplayName,
    TenancyMode Tenancy,
    IReadOnlyList<AppRoleDefinition> Roles,
    Guid? ServicePrincipalId);

public sealed class RegistryEndpoints(
    RegistryService registryService,
    MembershipQuery membershipQuery,
    IOptions<RegistryOptions> options,
    ILogger<RegistryEndpoints> logger)
{
    public async Task<IActionResult> RegisterAsync(HttpRequest req, string key, CancellationToken ct)
    {
        // Check authorization
        var authError = RegistryCallers.CheckRegister(req.HttpContext.User, options.Value, logger);
        if (authError != null)
        {
            return new ObjectResult(PlatformErrors.Body(authError)) { StatusCode = 403 };
        }

        // The management app registers itself (SelfRegistrationStep). A deployer could deprecate its admin role.
        if (key == "management")
        {
            logger.LogWarning("Registry register denied: the management application registers itself.");
            return new ObjectResult(PlatformErrors.Body(ManagementErrors.CallerNotAllowed)) { StatusCode = 403 };
        }

        // Deserialize body
        RegistrationBody? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<RegistrationBody>(
                req.Body, JsonSerializerOptions.Web, ct);
        }
        catch
        {
            return new BadRequestObjectResult(PlatformErrors.Body(PlatformErrors.InvalidBody));
        }

        // The JSON reader does not enforce the non-nullable properties
        if (body == null || body.DisplayName == null || body.Roles == null ||
            body.Roles.Any(r => r == null || r.Name == null || r.DisplayName == null))
            return new BadRequestObjectResult(PlatformErrors.Body(PlatformErrors.InvalidBody));

        // Validate key matches route
        if (body.Key != key)
            return new BadRequestObjectResult(PlatformErrors.Body(ManagementErrors.KeyMismatch));

        // Validate with AppManifestValidator
        try
        {
            AppManifestValidator.ValidateRegistration(key, body);
        }
        catch (InvalidOperationException ex)
        {
            // ex.Message is the fixed text of AppManifestValidator that tells a deployer which role name is wrong;
            // only a trusted deployer reaches this line. Put the reason in `message`.
            return new BadRequestObjectResult(PlatformErrors.Body(ManagementErrors.InvalidManifest, ex.Message));
        }

        // Call service
        var registration = new ApplicationRegistration(
            body.Key,
            body.DisplayName,
            body.Tenancy,
            body.Roles,
            body.ServicePrincipalId);

        RegistrationResult result;
        try
        {
            result = await registryService.UpsertApplicationAsync(registration, ct);
        }
        catch (RegistryConflictException ex)
        {
            return new ObjectResult(PlatformErrors.Body(ex.Code)) { StatusCode = 409 };
        }

        // Set cache control
        req.HttpContext.Response.Headers["Cache-Control"] = "no-store";

        return new OkObjectResult(result);
    }

    public async Task<IActionResult> GetMembershipsAsync(HttpRequest req, string key, string oid, CancellationToken ct)
    {
        // Check the caller first: an unknown key gets the same answer as someone else's key
        var app = await registryService.GetApplicationByKeyAsync(key, ct);
        var authError = RegistryCallers.CheckMembershipLookup(
            req.HttpContext.User, app?.ServicePrincipalId, options.Value, logger);
        if (authError != null)
        {
            return new ObjectResult(PlatformErrors.Body(authError)) { StatusCode = 403 };
        }

        // Read tid from query string
        if (!req.Query.TryGetValue("tid", out var tidValues) || tidValues.Count == 0)
            return new BadRequestObjectResult(PlatformErrors.Body(ManagementErrors.TidRequired));

        var tid = tidValues[0];
        if (string.IsNullOrEmpty(tid))
            return new BadRequestObjectResult(PlatformErrors.Body(ManagementErrors.TidRequired));

        // Get memberships
        var memberships = await membershipQuery.GetAsync(key, new IdentityKey(oid, tid), ct);
        if (memberships == null)
            return new NotFoundObjectResult(PlatformErrors.Body(ManagementErrors.NotFound));

        // Set cache control
        req.HttpContext.Response.Headers["Cache-Control"] = "no-store";

        return new OkObjectResult(memberships);
    }
}
