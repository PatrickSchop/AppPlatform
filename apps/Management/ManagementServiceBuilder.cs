using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PS.AppPlatform.Hosting;
using PS.Management.Api;
using PS.Management.Registry;

namespace PS.Management;

/// <summary>Services of the running app. The command pipeline uses ManagementCommands instead.</summary>
public sealed class ManagementServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddValidatedOptions<RegistryOptions>(
            configuration, RegistryOptions.SectionName, RegistryOptions.Validate);

        services.AddScoped<MembershipQuery>();
        services.AddScoped<RegistryService>();
        services.AddScoped<RegistryEndpoints>();
        services.AddScoped<AdminEndpoints>();
        services.AddScoped<InvitationEndpoints>();
    }
}
