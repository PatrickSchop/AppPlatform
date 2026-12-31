using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Tenancy;

namespace PS.AppPlatform.Signals;

/// <summary>
/// Scoped, because the tenant and user of the request are. The transport and the hub are resolved only
/// when signals are on, so an app without signals never opens a table.
/// </summary>
internal sealed class SignalPublisher(
    IServiceProvider services,
    IOptions<SignalOptions> options,
    ILogger<SignalPublisher> logger) : ISignalPublisher
{
    // The caller waits for the write, so a slow storage account may not hold it up for long.
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(2);

    private readonly TenancyMode _mode = services.GetService(typeof(TenancyMode)) as TenancyMode? ?? TenancyMode.None;

    public Task RaiseAsync(SignalTopic topic, CancellationToken ct = default)
    {
        var context = services.GetService<ITenantContext>();
        return RaiseAsync(topic, SignalKey.Resolve(topic, _mode, context?.TenantId, context?.UserId));
    }

    public Task RaiseAsync(SignalTopic topic, SignalTarget target, CancellationToken ct = default) =>
        RaiseAsync(
            topic,
            target.Scope == topic.Scope ? SignalKey.Resolve(topic, _mode, target.Id, target.Id, target.Id) : null);

    private async Task RaiseAsync(SignalTopic topic, SignalKey? key)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        if (key is not SignalKey k)
        {
            logger.LogWarning(
                "Signal {Topic} not raised: its scope is {Scope}, and no matching tenant, user or resource is known here",
                topic.Name, topic.Scope);
            return;
        }

        var version = Guid.NewGuid().ToString("N");
        try
        {
            // Not the caller's token: the change is already committed, so others must hear of it.
            using var limit = new CancellationTokenSource(WriteTimeout);
            await services.GetRequiredService<ISignalTransport>().PublishAsync(k, version, limit.Token);

            // After the write: a client woken here asks again at once, and must then find this version.
            // Not after a failed write: signals reach every instance or none.
            services.GetRequiredService<SignalHub>().NotifyLocal(k, version);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Signal {Topic} could not be raised", topic.Name);
        }
    }
}
