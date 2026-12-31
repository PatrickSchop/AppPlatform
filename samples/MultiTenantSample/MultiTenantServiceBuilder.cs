using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MultiTenantSample.Api;
using MultiTenantSample.Signals;
using MultiTenantSample.Tasks;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tasks;

namespace MultiTenantSample;

public sealed class MultiTenantServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ProjectsEndpoints>();
        services.AddScoped<CountriesEndpoints>();
        services.AddScoped<FeedbackEndpoints>();
        services.AddScoped<ReportsEndpoints>();
        services.AddScoped<ProjectStatusEndpoints>();
        services.AddSignalTopic(Topics.Projects);
        services.AddSignalTopic(Topics.ProjectStatus);

        // The app has one resolver for its resource topics; it says which project a request
        // may wait for. The access answers are shared, so the access itself is a singleton.
        services.AddSingleton<ProjectAccess>();
        services.AddSignalResourceResolver<ProjectWaitResolver>();
    }

    public override void RegisterBackgroundTasks(IBackgroundTaskCollection tasks)
        => tasks.AddBackgroundTask<ProjectCountTaskHandler>("projectcount");
}
