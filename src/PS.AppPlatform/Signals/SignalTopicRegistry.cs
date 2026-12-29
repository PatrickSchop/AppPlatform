using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>The topics clients may wait for. Anything else is refused.</summary>
internal sealed class SignalTopicRegistry
{
    private readonly Dictionary<string, SignalTopic> _topics = new(StringComparer.Ordinal);

    public SignalTopicRegistry(IEnumerable<SignalTopic> topics, TenancyMode mode)
    {
        foreach (var topic in PlatformTopics.All.Concat(topics))
        {
            if (topic.Scope == SignalScope.User && mode == TenancyMode.None)
            {
                throw new InvalidOperationException(
                    $"Signal topic '{topic.Name}' is per user, which needs TenancyMode.Single or Multi.");
            }
            if (!_topics.TryAdd(topic.Name, topic))
            {
                throw new InvalidOperationException($"Signal topic '{topic.Name}' is registered twice.");
            }
        }
    }

    public SignalTopic? Find(string name) => _topics.GetValueOrDefault(name);
}

public static class SignalServiceCollectionExtensions
{
    /// <summary>Lets clients wait for the topic. Call it in your ServiceBuilder's BuildServices.</summary>
    public static IServiceCollection AddSignalTopic(this IServiceCollection services, SignalTopic topic) =>
        services.AddSingleton(topic);
}

/// <summary>
/// Fails host start, not the first request, when the registered topics are wrong. Command runs such as
/// --migrate start no host, so this does not run there.
/// </summary>
internal sealed class SignalTopicCheck(
    IServiceProvider services, IEnumerable<SignalTopic> topics, IOptions<SignalOptions> options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.Enabled && topics.Any())
        {
            throw new InvalidOperationException(
                $"The app registers signal topics ({string.Join(", ", topics.Select(t => $"'{t.Name}'"))}), but signals " +
                "are off. Set signals:enabled to true and give signals:tableServiceUri; see docs/signals.md.");
        }
        services.GetRequiredService<SignalTopicRegistry>();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
