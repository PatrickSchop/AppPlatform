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

    /// <summary>
    /// Registers the app's resolver for the topics with the scope Resource. Call it once, in your
    /// ServiceBuilder's BuildServices. A topic with that scope without a resolver stops the host.
    /// </summary>
    public static IServiceCollection AddSignalResourceResolver<TResolver>(this IServiceCollection services)
        where TResolver : class, ISignalResourceResolver
    {
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(ISignalResourceResolver));
        if (existing is not null)
        {
            var name = existing.ImplementationType?.Name
                ?? existing.ImplementationInstance?.GetType().Name
                ?? "another resolver";
            throw new InvalidOperationException(
                $"The signal resource resolver {name} is already registered. An app has one resolver; " +
                "see docs/signals.md.");
        }

        // Scoped, so that the resolver can use a DbContext.
        services.AddScoped<ISignalResourceResolver, TResolver>();
        return services;
    }
}

/// <summary>
/// Fails host start, not the first request, when the registered topics are wrong. Command runs such as
/// --migrate start no host, so this does not run there.
/// </summary>
internal sealed class SignalTopicCheck(
    IServiceProvider services,
    IEnumerable<SignalTopic> topics,
    IOptions<SignalOptions> options,
    IServiceProviderIsService isService) : IHostedService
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

        // The resolver is scoped, so it is not created here: only its registration is looked at.
        var without = topics
            .Where(t => t.Scope == SignalScope.Resource)
            .Where(t => !isService.IsService(typeof(ISignalResourceResolver)))
            .Select(t => t.Name)
            .ToList();
        if (without.Count > 0)
        {
            var names = string.Join(", ", without.Select(n => $"'{n}'"));
            var one = without.Count == 1;
            throw new InvalidOperationException(
                $"Signal topic{(one ? "" : "s")} {names} {(one ? "is" : "are")} per resource, which " +
                $"{(one ? "needs" : "need")} a resolver. Register one with " +
                "services.AddSignalResourceResolver<T>(); see docs/signals.md.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
