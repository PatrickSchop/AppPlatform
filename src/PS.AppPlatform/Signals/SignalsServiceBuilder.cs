using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PS.AppPlatform.Hosting;

namespace PS.AppPlatform.Signals;

public sealed class SignalsServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        // Validated when the host starts: signals that are on without storage stop it.
        services.AddValidatedOptions<SignalOptions>(configuration, SignalOptions.SectionName, SignalOptions.Validate);
        // Both are created on first use, which happens only when signals are on.
        services.AddSingleton<ISignalTransport, TableSignalTransport>();
        services.AddSingleton<SignalHub>();
        services.AddScoped<ISignalPublisher, SignalPublisher>();
        services.AddSingleton<SignalTopicRegistry>();
        services.AddHostedService<SignalTopicCheck>();
    }
}
