namespace PS.AppPlatform.Endpoints;

/// <summary>
/// The error codes the platform returns, in the body { "error": "&lt;code&gt;", "message": "..." }.
/// Apps reuse these where they fit and add their own codes in the same snake_case style.
/// The "error" field is a stable code; "message" is optional fixed text. Neither ever carries
/// exception text. See docs/creating-an-app.md, "Returning errors".
/// </summary>
public static class PlatformErrors
{
    // Authentication and authorization (FunctionAuthorizationMiddleware)
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";

    // Tenancy (TenantResolver)
    public const string NotRegistered = "not_registered";
    public const string TenantForbidden = "tenant_forbidden";
    public const string TenantRequired = "tenant_required";
    public const string RegistryUnavailable = "registry_unavailable";

    // Request validation
    public const string InvalidBody = "invalid_body";
    public const string BodyRequired = "body_required";

    // Background tasks
    public const string InvalidTaskId = "invalid_task_id";
    public const string TaskNotFound = "task_not_found";
    public const string TaskTypeRequired = "task_type_required";
    public const string UnknownTaskType = "unknown_task_type";

    // Signals
    public const string InvalidTopics = "invalid_topics";
    public const string UnknownTopic = "unknown_topic";
    public const string SignalsDisabled = "signals_disabled";
    public const string SignalsUnavailable = "signals_unavailable";

    // Database endpoint
    public const string ApiMigrationDisabled = "api_migration_disabled";
    public const string MigrationFailed = "migration_failed";

    /// <summary>The body for an error response.</summary>
    public static object Body(string code, string? message = null) =>
        message is null ? new { error = code } : new { error = code, message };
}
