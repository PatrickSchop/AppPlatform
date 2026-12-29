using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Api;
using SampleApp.Tasks;
using PS.AppPlatform.Hosting;
using PS.AppPlatform.Signals;
using PS.AppPlatform.Tasks;

namespace SampleApp;

public sealed class SampleServiceBuilder : ServiceBuilder
{
    public override void BuildServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<NotesEndpoints>();
        services.AddSignalTopic(Topics.Notes);
    }

    public override void RegisterBackgroundTasks(IBackgroundTaskCollection tasks)
        => tasks.AddBackgroundTask<WordCountTaskHandler>("wordcount");
}

