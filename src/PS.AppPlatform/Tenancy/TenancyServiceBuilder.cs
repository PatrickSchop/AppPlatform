using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PS.AppPlatform.Endpoints;
using PS.AppPlatform.Hosting;

namespace PS.AppPlatform.Tenancy;

public static class TenancyServiceBuilder
{
    public static IServiceCollection AddPlatformTenancy(this IServiceCollection services, IConfiguration configuration)
    {
        if (services.Any(sd => sd.ServiceType == typeof(AppManifest)))
        {
            return services;
        }

        var options = new TenancyOptions();
        configuration.GetSection(TenancyOptions.SectionName).Bind(options);

        var platformAssemblies = services.BuildServiceProvider().GetRequiredService<PlatformAssemblies>();

        var manifest = DiscoverManifest(platformAssemblies);

        if (manifest == null)
        {
            if (options.Mode != TenancyMode.None)
            {
                throw new InvalidOperationException(
                    $"TenancyMode.{options.Mode} requires an AppManifest subclass but none was found.");
            }

            services.TryAdd(ServiceDescriptor.Singleton(typeof(TenancyMode), TenancyMode.None));
            return services;
        }

        manifest.Validate();

        if (options.Mode != manifest.Tenancy)
        {
            throw new InvalidOperationException(
                $"Configuration tenancy:mode is {options.Mode} but {manifest.GetType().Name} declares {manifest.Tenancy}.");
        }

        services.AddValidatedOptions<TenancyOptions>(configuration, TenancyOptions.SectionName, ValidateTenancy);
        services.AddSingleton(manifest);
        services.AddScoped<TenantContext>();
        services.AddScoped<ITenantContext>(sp => sp.GetRequiredService<TenantContext>());
        services.AddScoped<TenantResolver>();
        services.AddScoped<ITenancyEndpoints, TenancyEndpoints>();
        services.AddMemoryCache();

        switch (options.Directory)
        {
            case "config":
                services.AddSingleton<ITenantDirectory, ConfigTenantDirectory>();
                break;
            case "management":
                services.AddValidatedOptions<ManagementDirectoryOptions>(
                    configuration, ManagementDirectoryOptions.SectionName, ValidateManagementDirectory);
                services.AddHttpClient("ps-registry");
                services.AddSingleton<ManagementApiTenantDirectory>();
                services.AddSingleton<ITenantDirectory>(sp =>
                    new CachingTenantDirectory(
                        sp.GetRequiredService<IServiceScopeFactory>(),
                        sp.GetRequiredService<IOptions<TenancyOptions>>(),
                        sp.GetRequiredService<ILogger<CachingTenantDirectory>>(),
                        typeof(ManagementApiTenantDirectory)));
                break;
            case "local":
                // The app must register its own ITenantDirectory implementation (e.g. LocalRegistryTenantDirectory).
                // We register a sentinel so that forgetting to do so produces a clear startup error instead of a
                // cryptic "service not registered" DI exception.
                services.TryAdd(ServiceDescriptor.Scoped<ITenantDirectory>(_ =>
                    throw new InvalidOperationException(
                        "tenancy:directory is 'local' but no ITenantDirectory was registered. " +
                        "The app must call services.AddScoped<ITenantDirectory, LocalRegistryTenantDirectory>() " +
                        "(or another implementation) after AddPlatformTenancy.")));
                break;
        }

        // Replace, not TryAdd: AddPlatformData registers TenancyMode.None as a default, and an app
        // that calls it first would otherwise keep None and run with tenancy silently off.
        services.Replace(ServiceDescriptor.Singleton(typeof(TenancyMode), manifest.Tenancy));

        return services;
    }

    private static readonly string[] KnownDirectories = ["config", "management", "local"];

    private static IEnumerable<string> ValidateTenancy(TenancyOptions o, bool isDevelopment)
    {
        if (!KnownDirectories.Contains(o.Directory))
            yield return $"directory must be one of {string.Join(", ", KnownDirectories)}, not '{o.Directory}'.";
        if (o.Directory == "config" && !isDevelopment)
            yield return "directory 'config' reads memberships from configuration and is for local development only.";
        if (o.CacheDuration <= TimeSpan.Zero)
            yield return "cacheDuration must be positive.";
        if (string.IsNullOrWhiteSpace(o.TenantHeader))
            yield return "tenantHeader is required.";
    }

    internal static IEnumerable<string> ValidateManagementDirectory(ManagementDirectoryOptions o, bool isDevelopment)
    {
        if (!Uri.TryCreate(o.Url, UriKind.Absolute, out var url))
            yield return "url is required and must be an absolute URL.";
        else if (url.Scheme != Uri.UriSchemeHttps && !isDevelopment)
            yield return "url must use https outside Development.";
        if (string.IsNullOrWhiteSpace(o.Audience))
            yield return "audience is required.";
        if (o.Timeout <= TimeSpan.Zero)
            yield return "timeout must be positive.";
    }

    private static AppManifest? DiscoverManifest(PlatformAssemblies platformAssemblies)
    {
        var manifestType = typeof(AppManifest);
        var manifests = new List<AppManifest>();

        foreach (var assembly in platformAssemblies.All)
        {
            var types = assembly.GetTypes()
                .Where(t => !t.IsAbstract && manifestType.IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null);

            foreach (var type in types)
            {
                if (Activator.CreateInstance(type) is AppManifest instance)
                {
                    manifests.Add(instance);
                }
            }
        }

        if (manifests.Count > 1)
        {
            var names = string.Join(", ", manifests.Select(m => m.GetType().Name));
            throw new InvalidOperationException($"Multiple AppManifest classes found: {names}");
        }

        return manifests.FirstOrDefault();
    }
}
