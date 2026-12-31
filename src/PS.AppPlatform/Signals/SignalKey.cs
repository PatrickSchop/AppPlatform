using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>One scoped topic: the unit that has a version. Maps to the partition and row key of the table.</summary>
public readonly record struct SignalKey(string Partition, string Topic)
{
    /// <summary>
    /// The key of a topic, or null when the scope needs a tenant, user or resource that is not there.
    /// Callers must treat null as "nobody", never as "everybody".
    /// </summary>
    internal static SignalKey? Resolve(
        SignalTopic topic, TenancyMode mode, Guid? tenantId, Guid? userId, Guid? resourceId = null) =>
        topic.Scope switch
        {
            SignalScope.App => new SignalKey("app", topic.Name),
            SignalScope.Tenant when mode == TenancyMode.None => new SignalKey("app", topic.Name),
            SignalScope.Tenant when tenantId is Guid t => new SignalKey($"tenant-{t:N}", topic.Name),
            SignalScope.User when mode != TenancyMode.None && userId is Guid u => new SignalKey($"user-{u:N}", topic.Name),
            SignalScope.Resource when resourceId is Guid r && r != Guid.Empty => new SignalKey($"res-{r:N}", topic.Name),
            _ => null
        };
}
