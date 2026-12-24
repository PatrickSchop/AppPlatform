using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace PS.AppPlatform.Tenancy;

/// <summary>Fails host start when tenancy:directory is "local" but the app registered no ITenantDirectory.</summary>
internal sealed class TenantDirectoryRegistrationCheck(IServiceProvider services) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        if (scope.ServiceProvider.GetService<ITenantDirectory>() is null)
        {
            throw new InvalidOperationException(
                "tenancy:directory is 'local' but no ITenantDirectory was registered. Call " +
                "services.AddTenantDirectory<YourDirectory>() after AddPlatformTenancy (see docs/multi-tenancy.md).");
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
