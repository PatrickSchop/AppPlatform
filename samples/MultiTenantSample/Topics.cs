using PS.AppPlatform.Signals;

namespace MultiTenantSample;

/// <summary>What clients can wait for. Raise a topic after the database commit.</summary>
public static class Topics
{
    public static readonly SignalTopic Projects = new("projects", SignalScope.Tenant);
}
