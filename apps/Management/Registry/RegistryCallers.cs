using System.Security.Claims;
using Microsoft.Extensions.Logging;
using PS.AppPlatform.Auth;
using PS.Management.Api;

namespace PS.Management.Registry;

public static class RegistryCallers
{
    /// <summary>Returns null if authorized, or an error string for 403.</summary>
    public static string? CheckRegister(ClaimsPrincipal user, RegistryOptions options, ILogger logger)
    {
        var identity = user.GetIdentityKey();
        if (identity == null)
            return ManagementErrors.CallerNotAllowed;

        // Check tid matches
        if (identity.IssuerTenantId != options.TrustedTenantId)
        {
            logger.LogWarning("Registry register denied: tid mismatch. oid={oid}", identity.ObjectId);
            return ManagementErrors.CallerNotAllowed;
        }

        // Check oid in TrustedDeployers
        if (!options.TrustedDeployers.Contains(identity.ObjectId))
        {
            logger.LogWarning("Registry register denied: oid not in trustedDeployers. oid={oid}", identity.ObjectId);
            return ManagementErrors.CallerNotAllowed;
        }

        return null;
    }

    /// <summary>Returns null if authorized (caller oid matches app's ServicePrincipalId), or error.</summary>
    public static string? CheckMembershipLookup(ClaimsPrincipal user, Guid? appServicePrincipalId, RegistryOptions options, ILogger logger)
    {
        var identity = user.GetIdentityKey();
        if (identity == null)
            return ManagementErrors.CallerNotAllowed;

        // Check tid matches
        if (identity.IssuerTenantId != options.TrustedTenantId)
        {
            logger.LogWarning("Registry membership lookup denied: tid mismatch. oid={oid}", identity.ObjectId);
            return ManagementErrors.CallerNotAllowed;
        }

        // Check oid matches appServicePrincipalId
        if (appServicePrincipalId == null || identity.ObjectId != appServicePrincipalId.ToString())
        {
            logger.LogWarning("Registry membership lookup denied: oid mismatch. oid={oid}", identity.ObjectId);
            return ManagementErrors.CallerNotAllowed;
        }

        return null;
    }
}
