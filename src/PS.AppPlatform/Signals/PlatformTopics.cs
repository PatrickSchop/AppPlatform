namespace PS.AppPlatform.Signals;

/// <summary>
/// The topics the platform itself raises. Every app has them, also an app without signals, so they do not
/// count as topics that the app registered.
/// </summary>
public static class PlatformTopics
{
    /// <summary>A background task of the tenant was created or changed. Without tenancy: any task.</summary>
    public static readonly SignalTopic Tasks = new("tasks", SignalScope.Tenant);

    internal static readonly IReadOnlyList<SignalTopic> All = [Tasks];
}
