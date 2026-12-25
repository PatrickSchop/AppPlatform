namespace PS.Management.Api;

/// <summary>
/// Error codes of the management app, next to the platform's PlatformErrors. Every error answer has the
/// body PlatformErrors.Body(code, message?). The WebApp maps the codes to text in
/// WebApp/src/app/shared/error-messages.ts: keep the two in step.
/// </summary>
public static class ManagementErrors
{
    // Requests
    public const string NotFound = "not_found";
    public const string InvalidAppId = "invalid_app_id";
    public const string InvalidIds = "invalid_ids";
    public const string ActorNotRegistered = "actor_not_registered";

    // Applications and roles
    public const string CannotDisableManagement = "cannot_disable_management";
    public const string RoleNotDeprecated = "role_not_deprecated";
    public const string RoleInUse = "role_in_use";

    // Tenants and teams
    public const string SingleTenantApp = "single_tenant_app";
    public const string LastTenant = "last_tenant";
    public const string DefaultTeam = "default_team";
    public const string CannotRenameManagement = "cannot_rename_management";

    // Users and members
    public const string LastAdmin = "last_admin";
    public const string TeamNotFound = "team_not_found";
    public const string TeamNotInApplication = "team_not_in_application";
    public const string TeamRequired = "team_required";
    public const string InvalidRoles = "invalid_roles";
    public const string DeprecatedRole = "deprecated_role";
    public const string CrossAppRole = "cross_app_role";

    // Invitations
    public const string InvitationExpired = "invitation_expired";
    public const string InvitationUsed = "invitation_used";
    public const string AlreadyBound = "already_bound";
    public const string IdentityAlreadyRegistered = "identity_already_registered";

    // Registry API (called by apps and deployers)
    public const string CallerNotAllowed = "caller_not_allowed";
    public const string KeyMismatch = "key_mismatch";
    public const string InvalidManifest = "invalid_manifest";
    public const string TidRequired = "tid_required";
    public const string TenancyDowngrade = "tenancy_downgrade";
}
