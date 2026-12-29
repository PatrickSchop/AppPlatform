using PS.AppPlatform.Signals;

namespace SampleApp;

/// <summary>What clients can wait for. Raise a topic after the database commit.</summary>
public static class Topics
{
    public static readonly SignalTopic Notes = new("notes", SignalScope.Tenant);
}
