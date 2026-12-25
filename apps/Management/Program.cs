using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PS.AppPlatform.Data;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Tenancy;
using PS.Management.Registry;

namespace PS.Management;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (PlatformCommandLine.IsCommandRun(args))
            return await PlatformCommandLine.RunAsync<RegistryDbContext>(args, configureServices: ManagementCommands.Register);

        var builder = FunctionsApplication.CreateBuilder(args);

        builder.Configuration.AddPlatformConfiguration(typeof(Program).Assembly);

        ConfigureServices(builder.Services, builder.Configuration, new PlatformAssemblies());

        builder.ConfigureFunctionsWebApplication().UsePlatform();

        await builder.Build().RunAsync();
        return 0;
    }

    /// <summary>All service registrations of the running app. Separate from Main so a test can start them.</summary>
    public static void ConfigureServices(
        IServiceCollection services, IConfiguration configuration, PlatformAssemblies assemblies)
    {
        // AddPlatform discovers ManagementServiceBuilder.
        services.AddPlatform(configuration, assemblies);
        services.AddPlatformData<RegistryDbContext>(configuration);
        services.AddPlatformTenancy(configuration);
        services.AddTenantDirectory<LocalRegistryTenantDirectory>();
    }
}
